using System.Text;
using Island.Core;
using Island.Interop;
using Microsoft.Win32;
using Windows.Storage.Streams;
using Windows.Win32;
using Windows.Win32.System.Diagnostics.Debug;

namespace Island.Services;

/// <summary>То, чего слушатель Windows об уведомлении не говорит: кто его прислал и от какого сайта. Всё это есть в разметке, а её Windows хранит в своей базе.</summary>
/// <param name="Link">Сайт, от имени которого пишет браузер; пусто, если это обычная программа.</param>
/// <param name="Chat">Разговор, см. <see cref="ToastChat"/>.</param>
/// <param name="Profile">Профиль браузера.</param>
/// <param name="IsWaiting">Уведомление ждёт ответа: звонок, будильник.</param>
/// <param name="Face">Картинка отправителя; null, если программа её не приложила.</param>
/// <param name="IsLost">Кто прислал, узнать уже не вышло: уведомления в базе нет, а картинку программа стёрла.</param>
/// <param name="Banner">Включены ли окошки у того, кто его прислал на самом деле.</param>
sealed record ToastDetails(string Link, string Chat, string Profile, bool IsWaiting, Picture? Face, bool IsLost, BannerState Banner)
{
    public static readonly ToastDetails Unknown = new("", "", "", false, null, true, BannerState.Unknown);

    /// <summary>Параметр, с которым запускается помощник; за ним размер картинки и номера уведомлений.</summary>
    public const string Argument = "--toasts";
    /// <summary>С этого начинается имя картинки, которую <see cref="ShellPicture"/> просит нарисовать; дальше адрес сайта.</summary>
    public const string SitePrefix = "site:";

