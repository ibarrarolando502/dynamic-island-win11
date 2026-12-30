using System.Collections.Concurrent;
using System.Text;
using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Services;
using Windows.Win32;
using Windows.Win32.System.Diagnostics.Debug;

namespace Island.Dock;

/// <summary>
/// Помощник поиска и язык, на котором с ним говорит остров. Живёт он, пока открыта карточка: держит наготове программы и параметры, спрашивает о файлах указатель Windows и рисует картинки.
/// Закончить его просит закрытый вход: остров уже всё узнал или его больше нет.
/// </summary>
static class SearchHelper
{
    /// <summary>Параметр, с которым запускается помощник.</summary>
    public const string Argument = "--search";

    enum Question : byte { Find = 1, Draw, Recent, Start }
    enum Reply : byte { Found = 1, Picture, Drawing, Start }

    public abstract record Answer;
    /// <param name="IsLast">false — это программы и параметры, а файлы ещё ищут.</param>
    public sealed record FoundAnswer(int Number, bool IsLast, (Found Item, int Score)[] Items) : Answer;
    public sealed record PictureAnswer(string Launch, int Side, Picture? Picture) : Answer;
    /// <summary>Помощник взялся за эту картинку. Рисуют их чужие расширения, и если он на ней упадёт, остров будет знать, на какой.</summary>
    public sealed record DrawingAnswer(string Launch, int Side) : Answer;

    /// <param name="Pins">Закреплённые в «Пуске» самой Windows; null, если о них не спрашивали или она не ответила.</param>
    public sealed record StartAnswer(Found[] Programs, Found[]? Pins) : Answer;

    // ---- Остров ----

    /// <summary>Все программы для «Пуска».</summary>
    public static void WriteStart(BinaryWriter writer, bool withPins)
    {
        writer.Write((byte)Question.Start);
        writer.Write(withPins);
    }

    public static void WriteQuestion(BinaryWriter writer, int number, string text)
    {
        writer.Write((byte)Question.Find);
        writer.Write(number);
        writer.Write(text);
    }

    /// <summary>Чем пользовались до сих пор. Ответ придёт под номером <see cref="Recent"/>.</summary>
    public static void WriteRecent(BinaryWriter writer) => writer.Write((byte)Question.Recent);
    public const int Recent = 0;

    /// <param name="isIcon">Значок, а не миниатюра.</param>
    public static void WritePicture(BinaryWriter writer, int side, string launch, bool isIcon)
    {
        writer.Write((byte)Question.Draw);
        writer.Write(side);
        writer.Write(launch);
        writer.Write(isIcon);
    }

    /// <summary>Ждёт следующего ответа; когда помощник закончит, бросает <see cref="EndOfStreamException"/>.</summary>
    public static Answer Read(BinaryReader reader)
    {
        var reply = (Reply)reader.ReadByte();
        if (reply == Reply.Start) return new StartAnswer(ReadLines(reader)!, ReadLines(reader));
        if (reply != Reply.Found)
        {
            string launch = reader.ReadString();
            int side = reader.ReadInt32();
            if (reply == Reply.Drawing) return new DrawingAnswer(launch, side);
            if (!reader.ReadBoolean()) return new PictureAnswer(launch, side, null);
            var pixels = new byte[side * side * 4];
            reader.BaseStream.ReadExactly(pixels);
            return new PictureAnswer(launch, side, new(pixels, side));
        }
        int number = reader.ReadInt32();
        bool isLast = reader.ReadBoolean();
        var items = new (Found, int)[reader.ReadInt32()];
        for (int i = 0; i < items.Length; i++)
        {
            var kind = (FoundKind)reader.ReadByte();
            string name = reader.ReadString(), launch = reader.ReadString(), path = reader.ReadString(), note = reader.ReadString(), glyph = reader.ReadString();
            long at = reader.ReadInt64(), size = reader.ReadInt64();
            items[i] = (new(kind, name, launch, path, note, at == 0 ? null : new DateTime(at), size, reader.ReadBoolean(), glyph, (AppCategory)reader.ReadByte()), reader.ReadInt32());
        }
        return new FoundAnswer(number, isLast, items);
    }

    static Found[]? ReadLines(BinaryReader reader)
    {
        int count = reader.ReadInt32();
        return count < 0 ? null : [.. Enumerable.Range(0, count).Select(_ => FoundLine.Read(reader.ReadString())).OfType<Found>()];
    }

    static void WriteLines(BinaryWriter writer, IReadOnlyCollection<Found>? items)
    {
        writer.Write(items?.Count ?? -1);
        foreach (var its in items ?? []) writer.Write(FoundLine.Write(its));
    }

