using System.Diagnostics;

namespace Krackend.Sagas.Orchestrations.Runtime.Engine.Timeouts;

/// <summary>
/// Tracks latency-sensitive ingress work so bulk timeout recovery can yield without
/// limiting the parallelism of unrelated, realtime orchestration instances.
/// </summary>
internal sealed class RuntimeForegroundActivity
{
    private int _active;
    private long _lastActivityTimestamp;
    private readonly AsyncLocal<int> _recoveryBypassDepth = new();
    private readonly object _interruptGate = new();
    private CancellationTokenSource _foregroundInterrupt = new();

    public ActivityLease Enter()
    {
        Interlocked.Exchange(ref _lastActivityTimestamp, Stopwatch.GetTimestamp());
        if (Interlocked.Increment(ref _active) == 1)
        {
            CancellationTokenSource interrupt;
            lock (_interruptGate)
                interrupt = _foregroundInterrupt;

            // SQL command cancellation may execute provider callbacks synchronously.
            // Schedule it away from intake so yielding diagnostics never add latency
            // to the foreground operation they are protecting.
            ThreadPool.UnsafeQueueUserWorkItem(static state =>
            {
                try { state.Cancel(); }
                catch (ObjectDisposedException) { }
                finally { state.Dispose(); }
            }, interrupt, preferLocal: false);
        }
        return new ActivityLease(this);
    }

    public CancellationTokenSource CreateForegroundInterruptSource(CancellationToken cancellationToken)
    {
        lock (_interruptGate)
            return CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _foregroundInterrupt.Token);
    }

    public bool ShouldYieldRecovery(TimeSpan quietPeriod)
    {
        if (_recoveryBypassDepth.Value > 0)
            return false;

        if (Volatile.Read(ref _active) > 0)
            return true;

        var lastActivity = Interlocked.Read(ref _lastActivityTimestamp);
        return lastActivity != 0 && Stopwatch.GetElapsedTime(lastActivity) < quietPeriod;
    }

    /// <summary>
    /// Allows one bounded maintenance pass after recovery has yielded for too long.
    /// The scope flows only with that recovery operation and never changes foreground
    /// concurrency.
    /// </summary>
    public IDisposable EnterRecoveryBypass()
    {
        _recoveryBypassDepth.Value++;
        return new Scope(() => _recoveryBypassDepth.Value--);
    }

    private void Exit()
    {
        Interlocked.Exchange(ref _lastActivityTimestamp, Stopwatch.GetTimestamp());
        if (Interlocked.Decrement(ref _active) != 0)
            return;

        lock (_interruptGate)
        {
            _foregroundInterrupt = new CancellationTokenSource();
        }
    }

    internal readonly struct ActivityLease(RuntimeForegroundActivity owner) : IDisposable
    {
        public void Dispose() => owner.Exit();
    }

    private sealed class Scope(Action release) : IDisposable
    {
        private Action _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }
}
