using System.Threading;

namespace Namaz.App.Infrastructure;

/// <summary>Ensures one running instance. A second launch asks the first to show its window,
/// then exits, so duplicate reminder timers can never exist.</summary>
public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\Namaz.PrayerTracker.Instance";
    private const string SignalName = @"Local\Namaz.PrayerTracker.Activate";

    private Mutex? _mutex;
    private EventWaitHandle? _signal;
    private RegisteredWaitHandle? _registration;

    public event EventHandler? ActivationRequested;

    public bool TryAcquire()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            _mutex.Dispose();
            _mutex = null;
            return false;
        }

        _signal = new EventWaitHandle(false, EventResetMode.AutoReset, SignalName);
        _registration = ThreadPool.RegisterWaitForSingleObject(
            _signal,
            (_, _) => ActivationRequested?.Invoke(this, EventArgs.Empty),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);
        return true;
    }

    public static void SignalExistingInstance()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(SignalName, out var handle))
            {
                using (handle)
                {
                    handle.Set();
                }
            }
        }
        catch
        {
            // If the first instance is shutting down, just exit quietly.
        }
    }

    public void Dispose()
    {
        // Safe to call more than once: a watchdog launch that has nothing to do disposes early
        // and the application shutdown path disposes again.
        var registration = _registration;
        var signal = _signal;
        var mutex = _mutex;
        _registration = null;
        _signal = null;
        _mutex = null;

        registration?.Unregister(null);
        signal?.Dispose();
        if (mutex is not null)
        {
            try
            {
                mutex.ReleaseMutex();
            }
            catch (Exception ex) when (ex is ApplicationException or ObjectDisposedException)
            {
            }

            mutex.Dispose();
        }
    }
}
