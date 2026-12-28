using System.Drawing;
using System.Numerics;
using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Island.Views;
using Windows.UI.Composition;

namespace Island.Dock;

/// <summary>
/// Страница звука, как в быстрых настройках Windows: куда он идёт, пространственный ли он и как громко звучит каждая программа. Открывается на месте карточки, уголком справа от громкости.
/// </summary>
sealed class SoundCard : QuickSheet
{
    /// <summary>Выходов показано не больше стольких, а на низком экране и меньше: весь список есть в параметрах Windows.</summary>
    const int MaxOutputs = 5, MinOutputs = 2;
    /// <summary>Место стольким программам оставлено всегда, когда оно есть; остальные листает колесо.</summary>
    const int FewApps = 2;
    /// <summary>Столько секунд галочка стоит у выбранного, пока Windows переводит туда звук. Если не вышло, она возвращается.</summary>
    const double SwitchTime = 2;
    const float WheelStep = 0.02f;

    readonly DockHost _host;
    readonly float _room;
    readonly Action _back;
    readonly Thumb _thumb;
    string _wanted = "";
    double _wantedUntil = double.NegativeInfinity;
    int _first, _rows;

    /// <param name="room">Выше этого карточке быть нельзя.</param>
    /// <param name="back">Возвращает саму карточку.</param>
    public SoundCard(Painter painter, DockHost host, float room, Action back) : base(painter)
    {
        (_host, _room, _back) = (host, room, back);
        Add((_thumb = new(painter)).Visual);
    }

    IslandServices Island => _host.Island;
    IMixerService Mixer => _host.Services.Mixer;
    ISpatialService Spatial => _host.Services.Spatial;

    static RowLook LookOf(SoundDevice device)
    {
        var (what, whose) = device.Parts;
        return new(Icons.For(device.Kind), what, whose);
    }

    protected override double Compose(double now)
    {
        double next = Never;
        var items = Mixer.Items;
        PutHead(L("Звук", "Sound"), _back, Mixer.Reset).Set(items.Any(its => its.IsMuted || its.Level < 0.995f) ? L("Сбросить", "Reset") : "");

        string current = Island.Devices.Current?.Id ?? "";
        if (now >= _wantedUntil || current == _wanted) _wanted = "";
        else next = _wantedUntil;
        const float line = 17;
        float rest = 2 * line + Spatial.Items.Count * RowHeight;
        int outputs = Math.Clamp((int)((RoomLeft(_room, rest) - FewApps * RowHeight) / RowHeight), MinOutputs, MaxOutputs);
        foreach (var device in Outputs(outputs))
        {
            bool isChosen = device.Id == (_wanted.Length > 0 ? _wanted : current);
            PutRow(device.Id, () => Choose(device)).Set(LookOf(device) with { IsLit = isChosen, Mark = isChosen ? RowMark.Check : RowMark.None, IsBusy = isChosen && _wanted.Length > 0 });
        }

        if (Spatial.Items.Count > 0) PutLine("spatial");
        foreach (var format in Spatial.Items)
        {
            // Строка включает его и выключает, как и все остальные с галочкой: отдельное «выключен» не нужно.
            bool isOn = format.Id == Spatial.Current;
            PutRow("format " + format.Id, () => Spatial.Choose(format.Id == Spatial.Current ? "" : format.Id)).Set(new(Icons.Spatial, format.Name, L("пространственный звук", "spatial sound"), isOn, isOn ? RowMark.Check : RowMark.None));
        }

        if (items.Count > 0 || Mixer.IsReady) PutLine("apps");
        if (items.Count == 0 && Mixer.IsReady) PutNote(L("Сейчас ни одна программа не звучит", "No app is playing sound"));
        _rows = Math.Min(items.Count, Math.Max(1, (int)(RoomLeft(_room) / RowHeight)));
        ScrollTo(_first);
        AppStrip? highest = null;
        foreach (var item in items.Skip(_first).Take(_rows))
        {
            var strip = Put("app " + item.Id, () => new AppStrip(Painter, item.Id, Mixer));
            next = Math.Min(next, strip.Set(item, now));
            highest ??= strip;
        }
        _thumb.Show(items.Count > _rows ? RoomTaken - _rows * RowHeight : null, _rows * RowHeight, _first, _rows, items.Count);
        return next;
    }

    /// <summary>Нынешний выход среди них есть всегда.</summary>
    IEnumerable<SoundDevice> Outputs(int most)
    {
        var (items, current) = (Island.Devices.Items, Island.Devices.Current);
        return items.Count <= most || current is null || items.Take(most).Contains(current) ? items.Take(most) : [.. items.Take(most - 1), current];
    }

    void Choose(SoundDevice device)
    {
        if (device.Id == Island.Devices.Current?.Id && _wanted.Length == 0) return;
        (_wanted, _wantedUntil) = (device.Id, Clock.Now + SwitchTime);
        Island.Devices.Choose(device);
    }

    /// <summary>Наушники Windows отличает не всегда, и правый щелчок поправляет её, как и в плеере острова.</summary>
    public override void Click(Control control, MouseButton button, Point point)
    {
        if (button == MouseButton.Right && Island.Devices.Items.FirstOrDefault(device => IsRow(control, device.Id)) is { } device) Island.Devices.Mark(device, isHeadphones: device.Kind != SoundDeviceKind.Headphones);
    }

