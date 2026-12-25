using System.Runtime.InteropServices.ComTypes;
using Island.Core;
using Windows.Wdk.Graphics.Direct3D;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.NetworkManagement.IpHelper;
using Windows.Win32.System.SystemInformation;
using Wdk = Windows.Wdk.PInvoke;

namespace Island.Services;

/// <summary>
/// Сразу Windows отвечает только о памяти. Остального изредка ждут и по 50 мс, поэтому оно измеряется в фоне,
/// а <see cref="Read"/> отдаёт последнее готовое.
/// </summary>
internal sealed class SystemMonitor : ISystemMonitor, IDisposable
{
    // Счётчики процессора идут шагами по 15,6 мс: за меньшее время вышло бы случайное число.
    static readonly TimeSpan FirstPause = TimeSpan.FromSeconds(0.15);
    // Read вызывают раз в секунду. Снимок делается не сразу после него, а незадолго до следующего: так показатели свежее.
    static readonly TimeSpan Pause = TimeSpan.FromSeconds(0.8);

    /// <summary>От Start до Stop. После быстрого повторного Start прежние измерения не смешиваются с новыми.</summary>
    sealed class Session
    {
        public Snapshot? Latest;
        public bool IsMeasuring;
    }

    Session? _session;

    public void Start()
    {
        _session = new();
        Measure(_session);
    }

    public void Stop() => _session = null;

    public void Dispose() => Stop();

    public unsafe SystemSample Read()
    {
        if (_session is { IsMeasuring: false } session) Measure(session);
        var memory = new MEMORYSTATUSEX { dwLength = (uint)sizeof(MEMORYSTATUSEX) };
        PInvoke.GlobalMemoryStatusEx(&memory);
        ulong total = memory.ullTotalPhys, used = total - memory.ullAvailPhys;
        return (_session?.Latest?.Sample ?? default) with { Memory = (float)used / total, UsedMemory = used, TotalMemory = total };
    }

    async void Measure(Session session)
    {
        session.IsMeasuring = true;
        var previous = session.Latest;
        if (previous is not null) await Task.Delay(Pause);
        if (session == _session) session.Latest = await Task.Run(() =>
        {
            if (previous is null)
            {
                // Показатели — это разница двух снимков, поэтому в начале нужны сразу два.
                previous = new Snapshot(null);
                Thread.Sleep(FirstPause);
            }
            return new Snapshot(previous);
        });
        session.IsMeasuring = false;
    }

    enum CounterKind { Received, Sent, Engine }

    /// <summary>Счётчик, который только растёт: байты сетевого адаптера или время работы узла видеокарты.</summary>
    /// <param name="Owner">LUID адаптера или видеокарты.</param>
    readonly record struct Counter(ulong Owner, CounterKind Kind, uint Node, long Value);

    /// <summary>Счётчики на один момент и показатели за время с прошлого снимка.</summary>
    sealed unsafe class Snapshot
    {
        readonly long _idle, _busy;
        readonly List<Counter> _counters = [];
        float? _temperature;

        public double Time { get; } = Clock.Now;

        /// <summary>Всё, кроме памяти.</summary>
        public SystemSample Sample { get; }

        public Snapshot(Snapshot? previous)
        {
            // Сеть отвечает со многими ожиданиями. При занятом процессоре каждое стоит места в очереди, и показатели опоздали бы на секунды
            // как раз тогда, когда они нужнее всего. Обычный приоритет пул потом вернёт сам.
            Thread.CurrentThread.Priority = ThreadPriority.AboveNormal;
            long idle, kernel, user;
            PInvoke.GetSystemTimes((FILETIME*)&idle, (FILETIME*)&kernel, (FILETIME*)&user);
            (_idle, _busy) = (idle, kernel + user - idle); // простой входит в kernel
            ReadNetwork();
            ReadGraphics();
            if (previous is null) return;

            float? gpu = null;
            double download = 0, upload = 0;
            foreach (var counter in _counters)
            {
                double speed = previous.Growth(counter) / (Time - previous.Time);
                if (counter.Kind == CounterKind.Received) download += speed;
                else if (counter.Kind == CounterKind.Sent) upload += speed;
                // Как в диспетчере задач: карта занята настолько, насколько занят самый загруженный её узел. Время узлов — в сотнях наносекунд.
                else gpu = Math.Max(gpu ?? 0, (float)Math.Min(1, speed / 1e7));
            }
            long busy = _busy - previous._busy, all = busy + _idle - previous._idle;
            Sample = new() { Cpu = Math.Clamp((float)busy / all, 0, 1), Gpu = gpu, GpuTemperature = _temperature, Download = download, Upload = upload };
        }

