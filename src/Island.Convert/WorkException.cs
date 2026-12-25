namespace Island.Convert;

/// <summary>Неудача, причину которой можно показать человеку: со строчной буквы и без точки.</summary>
public sealed class WorkException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Не прочитался один из файлов.</summary>
public sealed class FileException(string name, Exception reason) : Exception(reason.Message, reason)
{
    public string Name => name;
}
