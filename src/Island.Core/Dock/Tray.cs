using System.Buffers.Binary;
using System.Drawing;
using System.Runtime.InteropServices;

namespace Island.Core.Dock;

/// <summary>Чем программа называет свой значок: окном и номером или, если захотела, одним GUID.</summary>
public readonly record struct TrayKey(nint Window, uint Id, Guid Guid);

/// <summary>Значок программы у часов.</summary>
/// <param name="Callback">Сообщение, которым программа просит говорить ей о мыши.</param>
/// <param name="Version">Как именно говорить: 0, 3 или 4, см. <see cref="TrayMessages"/>.</param>
/// <param name="Tip">Подсказка; бывает пустой и бывает в несколько строк.</param>
public sealed record TrayItem(TrayKey Key, uint Callback, uint Version, string Tip, Picture? Icon, bool IsHidden)
{
    /// <summary>Программа просила обычную подсказку. Спрашивают об этом только у версии 4, но версию программа называет уже после подсказки.</summary>
    internal bool AsksForTip { get; init; }

    /// <summary>Версию программа не называла: это догадка, см. <see cref="TrayNote.LikelyVersion"/>.</summary>
    internal bool IsGuessed { get; init; }

    /// <summary>Подсказку программа рисует сама, когда ей скажут о наведении; наша рядом с ней была бы второй. Впрочем, многие о ней просто забыли.</summary>
    public bool HasOwnTip => Version == 4 && !AsksForTip;

    internal bool IsSame(TrayItem other) => this with { Icon = null } == other with { Icon = null }
        && (Icon is null ? other.Icon is null : other.Icon is not null && Icon.IsSame(other.Icon));
}

public enum TrayPress { Click, DoubleClick, RightClick, MiddleClick, Enter, Leave }

public interface ITrayIcons
{
    /// <summary>Только видимые, в порядке появления.</summary>
    IReadOnlyList<TrayItem> Items { get; }
    /// <summary>Приходит в потоке интерфейса и только когда что-то действительно изменилось.</summary>
    event Action? Changed;
    /// <summary>Двойной щелчок — это Click и вслед за ним DoubleClick, как и у Windows.</summary>
    /// <param name="at">Точка экрана в физических пикселях: у неё программа откроет своё меню.</param>
    void Press(TrayItem item, TrayPress press, Point at);
}

public enum TrayCommand : uint { Add, Modify, Delete, SetFocus, SetVersion }

/// <summary>То, что программа сказала через Shell_NotifyIcon. Дескрипторы в сообщении 32-битные у любых программ: 64-битные Windows укорачивает сама.</summary>
public readonly record struct TrayNote(TrayCommand Command, TrayKey Key, uint Flags, uint Callback, nint Icon, string Tip, uint State, uint StateMask, uint Version)
{
    const uint HasCallback = 1, HasIcon = 2, HasTip = 4, HasState = 8, HasInfo = 0x10, HasGuid = 0x20, ShowsTip = 0x80, Hidden = 1;
    internal const uint Signature = 0x34753423;
    /// <summary>Подпись и команда; за ними идёт NOTIFYICONDATA.</summary>
    const int Head = 8;

    public bool CarriesIcon => (Flags & HasIcon) != 0;
    public bool CarriesCallback => (Flags & HasCallback) != 0;

    /// <summary>
    /// Как с программой, скорее всего, говорить о мыши, если назвала она это ещё до острова. Запись о значке программы заполняют один раз и шлют снова и снова, и версия в ней остаётся;
    /// только у сообщений с окошком на её месте лежит другое. Обычную подсказку просит версия 4, но бывает, что и программа, которая версии не называла. Третья подходит обеим: щелчок приходит в том же виде,
    /// что и при нулевой, а вслед за ним и те слова, которых ждёт четвёртая.
    /// </summary>
    internal uint LikelyVersion => Version is 3 or 4 && (Flags & HasInfo) == 0 ? Version : (Flags & ShowsTip) != 0 ? 3u : 0;

    /// <returns>null, если это не сообщение о значке.</returns>
    public static TrayNote? Read(ReadOnlySpan<byte> body)
    {
        if (body.Length < Head + 24 || Number(body, 0) != Signature || Number(body, 4) > (uint)TrayCommand.SetVersion) return null;
        var data = body[Head..];
        // Структура росла от версии к версии Windows, и программа вправе прислать старую: чего в ней нет, то равно нулю.
        int size = (int)Math.Min(Number(data, 0), (uint)data.Length);
        if (size < 24) return null;
        data = data[..size];
        uint flags = Number(data, 12);
        var tip = MemoryMarshal.Cast<byte, char>(data[24..Math.Min(size, size < 280 ? 24 + 128 : 280)]);
        int end = tip.IndexOf('\0');
        return new((TrayCommand)Number(body, 4),
            new((int)Number(data, 4), Number(data, 8), (flags & HasGuid) != 0 && size >= 952 ? new Guid(data.Slice(936, 16)) : default),
            flags, Number(data, 16), (int)Number(data, 20), new string(end < 0 ? tip : tip[..end]), Number(data, 280), Number(data, 284), Number(data, 800));
    }

    internal static uint Number(ReadOnlySpan<byte> data, int at) => at + 4 <= data.Length ? BinaryPrimitives.ReadUInt32LittleEndian(data[at..]) : 0;

    /// <summary>Значок после этого сообщения. Меняется только то, что названо во флагах.</summary>
    internal TrayItem Change(TrayItem item, Picture? icon)
    {
        if ((Flags & HasCallback) != 0) item = item with { Callback = Callback };
        if (CarriesIcon) item = item with { Icon = icon };
        if ((Flags & HasTip) != 0) item = item with { Tip = Tip, AsksForTip = (Flags & ShowsTip) != 0 };
        if ((Flags & HasState) != 0 && (StateMask & Hidden) != 0) item = item with { IsHidden = (State & Hidden) != 0 };
        return item;
    }
}

