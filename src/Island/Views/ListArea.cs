using System.Numerics;
using Island.Core;
using Island.Rendering;
using Windows.UI.Composition;

namespace Island.Views;

/// <summary>Место в списке: показывает одну запись. Координаты — раздела, в котором лежит список.</summary>
abstract class Cell<T> where T : class
{
    protected Cell(Painter painter) => Visual = painter.Compositor.CreateContainerVisual();

    public ContainerVisual Visual { get; }

    /// <summary>Что здесь лежит сейчас; null — место пустое.</summary>
    public T? Item { get; private set; }

    /// <summary>Элементы, которые отвечают на мышь; верхние раньше.</summary>
    public List<Control> Controls { get; } = [];

    /// <param name="isScrolling">Записи сдвинул сам пользователь, и он знает, куда щёлкает.</param>
    public void Update(T? item, Control? hovered, bool isScrolling)
    {
        bool isSame = item is not null && Item is not null && IsSame(item, Item);
        Item = item;
        Visual.IsVisible = item is not null;
        foreach (var control in Controls)
        {
            control.Show(item is not null);
            if (!isSame && !isScrolling) control.Renew();
        }
        if (item is not null) Paint(item, hovered is not null && Controls.Contains(hovered));
    }

    /// <summary>Та же ли это запись, пусть и обновлённая.</summary>
    protected abstract bool IsSame(T a, T b);

    protected abstract void Paint(T item, bool isHovered);

    protected void Add(Visual visual) => Visual.Children.InsertAtTop(visual);
}

static class ListArea
{
    /// <summary>Толщина полоски, которая показывает место в списке.</summary>
    public const float ThumbSize = 3;
}

/// <summary>
/// Длинный список в небольшом окне. Места в нём постоянные, а колесо мыши меняет то, что в них лежит;
/// по одному лишнему месту с каждого края видно, только пока список едет.
/// </summary>
sealed class ListArea<T> where T : class
{
    static readonly SpringSettings s_scroll = new(0.3, 0.9);

    readonly Painter _painter;
    readonly Vector2 _step;
    readonly ContainerVisual _strip;
    readonly Cell<T>[] _cells;
    readonly SpriteVisual _thumb;
    readonly Vector2 _thumbStart, _track;
    readonly bool _hasThumb;
    IReadOnlyList<T> _items = [];
    Vector3 _thumbAt;
    int _first;

    /// <param name="step">Расстояние между соседними местами; оно же задаёт направление списка.</param>
    /// <param name="createCell">Создаёт место с углом в данной точке.</param>
    /// <param name="thumbGap">Расстояние от записей до полоски, которая показывает место в списке; null — полоски нет.</param>
    /// <param name="thumbInset">На сколько полоска короче самого списка с каждого конца.</param>
    public ListArea(Painter painter, Vector2 position, Vector2 size, Vector2 step, int visibleCount, Func<Vector2, Cell<T>> createCell, float? thumbGap = 7, float thumbInset = 0)
    {
        (_painter, _step, _hasThumb) = (painter, step, thumbGap is not null);
        float gap = thumbGap ?? 0;
        var compositor = painter.Compositor;
        _strip = compositor.CreateContainerVisual();
        _cells = [.. Enumerable.Range(-1, visibleCount + 2).Select(i => createCell(position + step * i))];
        foreach (var cell in _cells) _strip.Children.InsertAtTop(cell.Visual);

        var window = compositor.CreateContainerVisual();
        window.Clip = compositor.CreateRectangleClip(position.X, position.Y, position.X + size.X, position.Y + size.Y);
        window.Children.InsertAtTop(_strip);

        bool isVertical = step.Y > 0;
        (_track, _thumbStart) = isVertical ? (new Vector2(0, size.Y - 2 * thumbInset), position + new Vector2(size.X + gap, thumbInset)) : (new(size.X - 2 * thumbInset, 0), position + new Vector2(thumbInset, size.Y + gap));
        _thumb = painter.CreateSprite(compositor.CreateColorBrush(Palette.Level), _thumbStart, new(ListArea.ThumbSize));

        Visual = compositor.CreateContainerVisual();
        Visual.Children.InsertAtTop(window);
        Visual.Children.InsertAtTop(_thumb);
    }

    public ContainerVisual Visual { get; }

    /// <summary>Записей больше, чем видно.</summary>
    public bool CanScroll => _items.Count > VisibleCount;

    /// <summary>Полоски сейчас не видно: на её месте другое.</summary>
    public bool HidesThumb { get; set; }

    /// <summary>Места, которые видны, когда список стоит.</summary>
    public IEnumerable<Cell<T>> VisibleCells => _cells[1..^1];

    int VisibleCount => _cells.Length - 2;

    public void Update(IReadOnlyList<T> items, Control? hovered) => Update(items, hovered, isScrolling: false);

    void Update(IReadOnlyList<T> items, Control? hovered, bool isScrolling)
    {
        _items = items;
        _first = Math.Clamp(_first, 0, Math.Max(0, items.Count - VisibleCount));
        for (int i = 0; i < _cells.Length; i++) _cells[i].Update(items.ElementAtOrDefault(_first + i - 1), hovered, isScrolling);

        _thumb.IsVisible = _hasThumb && !HidesThumb && CanScroll;
        if (!_thumb.IsVisible) return;
        var size = Vector2.Max(_track * VisibleCount / items.Count, new(ListArea.ThumbSize));
        if (size != _thumb.Size || _thumb.Clip is null)
        {
            _thumb.Size = size;
            _thumb.Clip = _painter.CreateRoundClip(size, ListArea.ThumbSize / 2);
        }
        var offset = new Vector3(_thumbStart + _track * _first / items.Count, 0);
        if (offset == _thumbAt) return; // полоска уже там или едет туда
        _thumbAt = offset;
        if (isScrolling) _painter.Compositor.Spring(_thumb, "Offset", offset, s_scroll);
        else { _thumb.StopAnimation("Offset"); _thumb.Offset = offset; }
    }

    public void Scroll(int steps, Control? hovered)
    {
        int before = _first;
        _first += steps;
        Update(_items, hovered, isScrolling: true);
        if (_first == before) return;
        // Содержимое уже новое, поэтому список ставится туда, где оно было, и едет на своё место. Дальше чем на одну запись отъезжать некуда.
        _strip.StopAnimation("Offset");
        _strip.Offset = new(_step * Math.Sign(_first - before), 0);
        _painter.Compositor.Spring(_strip, "Offset", default, s_scroll);
    }

    /// <summary>Прокручивает так, чтобы эту запись было видно.</summary>
    public void Reveal(int index)
    {
        int steps = index < _first ? index - _first : index >= _first + VisibleCount ? index - _first - VisibleCount + 1 : 0;
        if (steps != 0) Scroll(steps, null);
    }

    public bool IsVisible(int index) => index >= _first && index < _first + VisibleCount;

    /// <summary>Записи сейчас сменятся, но эта, под своим новым номером, должна остаться на виду. Вызывается перед <see cref="Update(IReadOnlyList{T}, Control?)"/>.</summary>
    public void Keep(int index) => _first = Math.Clamp(_first, Math.Max(0, index - VisibleCount + 1), index);

    /// <summary>Убирает записи с экрана. Вернутся они на то же место.</summary>
    public void Hide(Control? hovered)
    {
        int first = _first;
        Update([], hovered);
        _first = first;
    }

    /// <summary>К началу списка: так он выглядит при каждом открытии страницы.</summary>
    public void Rewind() => _first = 0;
}