    static void Write(BinaryWriter writer, int number, bool isLast, IReadOnlyCollection<(Found Item, int Score)> items)
    {
        writer.Write((byte)Reply.Found);
        writer.Write(number);
        writer.Write(isLast);
        writer.Write(items.Count);
        foreach (var (item, score) in items)
        {
            writer.Write((byte)item.Kind);
            foreach (string text in (ReadOnlySpan<string>)[item.Name, item.Launch, item.Path, item.Note, item.Glyph]) writer.Write(text);
            writer.Write(item.At?.Ticks ?? 0);
            writer.Write(item.Size);
            writer.Write(item.CanElevate);
            writer.Write((byte)item.Category);
            writer.Write(score);
        }
        writer.Flush();
    }

    // ---- Помощник ----

    /// <summary>Столько строк каждого вида уходит острову: больше на карточке никто не пролистает.</summary>
    const int MostOfKind = 40;
    const int CommandScore = 600;
    /// <summary>Столько миллисекунд одна картинка может рисоваться.</summary>
    const int PicturePatience = 8000;

    static readonly Lock s_speaking = new();
    static volatile Asked s_question = new(0, "");
    static readonly AutoResetEvent s_asked = new(false);
    static volatile bool s_isRecentAsked, s_isStartAsked, s_arePinsAsked;

    sealed record Asked(int Number, string Text);

    /// <summary>Вопрос, на который уже ответили всем, кроме файлов.</summary>
    sealed record Half(int Number, SearchQuery Query, List<(Found, int)> Found);
    static volatile Half? s_half;
    static readonly AutoResetEvent s_halfReady = new(false);

    public static void Serve()
    {
        PInvoke.SetErrorMode(THREAD_ERROR_MODE.SEM_FAILCRITICALERRORS | THREAD_ERROR_MODE.SEM_NOGPFAULTERRORBOX);
        var writer = new BinaryWriter(new BufferedStream(Console.OpenStandardOutput(), 1 << 16), Encoding.UTF8);
        var reader = new BinaryReader(Console.OpenStandardInput(), Encoding.UTF8);
        var pictures = new BlockingCollection<(int Side, string Launch, bool IsIcon)>(new ConcurrentStack<(int, string, bool)>()); // нужнее всего последние: они сейчас на экране
        Start(() => Find(writer));
        Start(() => FindFiles(writer));
        Start(() => Draw(writer, pictures));
        try
        {
            while (true)
            {
                switch ((Question)reader.ReadByte())
                {
                    case Question.Find:
                        s_question = new(reader.ReadInt32(), reader.ReadString());
                        s_asked.Set();
                        break;
                    case Question.Start:
                        s_arePinsAsked |= reader.ReadBoolean();
                        s_isStartAsked = true;
                        s_asked.Set();
                        break;
                    case Question.Recent:
                        s_isRecentAsked = true;
                        s_asked.Set();
                        break;
                    case Question.Draw:
                        pictures.Add((reader.ReadInt32(), reader.ReadString(), reader.ReadBoolean()));
                        break;
                    default: return;
                }
            }
        }
        catch (EndOfStreamException) { } // остров закрыл поиск
        PInvoke.TerminateProcess(PInvoke.GetCurrentProcess(), 0); // потоки могли застрять в чужих расширениях, а терять им нечего
    }

