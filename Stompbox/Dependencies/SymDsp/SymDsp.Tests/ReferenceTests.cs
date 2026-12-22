namespace SymDsp.Tests;

/// <summary>
/// Checks that don't depend on goldens, for bugs that were fixed. Goldens can be regenerated (and the IR
/// refactor may need that), so these make sure a regeneration can't quietly bring the bugs back.
/// </summary>
public class ReferenceTests
{
    private const int BlockSize = 64;

    private static float[] RunCase(string backendName, string caseName, float[] input) =>
        DspBackend.Get(backendName).Run(EffectCases.Get(caseName), input, BlockSize);

    /// <summary>State updates happen all at once at the end of a sample (they used to run in sequence).</summary>
    [Theory]
    [MemberData(nameof(DspBackend.AvailableNames), MemberType = typeof(DspBackend))]
    public void PrevPrevDelaysByTwoSamples(string backend)
    {
        var input = TestSignals.Noise.Samples;

        var expected = new float[input.Length];
        Array.Copy(input, 0, expected, 2, input.Length - 2);

        SignalAssert.Close(expected, RunCase(backend, "PrevPrev", input), 0.0, "PrevPrev");
    }

    /// <summary>
    /// The summed bands of an LR4 crossover form an allpass, so the impulse response has unit energy.
    /// Crossover2Sum guards the Butterworth Q (it failed with Q = sqrt(2)); Crossover4Sum guards state-update
    /// ordering across chained biquads (it had energy 2.495 with sequential updates).
    /// </summary>
    [Theory]
    [MemberData(nameof(CrossoverData))]
    public void CrossoverSumIsAllpass(string backend, string caseName)
    {
        // Long enough for the lowest band (200 Hz) to decay completely.
        var input = new float[16384];
        input[0] = 1.0f;

        var output = RunCase(backend, caseName, input);
        double energy = output.Sum(s => (double)s * s);

        Assert.InRange(energy, 1.0 - 1e-4, 1.0 + 1e-4);
    }

    public static IEnumerable<object[]> CrossoverData() =>
        from backend in DspBackend.Available()
        from caseName in new[] { "Crossover2Sum", "Crossover4Sum" }
        select new object[] { backend.Name, caseName };
}
