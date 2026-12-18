using System.Diagnostics;

namespace PhoneBox.Agent;

/// <summary>What builtin:screens needs from the computer.</summary>
internal interface IScreenNative
{
    /// <summary>VCP 0xD6 on each physical monitor and its screen; Ddc is false where refused.</summary>
    IReadOnlyList<(string Monitor, string Screen, bool Ddc)> Power(bool on);
    void Cover(IReadOnlyList<string> devices);
    void Uncover();
    void DisplayOff();
    void DisplayOn();
}

/// <summary>builtin:screens: monitors off, back on by the key or the computer's input.</summary>
public sealed class ScreenPower
{
    // input this soon after the key is not the user coming back
    private const double Slack = 1.0;

    private readonly IScreenNative? _native;
    private readonly Func<double> _idleSeconds;
    private readonly TimeSpan _poll;
    private readonly Lock _gate = new();
    private CancellationTokenSource? _watch;
    private volatile bool _off;
    private bool _dpms, _covered;
    private (string Monitor, string Screen)[] _switched = [];

    internal ScreenPower(IScreenNative? native, Func<double>? idleSeconds = null, TimeSpan? poll = null)
    {
        _native = native;
        _idleSeconds = idleSeconds ?? Idle.Seconds;
        _poll = poll ?? TimeSpan.FromMilliseconds(250);
    }

    public static ScreenPower Create() =>
#if WINDOWS
        new(new WindowsScreenNative());
#else
        new(null);
#endif

    public bool Supported => _native is not null;

    public bool Off => _off;

    public void Toggle()
    {
        if (_native is null) throw new InvalidOperationException("builtin:screens works on Windows; use builtin:monitor-off here");
        lock (_gate)
        {
            if (!_off) TurnOff(_native);
            else if (TurnOn(_native, tapped: true) is { } dark)
                throw new InvalidOperationException($"{string.Join(", ", dark.Select(m => m.Screen).Distinct())} did not turn back on; tap again");
        }
    }

    private void TurnOff(IScreenNative native)
    {
        // the grace period counts from the tap, not from when the slow DDC/CI writes are done
        var since = Stopwatch.GetTimestamp();
        var monitors = native.Power(false);
        // per physical monitor: on a mirrored screen one can take DDC/CI and the other not
        _switched = monitors.Where(m => m.Ddc).Select(m => (m.Monitor, m.Screen)).ToArray();
        var refused = monitors.Where(m => !m.Ddc).Select(m => m.Screen).Distinct().ToArray();
        // Windows' display off can unplug a DisplayPort monitor for good: last resort
        if (_switched.Length == 0) { native.DisplayOff(); _dpms = true; }
        else if (refused.Length > 0) { native.Cover(refused); _covered = true; }
        _off = true;
        Watch(native, since, Slack);
    }

    /// <summary>Null when all are back on, else the monitors still off.</summary>
    private (string Monitor, string Screen)[]? TurnOn(IScreenNative native, bool tapped)
    {
        _watch?.Cancel();
        _watch = null;
        // input during the slow writes of a failed try counts for the next one
        var attempt = Stopwatch.GetTimestamp();
        var results = native.Power(true);
        var woke = results.Where(m => m.Ddc).Select(m => m.Monitor).ToHashSet();
        var screens = results.Select(m => m.Screen).ToHashSet();
        // on only when the monitor says so: a failed lookup reports it under another name; a screen that is gone is dropped
        var dark = _switched.Where(m => !woke.Contains(m.Monitor) && screens.Contains(m.Screen)).ToArray();
        if (_covered) native.Uncover();
        // input already woke what Windows turned off
        if (_dpms && tapped) native.DisplayOn();
        _covered = _dpms = false;
        _switched = dark;
        if (dark.Length == 0) { _off = false; return null; }
        Watch(native, attempt, 0);
        return dark;
    }

    private void Watch(IScreenNative native, long since, double slack)
    {
        var watch = _watch = new CancellationTokenSource();
        _ = Task.Run(() => WatchInput(native, watch, since, slack));
    }

    private async Task WatchInput(IScreenNative native, CancellationTokenSource watch, long since, double slack)
    {
        try
        {
            while (true)
            {
                await Task.Delay(_poll, watch.Token);
                if (_idleSeconds() + slack >= Stopwatch.GetElapsedTime(since).TotalSeconds) continue;
                lock (_gate)
                    if (ReferenceEquals(_watch, watch)) TurnOn(native, tapped: false);
                return;
            }
        }
        catch (OperationCanceledException) { }
        finally { watch.Dispose(); }
    }
}