    static void Start(Action work)
    {
        var thread = new Thread(() =>
        {
            try { work(); }
            catch (IOException) { } // острова уже нет
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); // оболочке нужен однопоточный апартамент
        thread.Start();
    }

    /// <summary>Столько миллисекунд список программ считается свежим, когда его просит «Пуск».</summary>
    const long Fresh = 3000;

    /// <summary>Отвечает на последний вопрос, а на те, что устарели, пока он думал, не отвечает вовсе. Здесь то, что под рукой; файлы ищет сосед, и новая буква его не ждёт.</summary>
    static void Find(BinaryWriter writer)
    {
        var reading = Task.Run(() => Try(SearchSettings.Load, []));
        List<SearchEntry> own = [], programs = [];
        HashSet<string> names = [];
        List<SearchEntry>? settings = null;
        long loadedAt = 0;
        int answered = 0;
        Load();
        while (true)
        {
            s_asked.WaitOne();
            if (s_isStartAsked)
            {
                bool withPins = s_arePinsAsked;
                (s_isStartAsked, s_arePinsAsked) = (false, false);
                if (Environment.TickCount64 - loadedAt > Fresh) Load(); // помощник мог остаться и с прошлого раза, а программу за это время поставили или закрепили
                Found[] all = [.. own.Select(its => its.Item).Where(its => its.Launch.StartsWith(SearchPrograms.Start, StringComparison.OrdinalIgnoreCase))]; // остальное поиск добавил от себя
                var pins = withPins ? Try(() => WindowsStart.Pins(all), null) : null;
                lock (s_speaking)
                {
                    writer.Write((byte)Reply.Start);
                    WriteLines(writer, all);
                    WriteLines(writer, pins);
                    writer.Flush();
                }
            }
            if (s_isRecentAsked)
            {
                s_isRecentAsked = false;
                var recent = Try(() => SearchRecents.Of(programs), []);
                lock (s_speaking) Write(writer, Recent, isLast: true, [.. recent.Select(its => (its, SearchQuery.Best))]);
            }
            var (number, text) = s_question;
            if (number == answered) continue;
            answered = number;
            var query = new SearchQuery(text);
            List<(Found, int)> found = [.. Pick(programs, query)];
            settings ??= [.. reading.Result.Where(its => !names.Contains(its.Item.Name))]; // «Панель управления» есть и среди программ
            found.AddRange(Pick(settings, query));
            if (Try(() => SearchPrograms.Command(text), null) is { } command) Add(command, found);
            if (found.Count == 0) found.AddRange(Order(programs.Concat(settings).Select(its => (its.Item, its.Guess(query))))); // может быть, опечатка
            if (IsNew(number)) continue;
            lock (s_speaking) Write(writer, number, isLast: false, found);
            s_half = new(number, query, found);
            s_halfReady.Set();
        }

        void Load()
        {
            if (Try(SearchPrograms.Load, []) is { Count: > 0 } all) own = all;
            programs = [.. own, .. Try(SearchPrograms.Places, [])];
            names = new(programs.Select(its => its.Item.Name), StringComparer.OrdinalIgnoreCase);
            settings = null;
            loadedAt = Environment.TickCount64;
        }
    }

    static void FindFiles(BinaryWriter writer)
    {
        using var files = new SearchFiles();
        while (true)
        {
            s_halfReady.WaitOne();
            if (s_half is not { } half || IsNew(half.Number)) continue;
            List<(Found, int)> found = [.. half.Found, .. files.Find(half.Query, () => IsNew(half.Number))];
            if (IsNew(half.Number)) continue;
            lock (s_speaking) Write(writer, half.Number, isLast: true, found);
        }
    }

    /// <summary>В чужих файлах и папках бывает что угодно: без того, что не прочиталось, поиск обойдётся.</summary>
    static T Try<T>(Func<T> read, T otherwise)
    {
        try { return read(); }
        catch (Exception) { return otherwise; }
    }

    static bool IsNew(int number) => s_question.Number != number;

    static IEnumerable<(Found, int)> Pick(List<SearchEntry> entries, SearchQuery query) => Order(entries.Select(its => (its.Item, its.Score(query))));
    static IEnumerable<(Found, int)> Order(IEnumerable<(Found Item, int Score)> scored) => scored.Where(its => its.Score > 0).OrderByDescending(its => its.Score).Take(MostOfKind);

    /// <summary>То, что набрали как в окне «Выполнить». Путь назван точно, и он всегда первый, а средство Windows нужно, только если в «Пуске» его нет.</summary>
    static void Add(Found command, List<(Found Item, int Score)> found)
    {
        const int sure = 900;
        if (command.Kind != FoundKind.App)
        {
            int at = found.FindIndex(its => its.Item.Launch.Equals(command.Launch, StringComparison.OrdinalIgnoreCase));
            if (at < 0) found.Add((command, SearchQuery.Best + sure));
            else found[at] = (found[at].Item, SearchQuery.Best + sure); // у места уже есть имя: «Диск D»
        }
        else if (!found.Exists(its => its.Item.Kind == FoundKind.App && (its.Score >= sure || its.Score >= CommandScore && Path.GetFileName(its.Item.Path).Equals(Path.GetFileName(command.Path), StringComparison.OrdinalIgnoreCase)))) found.Add((command, CommandScore));
    }

    static void Draw(BinaryWriter writer, BlockingCollection<(int Side, string Launch, bool IsIcon)> pictures)
    {
        using var guard = new Timer(_ => PInvoke.TerminateProcess(PInvoke.GetCurrentProcess(), 1)); // зависший поток не оборвать, а следующий помощник эту картинку обойдёт
        foreach (var (side, launch, isIcon) in pictures.GetConsumingEnumerable())
        {
            lock (s_speaking)
            {
                writer.Write((byte)Reply.Drawing);
                writer.Write(launch);
                writer.Write(side);
                writer.Flush();
            }
            guard.Change(PicturePatience, Timeout.Infinite);
            var pixels = Try(() => ShellPicture.Draw(launch, side, isIcon), new byte[side * side * 4]);
            guard.Change(Timeout.Infinite, Timeout.Infinite);
            bool isDrawn = pixels.AsSpan().ContainsAnyExcept((byte)0);
            lock (s_speaking)
            {
                writer.Write((byte)Reply.Picture);
                writer.Write(launch);
                writer.Write(side);
                writer.Write(isDrawn);
                if (isDrawn) writer.Write(pixels);
                writer.Flush();
            }
        }
    }
}
