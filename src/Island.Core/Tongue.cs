namespace Island.Core;

/// <summary>
/// Язык, на котором остров говорит. Русская и английская надписи стоят в коде рядом: так ни одну не забыть, а на словари не нужна память. Язык выбирают в настройках, а до того он такой же, как у Windows.
/// Готовую надпись нельзя хранить в статическом поле: язык меняют и на ходу.
/// </summary>
public static class Tongue
{
    public static bool IsEnglish { get; set; }

    /// <summary>Надпись на нынешнем языке.</summary>
    public static string L(string russian, string english) => IsEnglish ? english : russian;
}
