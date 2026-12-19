namespace Glacier.Desktop.Windowing.Input;

using System;
using System.Diagnostics;
using System.Threading;

/// <summary>
/// Ultra-high-frequency (1000Hz+) input poller for sub-millisecond latency polling loops.
/// </summary>
public sealed class InputPoller : IDisposable
{
    private readonly IWindow _window;
    private readonly object _lifecycleLock = new();
    private Thread? _pollingThread;
    private CancellationTokenSource? _cts;
    private readonly double _targetFrequencyHz;
    private readonly long _targetIntervalTicks;
    private volatile bool _isRunning;
    private bool _disposed;
    private long _totalPollCount;

    public long TotalPollCount => Interlocked.Read(ref _totalPollCount);
    public double TargetFrequencyHz => _targetFrequencyHz;

    public InputPoller(IWindow window, double targetFrequencyHz = 1000.0)
    {
        ArgumentNullException.ThrowIfNull(window);

        _window = window;
        _targetFrequencyHz = Math.Max(1.0, targetFrequencyHz);
        _targetIntervalTicks = (long)(Stopwatch.Frequency / _targetFrequencyHz);
    }

    /// <summary>
    /// Starts the asynchronous high-frequency polling loop (safe to restart after <see cref="Stop"/>).
    /// </summary>
    public void Start()
    {
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_isRunning) return;

            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _isRunning = true;
            _pollingThread = new Thread(() => PollLoop(token))
            {
                Name = "Glacier.InputPoller",
                IsBackground = true,
                Priority = ThreadPriority.AboveNormal
            };
            _pollingThread.Start();
        }
    }

    /// <summary>
    /// Stops the high-frequency polling loop and joins the worker thread when called from outside it.
    /// </summary>
    public void Stop()
    {
        Thread? thread;
        CancellationTokenSource? cts;
        lock (_lifecycleLock)
        {
            _isRunning = false;
            thread = _pollingThread;
            cts = _cts;
            _pollingThread = null;
            _cts = null;
        }

        cts?.Cancel();
        if (thread != null && thread.IsAlive && thread != Thread.CurrentThread)
        {
            thread.Join(TimeSpan.FromSeconds(2));
        }
        cts?.Dispose();
    }

    /// <summary>
    /// Executes a single synchronous poll tick.
    /// </summary>
    public void PollTick()
    {
        _window.PollEvents();
        Interlocked.Increment(ref _totalPollCount);
    }

    private void PollLoop(CancellationToken token)
    {
        long nextTick = Stopwatch.GetTimestamp();

        while (_isRunning && !token.IsCancellationRequested)
        {
            PollTick();

            nextTick += _targetIntervalTicks;
            long current = Stopwatch.GetTimestamp();
            long waitTicks = nextTick - current;

            if (waitTicks > 0)
            {
                // Spin/Sleep for precise sub-millisecond scheduling
                long waitMs = (waitTicks * 1000) / Stopwatch.Frequency;
                if (waitMs > 1)
                {
                    token.WaitHandle.WaitOne(1);
                }
                else
                {
                    Thread.SpinWait(50);
                }
            }
            else
            {
                // Behind schedule, catch up immediately
                nextTick = current;
            }
        }
    }

    public void Dispose()
    {
        lock (_lifecycleLock)
        {
            if (_disposed) return;
            _disposed = true;
        }

        Stop();
        GC.SuppressFinalize(this);
    }
}
