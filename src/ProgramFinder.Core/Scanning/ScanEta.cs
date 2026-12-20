namespace ProgramFinder.Core;

/// <summary>
/// Estimates the time left in one step of a scan from how fast that step has gone so far.
/// It gives no estimate until the step has run long enough and done enough work, and it smooths the
/// figure so it does not swing between updates. The caller supplies working time, so paused time
/// never counts.
/// </summary>
public sealed class ScanEta
{
    /// <summary>A step must have run this long before an estimate is given.</summary>
    public static readonly TimeSpan MinimumTime = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan RecentWindow = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan RecentMinimum = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan SampleGap = TimeSpan.FromSeconds(1);
    private const double Smoothing = 0.3;

    private readonly Queue<(TimeSpan At, long Done)> _samples = new();
    private string? _step;
    private TimeSpan _stepBegan;
    private long _doneAtStart;
    private long _lastDone;
    private TimeSpan _lastEstimateAt;
    private TimeSpan _lastSampleAt;
    private double? _smoothedSeconds;

    /// <summary>Time left in the current step, or null when there is nothing sound to base it on.</summary>
    public TimeSpan? Remaining { get; private set; }

    public void Reset()
    {
        _samples.Clear();
        _step = null;
        _smoothedSeconds = null;
        Remaining = null;
    }

    /// <param name="step">The step being measured. A new name starts a new estimate.</param>
    /// <param name="active">Working time of the scan, with paused time left out.</param>
    /// <param name="done">Units finished, including any finished before this session.</param>
    /// <param name="total">Units in the step.</param>
    /// <param name="minimumUnits">Units that must finish in this session before an estimate is given.</param>
    public TimeSpan? Observe(string step, TimeSpan active, long done, long total, int minimumUnits)
    {
        if (_step != step || done < _lastDone || active < _stepBegan)
        {
            _samples.Clear();
            _step = step;
            _stepBegan = active;
            _doneAtStart = done;
            _smoothedSeconds = null;
            _lastEstimateAt = active;
            Remaining = null;
        }

        _lastDone = done;
        if (_samples.Count == 0 || active - _lastSampleAt >= SampleGap)
        {
            _samples.Enqueue((active, done));
            _lastSampleAt = active;
        }
        while (_samples.Count > 1 && active - _samples.Peek().At > RecentWindow)
            _samples.Dequeue();

        if (total <= 0)
            return Remaining = null;
        if (done >= total)
        {
            _smoothedSeconds = 0;
            return Remaining = TimeSpan.Zero;
        }

        var sessionDone = done - _doneAtStart;
        var sessionTime = active - _stepBegan;
        if (sessionDone < Math.Max(1, minimumUnits) || sessionTime < MinimumTime)
            return Remaining = null;

        // Called many times a second. One fresh figure a second is enough, and steadier.
        if (_smoothedSeconds != null && active - _lastEstimateAt < SampleGap)
            return Remaining;

        var rate = sessionDone / sessionTime.TotalSeconds;
        var (oldestAt, oldestDone) = _samples.Peek();
        if (active - oldestAt >= RecentMinimum)
        {
            // Half the whole step, half the last minute or so: steady, but it follows a real change of pace.
            var recent = (done - oldestDone) / (active - oldestAt).TotalSeconds;
            rate = (rate + recent) / 2;
        }

        if (rate <= 0 || double.IsNaN(rate) || double.IsInfinity(rate))
            return Remaining = null;

        var raw = (total - done) / rate;
        if (_smoothedSeconds is double previous)
        {
            var carried = Math.Max(0, previous - (active - _lastEstimateAt).TotalSeconds);
            raw = carried + Smoothing * (raw - carried);
        }

        _smoothedSeconds = raw;
        _lastEstimateAt = active;
        return Remaining = TimeSpan.FromSeconds(Math.Min(raw, TimeSpan.FromDays(30).TotalSeconds));
    }

    /// <summary>
    /// The estimate in words, rounded coarsely so the text changes rarely. Null when there is no estimate.
    /// </summary>
    public static string? Describe(TimeSpan? remaining)
    {
        if (remaining is not TimeSpan left || left < TimeSpan.Zero)
            return null;
        if (left < TimeSpan.FromSeconds(45))
            return "less than a minute";
        if (left >= TimeSpan.FromHours(24))
            return "more than a day";

        var minutes = left.TotalMinutes;
        var step = minutes < 10 ? 1 : minutes < 60 ? 5 : 10;
        var rounded = Math.Max(1, (int)(Math.Round(minutes / step, MidpointRounding.AwayFromZero) * step));
        if (rounded < 60)
            return rounded == 1 ? "about 1 minute" : $"about {rounded} minutes";

        var hours = rounded / 60;
        var rest = rounded % 60;
        var hourText = hours == 1 ? "1 hour" : $"{hours} hours";
        return rest == 0 ? $"about {hourText}" : $"about {hourText} {rest} minutes";
    }
}
