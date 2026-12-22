using System.Globalization;

namespace MHCommander;

/// <summary>
/// Guesses how long a copy still has to go. From the speed of the last seconds, not the
/// average since the start: the first gigabyte often only lands in the cache, and large
/// files go at another pace than small ones. Looked at once a second, so the number can
/// be read. UI thread only.
/// </summary>
internal sealed class TimeLeft
{
    private const double Window = 20;   // seconds of copying the speed is taken from
    private const double Warmup = 3;    // less than this says nothing yet

    private readonly Queue<(double At, long Left)> _samples = new();
    private double _last = double.MinValue;

    /// <summary>Seconds to go; null while there is nothing to go by.</summary>
    public double? Seconds { get; private set; }

    /// <param name="at">Seconds the job has been running, pauses not counted.</param>
    /// <param name="left">Bytes still to be copied.</param>
    public void Sample(double at, long left)
    {
        if (at - _last < 1) return;
        _last = at;
        _samples.Enqueue((at, left));
        while (_samples.Count > 2 && at - _samples.Peek().At > Window) _samples.Dequeue();

        var first = _samples.Peek();
        var span = at - first.At;
        var gone = first.Left - left;
        Seconds = span >= Warmup && gone > 0 && left > 0 ? left * span / gone : null;
    }

    /// <summary>The connection dropped - the speed from before and the standstill say nothing.</summary>
    public void Reset()
    {
        _samples.Clear();
        _last = double.MinValue;
        Seconds = null;
    }

    /// <summary>"5 min 12 s", with hours in front when there are any; null for no guess.</summary>
    public string? Text
    {
        get
        {
            if (Seconds is not { } s || s > 99 * 3600) return null;   // days are not a guess, the copy is stuck
            var all = Math.Max(1, (long)Math.Ceiling(s));
            var culture = CultureInfo.CurrentCulture;
            if (all < 60) return string.Format(culture, "{0} s", all);
            if (all < 3600) return string.Format(culture, "{0} min {1:00} s", all / 60, all % 60);
            return string.Format(culture, "{0} h {1:00} min {2:00} s", all / 3600, all / 60 % 60, all % 60);
        }
    }
}