    /// <summary>Если все программы на виду, колесо над строкой одной из них меняет её громкость, а если нет — листает список. В другом месте страницы оно меняет общую.</summary>
    /// <returns>false, если общую.</returns>
    public override bool Scroll(int steps, Vector2 point)
    {
        if (StripAt(point) is not AppStrip strip) return false;
        if (IsPressed) return true;
        if (Mixer.Items.Count > _rows) ScrollTo(_first + steps);
        else if (Mixer.Items.FirstOrDefault(its => its.Id == strip.Id) is { } item) Mixer.SetLevel(item.Id, MathF.Round((item.Level - steps * WheelStep) * 100) / 100);
        return true;
    }

    void ScrollTo(int first) => _first = Math.Clamp(first, 0, Math.Max(0, Mixer.Items.Count - _rows));

    /// <summary>Программа в микшере: значок, имя, полоса и число. Щелчок по значку выключает её звук.</summary>
    sealed class AppStrip : Strip
    {
        const float IconSize = 20, NameRoom = 108, BarLeft = TextLeft + NameRoom + 8, NumberRoom = 34, Bar = End - NumberRoom - 6 - BarLeft, Middle = RowHeight / 2;

        readonly IconButton _icon;
        readonly TextLabel _name, _number, _off;
        readonly LevelSlider _slider;

        public AppStrip(Painter painter, string id, IMixerService mixer) : base(painter, RowHeight)
        {
            Id = id;
            _icon = Add(new IconButton(painter, new(IconMiddle, Middle), IconSize, () => mixer.ToggleMute(id)));
            Add((_name = new(painter, TextStyle.Caption, new(TextLeft, -1), new(NameRoom, RowHeight))).Visual);
            _slider = Add(new LevelSlider(painter, new(BarLeft, Middle - LevelSlider.Height / 2), Bar, level => mixer.SetLevel(id, level), isCalm: true));
            Add((_number = new(painter, TextStyle.Counter(13), new(End - NumberRoom, Middle - 11), new(NumberRoom, 22), TextAlignment.Right)).Visual);
            Add((_off = new(painter, TextStyle.Icon(13), new(End - NumberRoom, 0), new(NumberRoom, RowHeight), TextAlignment.Right)).Visual);
        }

        public string Id { get; }

        /// <returns>Когда посмотреть снова.</returns>
        public double Set(MixerItem item, double now)
        {
            _icon.Set(item.Icon, item.Id.Length == 0 ? Icons.Computer : Icons.App, item.IsMuted);
            _name.Set(Painter.Shorten(item.Name, TextStyle.Caption, NameRoom), item.IsMuted ? Glass.Quiet : Palette.Ink);
            double next = _slider.Set(item.Level, item.IsMuted, now);
            _number.Set(item.IsMuted ? "" : $"{MathF.Round(_slider.Shown * 100)}", Glass.Soft);
            _off.Set(item.IsMuted ? Icons.VolumeOff : "", Glass.Quiet);
            return next;
        }
    }

    /// <summary>Значок программы: под курсором подрастает, а когда её звук выключен, тускнеет.</summary>
    sealed class IconButton : Control
    {
        const float Grown = 1.14f;

        readonly Compositor _compositor;
        readonly ContainerVisual _container;
        readonly PictureView _picture;
        readonly Action _click;
        bool _isOff;

        public IconButton(Painter painter, Vector2 middle, float size, Action click) : base(middle - new Vector2(size / 2), new(size))
        {
            (_compositor, _click) = (painter.Compositor, click);
            _container = _compositor.CreateContainerVisual();
            (_container.Size, _container.Offset, _container.CenterPoint) = (new(size), new(painter.Align(Position), 0), new(size / 2, size / 2, 0));
            _picture = new(painter, default, size, 5) { GlyphColor = Glass.Quiet };
            _container.Children.InsertAtTop(_picture.Visual);
        }

        public override Visual Visual => _container;
        protected override Vector2 Padding => new(8);

        public void Set(Picture? picture, string glyph, bool isOff)
        {
            _picture.Set(picture, glyph);
            if (isOff == _isOff) return;
            _isOff = isOff;
            _compositor.Fade(_container, isOff ? 0.35f : 1, 130);
        }

        public override void Hover(bool isOver) => _compositor.Ease(_container, "Scale", new(isOver ? Grown : 1), 150);

        public override void Release(Vector2? point)
        {
            if (point is { } at && Contains(at)) _click();
        }
    }
}

/// <summary>Полоска у края страницы: видно, что строк в списке больше, чем поместилось.</summary>
sealed class Thumb(Painter painter)
{
    const float Gap = 6;

    public SpriteVisual Visual { get; } = painter.CreateSprite(painter.Compositor.CreateColorBrush(Glass.Still), default, default);

    /// <param name="top">Откуда список начинается; null — в нём видно всё.</param>
    /// <param name="left">Где она стоит: обычно у правого края карточки.</param>
    public void Show(float? top, float height, int first, int rows, int count, float left = QuickSheet.Width - 9)
    {
        Visual.IsVisible = top is not null;
        if (top is not { } start) return;
        float track = height - 2 * Gap;
        var size = new Vector2(ListArea.ThumbSize, track * rows / count);
        if (Visual.Size != size) (Visual.Size, Visual.Clip) = (size, painter.CreateRoundClip(size, ListArea.ThumbSize / 2));
        Visual.Offset = new(painter.Align(new(left, start + Gap + track * first / count)), 0);
    }

    bool _isHidden;

    /// <summary>Гаснет, пока не листают.</summary>
    public void Hide(bool isHidden, bool isAtOnce)
    {
        if (isHidden == _isHidden) return;
        _isHidden = isHidden;
        painter.Compositor.Fade(Visual, isHidden ? 0 : 1, isAtOnce ? 1 : isHidden ? 400 : 120);
    }
}
