namespace Island.Core;

/// <summary>Раскрытый остров показывает одну карточку. Меню между ними нет: каждую открывают своей клавишей или щелчком по тому, что видно на свёрнутом острове.</summary>
public enum CardKind { Player, Calendar, Timer, Files, Notifications, Favorites, System, /// <summary>Подсказки при первом запуске.</summary>
    Tips }

public enum PeekKind { Notification, Reminder, Updated, FilesRefused, FilesDone, FilesFailed, Microphone, SoundDevice, Brightness, TaskbarReturned }

/// <summary>Короткое сообщение на свёрнутом острове: крупнее индикатора громкости, но меньше карточки.</summary>
/// <param name="Icon">Фотография отправителя или значок программы; без картинки рисуется значок по <paramref name="Kind"/>.</param>
/// <param name="Day">Какой день показать в календаре; null, если событие есть среди ближайших.</param>
/// <param name="Figure">Число, ради которого сообщение пришло: во сколько начало. Стоит крупно на месте значка.</param>
/// <param name="Device">Куда теперь идёт звук: от этого зависит значок.</param>
/// <param name="Badge">Маленький значок в углу фотографии: откуда пишут.</param>
public sealed record Peek(PeekKind Kind, string Title, string Text, Picture? Icon = null, DateTime? Day = null, string Figure = "", SoundDeviceKind Device = SoundDeviceKind.Speakers, Picture? Badge = null)
{
    /// <summary>Карточка, которую открывает щелчок. У остальных сообщений её нет: уведомление, например, открывает свою программу.</summary>
    public CardKind? Card => Kind switch
    {
        PeekKind.Reminder => CardKind.Calendar,
        PeekKind.FilesRefused or PeekKind.FilesDone or PeekKind.FilesFailed => CardKind.Files,
        PeekKind.SoundDevice => CardKind.Player,
        _ => null,
    };
}
