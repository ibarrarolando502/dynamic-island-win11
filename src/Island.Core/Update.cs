using System.Security.Cryptography;
using System.Text;

namespace Island.Core;

/// <summary>
/// Описание новой версии, которое лежит рядом с ней на GitHub в файле update.txt. Первая строка — «version 1.0.1», вторая — «sha256» и отпечаток установщика,
/// дальше что нового, а последняя — «signature» и подпись всего, что выше. Подписывает автор своим ключом: даже тот, кто завладел бы страницей на GitHub,
/// не смог бы подсунуть острову другую программу.
/// </summary>
/// <param name="Hash">SHA-256 установщика.</param>
public sealed record Update(Version Version, string Hash, string Notes)
{
    const string VersionWord = "version ", HashWord = "sha256 ", SignatureWord = "signature ";

    /// <summary>
    /// Что нового, на языке острова. Английский текст стоит в описании после русского, отдельной строкой с пометкой «en:». Если его нет, годится и русский: у прежних выпусков он единственный.
    /// </summary>
    public static string InTongue(string notes)
    {
        const string mark = "en: ";
        string[] lines = notes.Split('\n'), english = [.. lines.Where(line => line.StartsWith(mark, StringComparison.Ordinal)).Select(line => line[mark.Length..])], russian = [.. lines.Where(line => !line.StartsWith(mark, StringComparison.Ordinal))];
        return string.Join('\n', IsEnglish && english.Length > 0 || russian.Length == 0 ? english : russian).Trim();
    }

    /// <param name="publicKey">Открытая часть ключа, SubjectPublicKeyInfo; кривая P-256.</param>
    /// <returns>null, если описание повреждено или подписано не тем ключом.</returns>
    public static Update? Read(string text, ReadOnlySpan<byte> publicKey)
    {
        text = text.ReplaceLineEndings("\n");
        int end = text.LastIndexOf("\n" + SignatureWord, StringComparison.Ordinal) + 1;
        if (end == 0) return null;
        string signed = text[..end];
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(publicKey, out _);
            if (!key.VerifyData(Encoding.UTF8.GetBytes(signed), System.Convert.FromBase64String(text[(end + SignatureWord.Length)..].Trim()), HashAlgorithmName.SHA256)) return null;
        }
        catch (Exception e) when (e is FormatException or CryptographicException) { return null; }

        string[] lines = signed.TrimEnd('\n').Split('\n');
        if (lines is not [var first, var second, .. var notes] || !first.StartsWith(VersionWord) || !second.StartsWith(HashWord)) return null;
        string hash = second[HashWord.Length..].Trim().ToUpperInvariant();
        return Version.TryParse(first[VersionWord.Length..].Trim(), out var version) && hash.Length == 64 && hash.All(char.IsAsciiHexDigit)
            ? new(Normal(version), hash, string.Join('\n', notes).Trim()) : null;
    }

    /// <summary>1.0 и 1.0.0 — одно и то же, а Version считает первую старше.</summary>
    public static Version Normal(Version version) => new(version.Major, version.Minor, Math.Max(0, version.Build));
}
