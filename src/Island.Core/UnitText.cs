using System.Globalization;

namespace Island.Core;

/// <summary>Объёмы и скорости с двумя-тремя значащими цифрами; в русском тексте с запятой, в английском с точкой.</summary>
public static class UnitText
{
    const int Gigabyte = 2;

    static string UnitOf(int unit) => unit switch { 0 => L("КБ", "KB"), 1 => L("МБ", "MB"), _ => L("ГБ", "GB") };

    /// <summary>840 КБ/с, 1,2 МБ/с, 112 МБ/с.</summary>
    public static string Speed(double bytesPerSecond)
    {
        double value = Math.Max(0, bytesPerSecond) / 1024;
        int unit = 0;
        for (; value >= 999.5 && unit < Gigabyte; unit++) value /= 1024;
        return $"{Number(value, unit > 0 && value < 9.95 ? 1 : 0)} {UnitOf(unit)}{L("/с", "/s")}";
    }

    /// <summary>840 КБ, 1,2 МБ, 112 МБ. Меньше килобайта не бывает: проводник считает так же.</summary>
    public static string Bytes(long bytes)
    {
        double value = Math.Max(1, bytes / 1024d);
        int unit = 0;
        for (; value >= 999.5 && unit < Gigabyte; unit++) value /= 1024;
        return $"{Number(value, unit > 0 && value < 9.95 ? 1 : 0)} {UnitOf(unit)}";
    }

    /// <summary>12,4 ГБ. Для полного объёма памяти дроби не нужны: Windows не считает того, что забрало себе оборудование.</summary>
    public static string Gigabytes(ulong bytes, bool isRound = false) => $"{Number(bytes / (double)(1L << 30), isRound ? 0 : 1)} {UnitOf(Gigabyte)}";

    static string Number(double value, int digits) => value.ToString(digits == 0 ? "0" : "0.0", CultureInfo.InvariantCulture).Replace('.', IsEnglish ? '.' : ',');
}
