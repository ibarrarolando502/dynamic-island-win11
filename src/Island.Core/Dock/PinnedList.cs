using System.Globalization;
using System.Text;

namespace Island.Core.Dock;

/// <summary>
/// Закреплённое в «Пуске» самой Windows, каким она его выгружает: {"pinnedList":[{"packagedAppId":"…"},{"desktopAppLink":"%APPDATA%\\…\\Edge.lnk"}]}. Нужны из него только три вида строк по порядку, и ради них разборщик JSON целиком программе ни к чему.
/// </summary>
public static class PinnedList
{
    /// <returns>По порядку: чем названа программа и ярлык ли это.</returns>
    public static List<(string Name, bool IsLink)> Parse(string json)
    {
        List<(string, bool)> found = [];
        string? key = null;
        for (int at = 0; at < json.Length; at++)
        {
            if (json[at] is '{' or ',' or '[' or '}') key = null;
            if (json[at] != '"') continue;
            string text = Read(json, ref at);
            if (key is null) key = text; // за именем поля идёт его значение
            else
            {
                if (text.Length > 0 && key.ToLowerInvariant() is "packagedappid" or "desktopappid" or "desktopapplink") found.Add((text, key.Equals("desktopAppLink", StringComparison.OrdinalIgnoreCase)));
                key = null;
            }
        }
        return found;
    }

    /// <summary>Строка в кавычках; <paramref name="at"/> остаётся на закрывающей.</summary>
    static string Read(string json, ref int at)
    {
        var text = new StringBuilder();
        for (at++; at < json.Length && json[at] != '"'; at++)
        {
            if (json[at] != '\\' || at + 1 >= json.Length)
            {
                text.Append(json[at]);
                continue;
            }
            at++;
            if (json[at] == 'u' && at + 4 < json.Length && ushort.TryParse(json.AsSpan(at + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort code))
            {
                text.Append((char)code);
                at += 4;
            }
            else text.Append(json[at] switch { 'n' => '\n', 't' => '\t', 'r' => '\r', var its => its });
        }
        return text.ToString();
    }
}
