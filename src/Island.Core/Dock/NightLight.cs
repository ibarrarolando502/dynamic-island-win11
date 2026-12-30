namespace Island.Core.Dock;

/// <summary>
/// Запись, в которой Windows помнит, включён ли ночной свет. Это предмет Bond (CompactBinary v1): поле — байт с видом и номером, за ним значение; ноль закрывает предмет.
/// Снаружи лежит обёртка с временем записи, внутри неё — кусок байтов с самим состоянием: он начинается так же, а поле 0 в нём есть, только пока свет включён.
/// </summary>
public static class NightLight
{
    static ReadOnlySpan<byte> Head => [0x43, 0x42, 0x01, 0x00]; // «CB», версия 1
    static ReadOnlySpan<byte> Mark => [0x0A, 0x02, 0x01, 0x00];
    /// <summary>Обёртка куска: поле 1, внутри него список байтов.</summary>
    static ReadOnlySpan<byte> Wrap => [0x2A, 0x2B, 0x0E];
    static ReadOnlySpan<byte> On => [0x10, 0x00];
    /// <summary>За ним в обёртке время, в секундах.</summary>
    static ReadOnlySpan<byte> When => [0x2A, 0x06];

    /// <summary>Когда запись сделали; 0, если этого в ней нет.</summary>
    static ulong TimeOf(ReadOnlySpan<byte> record)
    {
        int at = Head.Length + Mark.Length;
        if (record.Length <= at || !record[at..].StartsWith(When)) return 0;
        var rest = record[(at + When.Length)..];
        return ReadNumber(ref rest);
    }

    /// <returns>null, если это не та запись.</returns>
    public static bool? IsOn(ReadOnlySpan<byte> record)
    {
        if (!record.StartsWith(Head)) return null;
        int at = record.IndexOf(Wrap);
        if (at < 0) return false; // свет ещё ни разу не включали: внутри пусто
        var state = record[(at + Wrap.Length)..];
        int size = (int)ReadNumber(ref state);
        return size > state.Length || !state.StartsWith(Head) ? null : state[Head.Length..].StartsWith(On);
    }

    /// <summary>Новая запись целиком. Время в ней нужно: Windows примет только ту, что новее прежней, а считает она целыми секундами. Поэтому второй щелчок за ту же секунду — и часы, которые перевели назад, — получают время чуть позже прежнего.</summary>
    /// <param name="before">Запись, которая есть сейчас.</param>
    public static byte[] Write(bool isOn, DateTimeOffset now, ReadOnlySpan<byte> before = default)
    {
        List<byte> state = [.. Head];
        if (isOn) state.AddRange(On);
        state.AddRange([0xD0, 0x0A, 0x02, 0xC6, 0x14]); // поле 10 — единица, поле 20 — когда переключили
        WriteNumber(state, (ulong)now.ToFileTime());
        state.Add(0);

        List<byte> record = [.. Head, .. Mark, .. When];
        WriteNumber(record, Math.Max((ulong)now.ToUnixTimeSeconds(), TimeOf(before) + 2));
        record.AddRange(Wrap);
        WriteNumber(record, (ulong)state.Count);
        record.AddRange(state);
        record.AddRange([0, 0, 0]);
        return [.. record];
    }

    /// <summary>По семь бит в байте, младшие первыми; старший бит говорит, что число ещё не кончилось.</summary>
    static ulong ReadNumber(ref ReadOnlySpan<byte> from)
    {
        ulong number = 0;
        for (int shift = 0; from.Length > 0 && shift < 64; shift += 7)
        {
            byte its = from[0];
            from = from[1..];
            number |= (ulong)(its & 0x7F) << shift;
            if (its < 0x80) break;
        }
        return number;
    }

    static void WriteNumber(List<byte> to, ulong number)
    {
        for (; number >= 0x80; number >>= 7) to.Add((byte)(number | 0x80));
        to.Add((byte)number);
    }
}