    static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);
    /// <summary>Если помощник не справился столько раз, дело не в картинках.</summary>
    const int MaxFailures = 3;
    const long MaxFileSize = 16 << 20;

    /// <summary>Столько раз по десятой доле секунды помощник ещё может ждать, пока Windows скачает картинку. На всех сразу: остальным ждать за них незачем.</summary>
    static int s_waits = 10;

    /// <summary>
    /// По порядку номеров. Спрашивать нужно сразу: Edge и Chrome кладут фотографию во временный файл и через двенадцать секунд стирают, а мессенджер
    /// убирает и само уведомление через секунду-другую. Работает помощник: базе и картинкам в памяти острова не место.
    /// </summary>
    public static async IAsyncEnumerable<ToastDetails> LoadAsync(uint[] ids, int size)
    {
        int next = 0;
        for (int failures = 0; next < ids.Length && failures < MaxFailures; failures++)
        {
            string arguments = $"{Argument} {size} {string.Join(' ', ids[next..])}";
            using var helper = await Task.Run(() => Helper.Start(arguments));
            if (helper is null) yield break;
            var reader = new BinaryReader(helper.Output, Encoding.UTF8);
            // Помощник, который упал или завис на какой-то картинке, для следующих запускается заново.
            for (bool isAlive = true; isAlive && next < ids.Length; next++)
            {
                var its = Unknown;
                try { its = await Task.Run(() => Read(reader, size)).WaitAsync(Patience); }
                catch (Exception e) when (e is IOException or FormatException or TimeoutException)
                {
                    isAlive = false;
                    helper.Kill();
                }
                yield return its;
            }
        }
    }

    static ToastDetails Read(BinaryReader reader, int size)
    {
        var its = new ToastDetails(reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadBoolean(), null, reader.ReadBoolean(), (BannerState)reader.ReadByte());
        if (!reader.ReadBoolean()) return its;
        var pixels = new byte[size * size * 4];
        reader.BaseStream.ReadExactly(pixels);
        return its with { Face = new(pixels, size) };
    }

    /// <summary>Вся работа помощника.</summary>
    public static void Serve(string size, string[] ids)
    {
        Log.Start("помощник");
        PInvoke.SetErrorMode(THREAD_ERROR_MODE.SEM_FAILCRITICALERRORS | THREAD_ERROR_MODE.SEM_NOGPFAULTERRORBOX); // испорченная картинка — не повод для отчёта о сбое острова
        // Зависшего помощника завершает остров, но сам остров к тому времени мог и закрыться.
        using var patience = new Timer(_ => PInvoke.TerminateProcess(PInvoke.GetCurrentProcess(), 1));
        using var output = new BinaryWriter(Console.OpenStandardOutput(), Encoding.UTF8);
        foreach (string id in ids)
        {
            patience.Change(2 * Patience, Timeout.InfiniteTimeSpan);
            var its = Look(uint.Parse(id), int.Parse(size));
            output.Write(its.Link);
            output.Write(its.Chat);
            output.Write(its.Profile);
            output.Write(its.IsWaiting);
            output.Write(its.IsLost);
            output.Write((byte)its.Banner);
            output.Write(its.Face is not null);
            if (its.Face is not null) output.Write(its.Face.Pixels);
            output.Flush();
        }
    }

    static ToastDetails Look(uint id, int size)
    {
        // Слушатель может узнать об уведомлении на мгновение раньше, чем оно ляжет в базу.
        var found = ToastBase.Find(id);
        for (int i = 0; found is null && i < 4; i++)
        {
            Thread.Sleep(40);
            found = ToastBase.Find(id);
        }
        if (found is not var (sender, xml))
        {
            Log.Write("отправитель", $"№{id}: в базе такого нет");
            return Unknown;
        }
        var content = ToastContent.Read(xml);
        // Реестр и база расходятся: бывает, что в реестре окошки выключены, а Windows их показывает. Поэтому «выключены» — лишь повод дождаться самого окошка.
        bool isMuted = IsMuted(sender) || ToastBase.IsMuted(sender);
        Log.Write("отправитель", $"№{id} от {sender}: окошки {(isMuted ? "выключены" : "включены")}, разметка {xml.Length} знаков, картинка {(content.Face.Length == 0 ? "не приложена" : content.Face.StartsWith("http") ? "по ссылке" : Log.Hide(content.Face))}, круглая: {content.IsRound}");
        var face = Draw(content.Face, sender, size);
        // Сама Windows квадратную фотографию показывает квадратной. Но у мессенджеров они круглые, а круг просят не все: Edge, например, не просит никогда.
        if (face is not null && (content.IsRound || face.IsFull)) face = face.ToCircle();
        return new(content.LinkOf(sender), ToastChat.Of(sender, content.Launch), BrowserToast.Read(content.Launch)?.Profile ?? "", content.IsWaiting, face, content.Face.Length > 0 && face is null, isMuted ? BannerState.Off : BannerState.On);
    }

    /// <param name="sender">Имя отправителя: у программ оно то же, что называет слушатель, а у сайтов Edge своё.</param>
    public static bool IsMuted(string sender) =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\" + sender, "ShowBanner", null) is 0;

    /// <summary>Значок сайта, какой хранит у себя Edge.</summary>
    /// <returns>null, если его нет.</returns>
    public static Picture? DrawSite(string link, int size) => ToastBase.IconOf(link) is var (sender, icon) ? Draw(icon, sender, size) : null;

    /// <param name="address">Адрес картинки из разметки или из базы.</param>
    static Picture? Draw(string address, string sender, int size)
    {
        if (address.StartsWith("http", StringComparison.OrdinalIgnoreCase)) address = Downloaded(address, isWorthWaiting: sender.Contains('!')); // обычным программам Windows картинок не скачивает, только тем, что из магазина
        if (ToastContent.PathOf(address, sender, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)) is not { } path) return null;
        try
        {
            using var memory = new InMemoryRandomAccessStream();
            var target = memory.AsStreamForWrite(); // закрывать её нельзя: вместе с ней закрылась бы и память
            // Браузер вправе стереть файл и тогда, когда его читают.
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (file.Length > MaxFileSize) return null; // картинкой можно назвать что угодно
                file.CopyTo(target);
            }
            target.Flush();
            memory.Seek(0);
            return new(CoverDecoder.Decode(memory, size), size);
        }
        catch (Exception e) // файла уже нет или это не картинка; WIC отвечает кодами, а CsWin32 превращает их в разные исключения
        {
            Log.Write("отправитель", $"картинка {Log.Hide(path)} не прочлась: {e.GetType().Name} {e.HResult:x8}");
            return null;
        }
    }

    /// <summary>
    /// Картинку из сети, например фотографию из WhatsApp, Windows скачивает сама, чтобы показать в своём окошке, и помнит, какой файл откуда.
    /// Остров в сеть за ней не ходит: отправитель узнал бы, что сообщение увидели.
    /// </summary>
    /// <returns>Файл; пусто, если Windows его ещё не скачала.</returns>
    static string Downloaded(string address, bool isWorthWaiting)
    {
        while (true)
        {
            using var cache = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\PushNotifications\wpnidm");
            foreach (string name in cache?.GetSubKeyNames() ?? [])
            {
                using var its = cache!.OpenSubKey(name);
                if (its?.GetValue("Url") as string == "wpnidm:" + address && its.GetValue("LocalPath") is string file && File.Exists(file)) return file;
            }
            if (!isWorthWaiting || s_waits-- <= 0) return "";
            Thread.Sleep(100);
        }
    }
}
