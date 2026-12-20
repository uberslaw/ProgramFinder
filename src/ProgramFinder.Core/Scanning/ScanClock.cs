namespace ProgramFinder.Core;

/// <summary>
/// Time a scan has spent working, with paused time left out. Time from an earlier session of the same
/// scan is carried in, so a resumed scan keeps counting from where it stopped. The caller supplies
/// the current time on every call.
/// </summary>
public sealed class ScanClock
{
    private DateTimeOffset? _startedAt;
    private DateTimeOffset? _pauseBegan;
    private TimeSpan _pausedFor;
    private TimeSpan _carried;

    public bool IsRunning { get; private set; }
    public bool IsPaused => IsRunning && _pauseBegan != null;

    /// <summary>Starts counting. <paramref name="carried"/> is working time from earlier sessions.</summary>
    public void Start(DateTimeOffset now, TimeSpan carried = default)
    {
        _startedAt = now;
        _pauseBegan = null;
        _pausedFor = TimeSpan.Zero;
        _carried = Positive(carried);
        IsRunning = true;
    }

    /// <summary>Shows a saved scan's working time without counting.</summary>
    public void Load(TimeSpan carried)
    {
        _startedAt = null;
        _pauseBegan = null;
        _pausedFor = TimeSpan.Zero;
        _carried = Positive(carried);
        IsRunning = false;
    }

    public void Pause(DateTimeOffset now)
    {
        if (IsRunning)
            _pauseBegan ??= now;
    }

    public void Resume(DateTimeOffset now)
    {
        if (_pauseBegan == null)
            return;
        _pausedFor += Positive(now - _pauseBegan.Value);
        _pauseBegan = null;
    }

    public void Stop(DateTimeOffset now)
    {
        if (!IsRunning)
            return;
        _carried = Active(now);
        if (_pauseBegan != null)
            _pausedFor += Positive(now - _pauseBegan.Value);
        _startedAt = null;
        _pauseBegan = null;
        IsRunning = false;
    }

    /// <summary>Working time so far. It does not advance while paused or after <see cref="Stop"/>.</summary>
    public TimeSpan Active(DateTimeOffset now)
    {
        if (!IsRunning || _startedAt == null)
            return _carried;
        var end = _pauseBegan ?? now;
        return _carried + Positive(end - _startedAt.Value - _pausedFor);
    }

    /// <summary>Time spent paused in this session.</summary>
    public TimeSpan Paused(DateTimeOffset now)
    {
        var paused = _pausedFor;
        if (_pauseBegan != null)
            paused += now - _pauseBegan.Value;
        return Positive(paused);
    }

    private static TimeSpan Positive(TimeSpan value) => value < TimeSpan.Zero ? TimeSpan.Zero : value;
}