/// <summary>Вопрос Shell_NotifyIconGetRect: где на экране значок. В ответ помещаются два числа, поэтому спрашивают дважды: о размере и о левом верхнем угле.</summary>
public readonly record struct TrayQuestion(TrayKey Key, bool IsAboutSize)
{
    public static TrayQuestion? Read(ReadOnlySpan<byte> body) =>
        body.Length < 40 || TrayNote.Number(body, 0) != TrayNote.Signature || TrayNote.Number(body, 4) is not (1 or 2) ? null
        : new(new((int)TrayNote.Number(body, 16), TrayNote.Number(body, 20), new Guid(body.Slice(24, 16))), TrayNote.Number(body, 4) == 2);
}

/// <summary>Значки, о которых рассказали программы.</summary>
public sealed class TrayList
{
    /// <summary>Громкость, сеть и батарея самой Windows: это не программы, и на панели у них своё место.</summary>
    static readonly Guid[] s_system = [new("7820ae73-23e3-4229-82c1-e41cb67d5b9c"), new("7820ae74-23e3-4229-82c1-e41cb67d5b9c"), new("7820ae75-23e3-4229-82c1-e41cb67d5b9c")];

    readonly List<TrayItem> _all = [];

    public TrayItem[] Visible => [.. _all.Where(item => !item.IsHidden)];

    /// <param name="icon">Картинка из этого же сообщения; null, если её в нём нет или прочесть её не вышло.</param>
    /// <param name="isChanged">Изменилось ли что-нибудь на самом деле: программы присылают одно и то же по многу раз.</param>
    /// <returns>Есть ли теперь такой значок, а для удаления — был ли он.</returns>
    public bool Apply(TrayNote note, Picture? icon, out bool isChanged)
    {
        isChanged = false;
        if (s_system.Contains(note.Key.Guid)) return false;
        int at = Find(note.Key);
        if (note.Command == TrayCommand.Add && at < 0)
        {
            var added = note.Change(new(note.Key, 0, 0, "", null, false), icon);
            _all.Add(added);
            isChanged = !added.IsHidden;
            return true;
        }
        if (at < 0) return false;

        var item = _all[at];
        if (note.Command == TrayCommand.Delete)
        {
            _all.RemoveAt(at);
            isChanged = !item.IsHidden;
            return true;
        }
        var changed = item;
        if (note.Command == TrayCommand.SetVersion)
        {
            if (note.Version is not (0 or 3 or 4)) return false;
            changed = item with { Version = note.Version, IsGuessed = false };
        }
        else if (note.Command is TrayCommand.Add or TrayCommand.Modify)
        {
            changed = note.Change(item, icon);
            // Программа с GUID запустилась заново: значок тот же, а окно у него новое. А если остров о нём лишь догадывался, теперь она расскажет о себе сама.
            if (note.Command == TrayCommand.Add) changed = changed with { Key = note.Key, Version = item.IsGuessed ? 0 : item.Version, IsGuessed = false };
        }
        _all[at] = changed;
        isChanged = !(item.IsHidden && changed.IsHidden) && !changed.IsSame(item);
        return true;
    }

    /// <summary>Принимает значок, о котором узнали не с начала. Нужно, чтобы программа назвала и картинку, и как ей говорить о мыши: иначе он был бы пустым местом.</summary>
    /// <returns>Появился ли он.</returns>
    public bool Adopt(TrayNote note, Picture? icon)
    {
        if (note.Command != TrayCommand.Modify || icon is null || !note.CarriesCallback || Find(note.Key) >= 0 || !Apply(note with { Command = TrayCommand.Add }, icon, out bool isChanged)) return false;
        _all[^1] = _all[^1] with { Version = note.LikelyVersion, IsGuessed = true };
        return isChanged;
    }

    /// <summary>Убирает значки, чьих окон больше нет: программу оборвали, и попрощаться она не успела.</summary>
    /// <returns>Пропало ли что-нибудь видимое.</returns>
    public bool Sweep(Func<nint, bool> isAlive)
    {
        int before = _all.Count(item => !item.IsHidden);
        _all.RemoveAll(item => !isAlive(item.Key.Window));
        return _all.Count(item => !item.IsHidden) != before;
    }

