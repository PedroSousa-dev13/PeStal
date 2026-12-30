namespace PeStalUI.Services;

/// <summary>A tempo from taps: the average of the last few. A pause starts a new count.</summary>
public sealed class TapTempo
{
    public const double MinBpm = 30, MaxBpm = 300;

    const double PauseSeconds = 2;
    const int Kept = 6;

    readonly List<double> taps = new();

    /// <summary>A tap at a moment in seconds. Returns the tempo so far, or null for a first tap.</summary>
    public double? Tap(double seconds)
    {
        if (taps.Count > 0 && seconds - taps[^1] > PauseSeconds) taps.Clear();
        taps.Add(seconds);
        if (taps.Count > Kept) taps.RemoveAt(0);

        double span = taps[^1] - taps[0];
        return taps.Count < 2 || span <= 0 ? null : Math.Clamp(60 * (taps.Count - 1) / span, MinBpm, MaxBpm);
    }
}
