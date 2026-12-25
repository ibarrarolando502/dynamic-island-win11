using Windows.System;

namespace Island.Shell;

/// <summary>Возвращает продолжения await и события служб в поток интерфейса.</summary>
sealed class UiThreadContext(DispatcherQueue queue) : SynchronizationContext
{
    public override void Post(SendOrPostCallback callback, object? state) => queue.TryEnqueue(() =>
    {
        try { callback(state); }
        catch (Exception e)
        {
            // Дальше ошибка уйдёт через WinRT и завершит программу, минуя AppDomain.UnhandledException.
            Program.OnCrash(e);
            throw;
        }
    });

    public override SynchronizationContext CreateCopy() => this;
}
