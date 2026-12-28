using System.Runtime.InteropServices;
using Island.Core.Dock;
using Island.Interop;
using Windows.Win32;
using Windows.Win32.System.Com;

namespace Island.Dock;

/// <summary>
/// «Не беспокоить». Готового вызова у Windows для программ нет, и остров пользуется тем же внутренним интерфейсом, что и её центр уведомлений; номера методов сверены на сборке 26300.
/// Живёт он в чужом процессе, поэтому спрашивают его в фоне.
/// </summary>
sealed unsafe class QuietService : IQuietService, IDisposable
{
    static readonly Guid Settings = new("F53321FA-34F8-4B7F-B9A3-361877CB94CF"), Face = new("6BFF4732-81EC-4FFB-AE67-B6C1BC29631F"); // QuietHoursSettings, IQuietHoursSettings
    /// <summary>Его включает и кнопка Windows: пропускаются только важные уведомления.</summary>
    const string Quiet = "Microsoft.QuietHoursProfile.PriorityOnly";
    const int GetSelected = 3, SetSelected = 4, GetOff = 9;

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    Task _background = Task.CompletedTask;
    int _asked; // сколько раз просили переключить: ответ на прежнюю просьбу или вопрос переключатель дёргать не должен
    bool _isDisposed;

    public bool? IsOn { get; private set; }
    public event Action? Changed;

    public void Load() => Run(null);

    public void Set(bool isOn)
    {
        _asked++;
        Tell(isOn); // переключатель не должен ждать ответа
        Run(isOn);
    }

    void Tell(bool? isOn)
    {
        if (_isDisposed || isOn == IsOn) return;
        IsOn = isOn;
        Changed?.Invoke();
    }

    void Run(bool? wanted)
    {
        int asked = _asked;
        _background = _background.ContinueWith(_ =>
        {
            bool? isOn = Ask(wanted);
            if (wanted is not null) Log.Write("панель", $"«Не беспокоить»: просили {wanted}, стало {isOn}");
            _ui.Post(_ => { if (asked == _asked) Tell(isOn); }, null);
        }, TaskScheduler.Default);
    }

    static bool? Ask(bool? wanted)
    {
        nint settings = 0;
        fixed (Guid* type = &Settings, face = &Face)
        {
            void* its;
            if (PInvoke.CoCreateInstance(type, null, CLSCTX.CLSCTX_LOCAL_SERVER, face, &its).Failed) return null;
            settings = (nint)its;
        }
        string? off = Read(GetOff);
        if (off is not null && wanted is { } isWanted)
            fixed (char* profile = isWanted ? Quiet : off) ((delegate* unmanaged<nint, char*, int>)RawCom.Table(settings)[SetSelected])(settings, profile);
        string? selected = Read(GetSelected);
        RawCom.Release(ref settings);
        return off is null || selected is null ? null : selected != off;

        string? Read(int method)
        {
            char* text = null;
            if (((delegate* unmanaged<nint, char**, int>)RawCom.Table(settings)[method])(settings, &text) < 0 || text is null) return null;
            string profile = new(text);
            Marshal.FreeCoTaskMem((nint)text);
            return profile;
        }
    }

    public void Dispose() => _isDisposed = true;
}
