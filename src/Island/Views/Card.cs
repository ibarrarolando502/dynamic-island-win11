using System.Numerics;
using Island.Interop;
using Island.Rendering;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Views;

/// <summary>Раскрытый остров показывает одну карточку. Меню на ней нет: другую открывают своей клавишей.</summary>
abstract class Card(Painter painter, float height) : Section(painter, default)
{
    /// <summary>Ширина у всех карточек одна: когда их сменяют, края острова стоят на месте. Задаёт её календарь, где рядом со списком событий стоят месяц и время.</summary>
    public const float Width = 492;
    /// <summary>Выше карточек не бывает: под такую готово окно острова.</summary>
    public const float MaxHeight = 380;

    /// <summary>Сколько места карточке нужно сейчас.</summary>
    public float Height { get; protected set; } = height;

    public virtual Equalizer? Equalizer => null;

    /// <summary>Открытая клавишей, карточка берёт себе и клавиатуру: в ней печатают или ходят стрелками.</summary>
    public virtual bool TakesKeyboard => false;

    /// <summary>Столько секунд она держит клавиатуру, если к ней не прикасаются.</summary>
    public virtual double Patience => 12;

    /// <summary>В карточке что-то набрано и ещё не записано: сама собой она тогда не закрывается.</summary>
    public virtual bool HasDraft => false;

    /// <summary>Карточка появилась на экране.</summary>
    public virtual void Open(double now) { }
    /// <summary>Карточка ушла с экрана: остров свернулся или показал другую.</summary>
    public virtual void Close() { }

    /// <summary>Повернули колесо мыши: плюс — на себя.</summary>
    public virtual void Scroll(int steps) { }

    // Приходят, только пока клавиатура у острова.
    public virtual void Type(char letter) { }
    /// <returns>false, если клавиша карточке не нужна: Esc тогда закрывает остров.</returns>
    public virtual bool Press(VIRTUAL_KEY key) => false;

    /// <summary>Правый щелчок: по элементу или, если null, мимо всех.</summary>
    public virtual void RightClick(Control? control) { }

    protected TextLabel Label(TextStyle style, float x, float y, float width, float height, TextAlignment alignment = TextAlignment.Left)
    {
        var label = new TextLabel(Painter, style, new(x, y), new(width, height), alignment);
        Add(label.Visual);
        return label;
    }
}
