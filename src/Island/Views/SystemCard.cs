using Island.Core;
using Island.Rendering;

namespace Island.Views;

/// <summary>Показатели компьютера одной строкой: четыре числа и что они значат.</summary>
sealed class SystemCard : Card
{
    const float Side = 27, Column = (Width - 2 * Side) / 4;
    static readonly TextStyle s_number = TextStyle.Counter(20, unit: 13);

    readonly ISystemMonitor _monitor;
    readonly TextLabel[] _numbers = new TextLabel[4], _names = new TextLabel[4];
    double _nextRead;
    SystemSample _sample;

    public SystemCard(Painter painter, ISystemMonitor monitor) : base(painter, 98)
    {
        _monitor = monitor;
        for (int i = 0; i < _numbers.Length; i++)
        {
            _numbers[i] = Label(s_number, Side + i * Column, 26, Column - 6, 26);
            _names[i] = Label(TextStyle.Caption, Side + i * Column, 53, Column - 6, 20);
        }
    }

    public override void Open(double now)
    {
        _monitor.Start();
        (_sample, _nextRead) = (_monitor.Read(), now + 0.4); // загрузка считается между двумя чтениями
    }

    public override void Close() => _monitor.Stop();

    public override double Update(double now)
    {
        if (now >= _nextRead) (_sample, _nextRead) = (_monitor.Read(), now + 1);
        Set(0, $"{Math.Round(_sample.Cpu * 100)} %", "Процессор");
        Set(1, UnitText.Gigabytes(_sample.UsedMemory), "Память");
        Set(2, _sample.GpuTemperature is { } degrees ? $"{Math.Round(degrees)} °C" : _sample.Gpu is { } load ? $"{Math.Round(load * 100)} %" : "—", "Видеокарта");
        Set(3, UnitText.Speed(_sample.Download), "Из сети");
        return _nextRead;

        void Set(int place, string number, string name)
        {
            _numbers[place].Set(number, Palette.Ink);
            _names[place].Set(name, Palette.Quiet);
        }
    }
}