        /// <summary>Новый счётчик и начавший заново (адаптер переподключили) пока ничего не говорят.</summary>
        long Growth(Counter now)
        {
            foreach (var counter in _counters)
                if (counter.Owner == now.Owner && counter.Kind == now.Kind && counter.Node == now.Node) return Math.Max(0, now.Value - counter.Value);
            return 0;
        }

        void ReadNetwork()
        {
            MIB_IF_TABLE2* table;
            if (PInvoke.GetIfTable2(&table) != WIN32_ERROR.ERROR_SUCCESS) return;
            foreach (ref readonly var adapter in table->Table.AsSpan((int)table->NumEntries))
            {
                // Виртуальные адаптеры, VPN и фильтры пропускают через себя те же байты ещё раз, а петля и вовсе не выходит из компьютера.
                if (!adapter.InterfaceAndOperStatusFlags.HardwareInterface) continue;
                _counters.Add(new(adapter.InterfaceLuid.Value, CounterKind.Received, 0, (long)adapter.InOctets));
                _counters.Add(new(adapter.InterfaceLuid.Value, CounterKind.Sent, 0, (long)adapter.OutOctets));
            }
            PInvoke.FreeMibTable(table);
        }

        /// <summary>Карт бывает две, встроенная и игровая: показывается загрузка самой занятой и температура самой горячей.</summary>
        void ReadGraphics()
        {
            const int limit = 64; // с запасом: Windows поддерживает 34, а слишком короткий список не заполняет вовсе
            var adapters = stackalloc D3DKMT_ADAPTERINFO[limit];
            var list = new D3DKMT_ENUMADAPTERS2 { NumAdapters = limit, pAdapters = adapters };
            if (Wdk.D3DKMTEnumAdapters2(&list) < 0) return;
            for (int i = 0; i < list.NumAdapters; i++)
            {
                ReadGraphicsCard(adapters[i].hAdapter, adapters[i].AdapterLuid);
                var close = new D3DKMT_CLOSEADAPTER { hAdapter = adapters[i].hAdapter };
                Wdk.D3DKMTCloseAdapter(&close);
            }
        }

        void ReadGraphicsCard(uint handle, LUID id)
        {
            // Кроме карт в списке есть программный рисовальщик Windows и виртуальные экраны, повторяющие показатели настоящей карты.
            if (!Query(handle, KMTQUERYADAPTERINFOTYPE.KMTQAITYPE_ADAPTERTYPE, out D3DKMT_ADAPTERTYPE type) || !type.RenderSupported || type.SoftwareDevice) return;

            // Ноль означает, что датчика нет или драйвер о нём молчит.
            if (Query(handle, KMTQUERYADAPTERINFOTYPE.KMTQAITYPE_ADAPTERPERFDATA, out D3DKMT_ADAPTER_PERFDATA sensors) && sensors.Temperature > 0)
                _temperature = Math.Max(_temperature ?? 0, sensors.Temperature / 10f);

            var statistics = new D3DKMT_QUERYSTATISTICS { Type = D3DKMT_QUERYSTATISTICS_TYPE.D3DKMT_QUERYSTATISTICS_ADAPTER, AdapterLuid = id };
            if (Wdk.D3DKMTQueryStatistics(&statistics) < 0) return;
            uint nodes = statistics.QueryResult.AdapterInformation.NodeCount;
            for (uint node = 0; node < nodes; node++)
            {
                statistics = new() { Type = D3DKMT_QUERYSTATISTICS_TYPE.D3DKMT_QUERYSTATISTICS_NODE, AdapterLuid = id };
                statistics.QueryNode.NodeId = node;
                if (Wdk.D3DKMTQueryStatistics(&statistics) >= 0)
                    _counters.Add(new(*(ulong*)&id, CounterKind.Engine, node, statistics.QueryResult.NodeInformation.GlobalInformation.RunningTime));
            }
        }

        static bool Query<T>(uint handle, KMTQUERYADAPTERINFOTYPE type, out T result) where T : unmanaged
        {
            fixed (T* data = &result)
            {
                *data = default;
                var query = new D3DKMT_QUERYADAPTERINFO { hAdapter = handle, Type = type, pPrivateDriverData = data, PrivateDriverDataSize = (uint)sizeof(T) };
                return Wdk.D3DKMTQueryAdapterInfo(&query) >= 0;
            }
        }
    }
}
