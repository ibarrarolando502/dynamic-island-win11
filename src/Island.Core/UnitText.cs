using System.Globalization;

namespace Island.Core;

/// <summary>Объёмы и скорости с двумя-тремя значащими цифрами и запятой, как принято в русском тексте.</summary>
public static class UnitText
{
    static readonly string[] s_units = ["КБ", "МБ", "ГБ"];

    /// <summary>840 КБ/с, 1,2 МБ/с, 112 МБ/с.</summary>
    public static string Speed(double bytesPerSecond)
    {
        double value = Math.Max(0, bytesPerSecond) / 1024;
        int unit = 0;
        for (; value >= 999.5 && unit < s_units.Length - 1; unit++) value /= 1024;
        return $"{Number(value, unit > 0 && value < 9.95 ? 1 : 0)} {s_units[unit]}/с";
    }

    /// <summary>12,4 ГБ. Для полного объёма памяти дроби не нужны: Windows не считает того, что забрало себе оборудование.</summary>
    public static string Gigabytes(ulong bytes, bool isRound = false) => $"{Number(bytes / (double)(1L << 30), isRound ? 0 : 1)} ГБ";

    static string Number(double value, int digits) => value.ToString(digits == 0 ? "0" : "0.0", CultureInfo.InvariantCulture).Replace('.', ',');
}
