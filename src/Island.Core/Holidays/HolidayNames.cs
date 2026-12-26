namespace Island.Core.Holidays;

/// <summary>
/// Названия праздников на языке острова. По-английски календарь присылает их сам, и от названия отрезаются только пометки. А русские есть не для всех: для части стран календарь присылает их по-английски, и у каждого праздника свои варианты: сам день, перенос выходного,
/// дополнительные дни. Поэтому приставки разбираются отдельно, а в таблице лежат только сами праздники. Незнакомое название остаётся как есть.
/// </summary>
sealed class HolidayNames
{
    readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);

    public HolidayNames()
    {
        if (IsEnglish) return; // переводить нечего
        using var stream = typeof(HolidayNames).Assembly.GetManifestResourceStream("HolidayNames")!;
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            int sign = line.IndexOf('=');
            foreach (var variant in line.AsSpan(sign + 1).Split('|')) _names[line.AsSpan(sign + 1)[variant].ToString()] = line[..sign];
        }
    }

    public string Translate(string name)
    {
        name = name.Replace('’', '\'').Trim();
        bool isMoved = false, isExtra = false;
        // По одной приставке за раз: «Summer Bank Holiday (regional holiday)» — это Summer Bank Holiday, а не Summer Bank.
        while (!_names.ContainsKey(name))
        {
            if (Drop(" (tentative)", " (regional holiday)", " (half-day)", " (замена)")) continue;
            if (Drop(" (Substitute Day)", " (substitute)", " observed", " перенесенный выходной день", " перенесённый выходной день")) isMoved = true;
            else if (name.StartsWith("Day off for ", StringComparison.OrdinalIgnoreCase)) (name, isMoved) = (name["Day off for ".Length..], true);
            else if (!IsEnglish && Drop(" Public Sector Holiday", " Joint Holiday", " Holiday", " (Extra holiday)")) isExtra = true; // а по-английски «Summer Bank Holiday» так и называется
            else break;
        }
        if (IsEnglish) return isMoved ? $"{name} (observed)" : name;
        string known = _names.TryGetValue(name, out string? russian) ? russian : Polish(name);
        return isMoved ? $"{known} (перенос выходного)" : isExtra ? $"{known} (выходной)" : known;

        bool Drop(params ReadOnlySpan<string> endings)
        {
            foreach (string ending in endings)
            {
                if (name.Length <= ending.Length || !name.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) continue;
                name = name[..^ending.Length].TrimEnd();
                return true;
            }
            return false;
        }
    }

    /// <summary>В русских названиях у самого календаря встречаются «Новый Год», латинская «P» вместо «Р», строчная буква в начале и дословный перевод.</summary>
    string Polish(string name)
    {
        if (_names.Values.FirstOrDefault(known => known.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } usual) return usual;
        if (name.Length > 1 && name[0] == 'P' && name[1] is >= 'а' and <= 'я') name = 'Р' + name[1..];
        if (name == "Предшествующего Радунице") return "День перед Радуницей";
        return name.Length > 0 ? char.ToUpperInvariant(name[0]) + name[1..] : name;
    }
}
