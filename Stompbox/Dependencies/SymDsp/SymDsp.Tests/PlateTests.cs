using SymDsp.StdLib;

namespace SymDsp.Tests;

/// <summary>StdLib's Plate and ShimmerPlate: their level, decay time and stability.</summary>
public class PlateTests
{
    private const int BlockSize = 64;

    public static IEnumerable<object[]> Backends() => DspBackend.AvailableNames();

    private static float[] Run(string backend, EffectCase effectCase, float[] input) =>
        DspBackend.Get(backend).Run(effectCase, input, BlockSize);

    private static float[] Noise(double seconds, double totalSeconds)
    {
        var random = new Random(3);
        var x = new float[(int)(totalSeconds * TestSignals.SampleRate)];

        for (int i = 0; i < (int)(seconds * TestSignals.SampleRate); i++)
            x[i] = (float)(random.NextDouble() - 0.5);

        return x;
    }

    private static double Energy(float[] y, double from, double to)
    {
        double sum = 0.0;

        for (int i = (int)(from * TestSignals.SampleRate); i < (int)(to * TestSignals.SampleRate); i++)
            sum += (double)y[i] * y[i];

        return sum;
    }

    /// <summary>Fully wet, noise comes out within ±1 dB of its level at any decay and damping.</summary>
    [Theory]
    [MemberData(nameof(Backends))]
    public void PlateKeepsNoiseAtItsLevel(string backend)
    {
        // Long enough for a 10 s tail to build up to (nearly) its level.
        var x = Noise(8.0, 8.0);
        var levels = new List<string>();
        bool inRange = true;

        foreach (double decay in new[] { 0.5, 2.0, 10.0 })
        {
            foreach (double damping in new[] { 20000.0, 5000.0, 1000.0 })
            {
                var effectCase = EffectCase.Create<PlateEffect>("Plate", [("decay", decay), ("damping", damping)]);
                var y = Run(backend, effectCase, x);

                double db = 10.0 * Math.Log10(Energy(y, 6.0, 8.0) / Energy(x, 6.0, 8.0));

                levels.Add($"{decay} s {damping} Hz: {db:0.00} dB");
                inRange &= db >= -1.0 && db <= 1.0;
            }
        }

        Assert.True(inRange, string.Join("; ", levels));
    }

    /// <summary>
    /// After a burst of noise, the tail below 500 Hz (undamped) falls 60 dB in about decaySeconds: measured from
    /// the energy's slope between 0.2 and 1.2 s after the burst (T30-style), within 15%.
    /// </summary>
    [Theory]
    [MemberData(nameof(Backends))]
    public void PlateDecaysInItsTime(string backend)
    {
        var x = Noise(0.5, 4.0);
        var results = new List<string>();
        bool inRange = true;

        foreach (double decay in new[] { 1.0, 3.0 })
        {
            var effectCase = EffectCase.Create<PlateEffect>("Plate", [("decay", decay), ("damping", 20000.0)]);
            var y = Run(backend, effectCase, x);

            // Two windows 1 s apart; their energy ratio is the decay rate.
            double early = Energy(y, 0.7, 0.9), late = Energy(y, 1.7, 1.9);
            double dbPerSecond = 10.0 * Math.Log10(early / late);
            double rt60 = 60.0 / dbPerSecond;

            results.Add($"{decay} s: RT60 {rt60:0.00} s");
            inRange &= Math.Abs(rt60 - decay) <= 0.15 * decay;
        }

        Assert.True(inRange, string.Join("; ", results));
    }

    /// <summary>
    /// The shimmer path can't make the tank swell or run away, whatever the shift: at 10 s, a held tone's tail
    /// keeps falling with 0, 1, 5 and 12 semitones, at shimmer 1 and at 0.7, where the unshifted and shifted
    /// paths add up most (0 semitones in phase: the case that ran away with the shifter outside a reverb).
    /// </summary>
    [Theory]
    [MemberData(nameof(Backends))]
    public void ShimmerPlateTailAlwaysFalls(string backend)
    {
        var x = new float[(int)(12.0 * TestSignals.SampleRate)];

        for (int i = 0; i < (int)(2.0 * TestSignals.SampleRate); i++)
            x[i] = (float)(0.5 * Math.Sin(2.0 * Math.PI * 1000.0 * i / TestSignals.SampleRate));

        var results = new List<string>();
        bool falls = true;

        foreach (double shimmer in new[] { 1.0, 0.7 })
        {
            foreach (double semitones in new[] { 0.0, 1.0, 5.0, 12.0 })
            {
                var effectCase = EffectCase.Create<ShimmerPlateEffect>("ShimmerPlate",
                    [("shimmer", shimmer), ("semitones", semitones)]);

                var y = Run(backend, effectCase, x);

                double input = Energy(x, 0.0, 2.0) / 2.0;
                double[] windows = [Energy(y, 2.0, 4.0) / 2.0, Energy(y, 6.0, 8.0) / 2.0, Energy(y, 10.0, 12.0) / 2.0];

                results.Add($"{shimmer} {semitones} st: " +
                    string.Join(", ", windows.Select(w => $"{10.0 * Math.Log10(w / input):0.0}")));

                falls &= windows[1] < windows[0] && windows[2] < windows[1] && y.All(float.IsFinite);
            }
        }

        Assert.True(falls, string.Join("; ", results));
    }
}
