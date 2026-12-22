namespace SymDsp.StdLib;

public static class Oscillators
{
    /// <summary>
    /// A phase that rises from 0 to 1 at the given frequency, then wraps. Wrapping keeps it small, so sin of
    /// it doesn't lose precision over time the way an ever-growing phase does.
    /// </summary>
    public static Signal Phasor(this Signal frequencyHz) =>
        frequencyHz.Feedback((hz, previous) => (previous + (hz / DspGraph.SampleRate)).Fract());
}