    public TrayItem? this[TrayKey key] => Find(key) is >= 0 and int at ? _all[at] : null;

    int Find(TrayKey key) => _all.FindIndex(key.Guid != default
        ? item => item.Key.Guid == key.Guid
        : item => item.Key.Window == key.Window && item.Key.Id == key.Id);
}

/// <summary>Что именно сказать программе о мыши. Последовательности те же, что у проводника.</summary>
public static class TrayMessages
{
    const uint MouseMove = 0x200, LeftDown = 0x201, LeftUp = 0x202, LeftDouble = 0x203, RightDown = 0x204, RightUp = 0x205, MiddleDown = 0x207, MiddleUp = 0x208,
        ContextMenu = 0x7B, Select = 0x400, PopupOpen = 0x406, PopupClose = 0x407;

    public static (nuint W, nint L)[] For(TrayItem item, TrayPress press, Point at)
    {
        uint[] messages = press switch
        {
            TrayPress.Click => [LeftDown, LeftUp, Select],
            TrayPress.DoubleClick => [LeftDouble, LeftUp],
            TrayPress.RightClick => [RightDown, RightUp, ContextMenu],
            TrayPress.MiddleClick => [MiddleDown, MiddleUp],
            TrayPress.Enter => [MouseMove, PopupOpen],
            _ => [PopupClose],
        };
        return [.. messages.Where(message => message switch
        {
            Select or ContextMenu => item.Version >= 3,
            PopupOpen or PopupClose => item.Version == 4 && item.HasOwnTip,
            _ => true,
        }).Select(message => item.Version == 4
            ? ((nuint)Pack(at.X, at.Y), (nint)(int)Pack((int)message, (int)item.Key.Id))
            : ((nuint)item.Key.Id, (nint)message))];
    }

    /// <summary>Два 16-битных числа в одном. У экрана левее или выше главного координаты отрицательные.</summary>
    public static uint Pack(int low, int high) => (ushort)low | (uint)(ushort)high << 16;
}

public static class TrayPicture
{
    const int MaxSize = 32;

    /// <summary>Картинка из двух половин значка Windows. Все строки идут сверху вниз, по четыре байта на точку.</summary>
    /// <param name="color">BGRA с неумноженной альфой; null у чёрно-белого значка: у него цвет лежит в нижней половине маски.</param>
    /// <param name="mask">Белое — прозрачно.</param>
    public static Picture? Compose(byte[]? color, byte[] mask, int width, int height)
    {
        int length = 4 * width * height;
        if (length == 0 || mask.Length < (color is null ? 2 * length : length) || color?.Length < length) return null;
        // У старых значков альфы нет вовсе, и там, где она должна быть, стоят нули.
        bool hasAlpha = false;
        for (int i = 3; color is not null && !hasAlpha && i < length; i += 4) hasAlpha = color[i] != 0;

        int side = Math.Max(width, height), left = (side - width) / 2, top = (side - height) / 2;
        var pixels = new byte[4 * side * side];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int from = 4 * (y * width + x), to = 4 * ((top + y) * side + left + x);
                bool isClear = mask[from] != 0;
                // Чёрно-белый значок умеет ещё и обращать цвет под собой. Панель тёмная, поэтому такие точки на ней белые: белый у них и цвет.
                int alpha = hasAlpha ? color![from + 3] : !isClear || color is null && mask[length + from] != 0 ? 255 : 0;
                for (int i = 0; i < 3; i++) pixels[to + i] = (byte)((color is null ? mask[length + from + i] : color[from + i]) * alpha / 255);
                pixels[to + 3] = (byte)alpha;
            }
        return side <= MaxSize ? new(pixels, side) : Shrink(pixels, side);
    }

    /// <summary>Каждая новая точка — среднее по тому, что она накрыла: альфа уже умножена, и прозрачное цвета не портит.</summary>
    static Picture Shrink(byte[] source, int side)
    {
        var pixels = new byte[4 * MaxSize * MaxSize];
        float step = (float)side / MaxSize;
        for (int y = 0; y < MaxSize; y++)
            for (int x = 0; x < MaxSize; x++)
            {
                float b = 0, g = 0, r = 0, a = 0;
                for (int row = (int)(y * step); row < Math.Min(side, (y + 1) * step); row++)
                    for (int column = (int)(x * step); column < Math.Min(side, (x + 1) * step); column++)
                    {
                        float share = (Math.Min(row + 1, (y + 1) * step) - Math.Max(row, y * step)) * (Math.Min(column + 1, (x + 1) * step) - Math.Max(column, x * step));
                        int from = 4 * (row * side + column);
                        (b, g, r, a) = (b + share * source[from], g + share * source[from + 1], r + share * source[from + 2], a + share * source[from + 3]);
                    }
                int to = 4 * (y * MaxSize + x);
                float whole = step * step;
                (pixels[to], pixels[to + 1], pixels[to + 2], pixels[to + 3]) = ((byte)(b / whole + 0.5f), (byte)(g / whole + 0.5f), (byte)(r / whole + 0.5f), (byte)(a / whole + 0.5f));
            }
        return new(pixels, MaxSize);
    }
}
