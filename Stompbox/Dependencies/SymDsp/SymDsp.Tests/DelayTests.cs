namespace SymDsp.Tests;

/// <summary>
/// Delays checked against direct computations of what they should do, so a golden regeneration can't
/// hide an off-by-one in the ring buffer, the store order, or the clamp.
/// </summary>
public class DelayTests
{
    private const int BlockSize = 64;
    private const double Tolerance = 1e-6;

    public static IEnumerable<object[]> Backends() => DspBackend.AvailableNames();

    private static float[] Run(string backend, EffectCase effectCase, float[] input) =>
        DspBackend.Get(backend).Run(effectCase, input, BlockSize);

    private static double At(float[] x, int n) => n >= 0 ? x[n] : 0.0;

    /// <summary>A constant tap, a parameter tap, and a tap of length 0 (the current sample) of one buffer.</summary>
    [Theory]
    [MemberData(nameof(Backends))]
    public void TapsReadTheRightSamples(string backend)
    {
        var x = TestSignals.Noise.Samples;

        var expected = new float[x.Length];

        for (int n = 0; n < x.Length; n++)
            expected[n] = (float)(At(x, n - 3) + (0.5 * At(x, n - 10)) + (0.25 * x[n]));

        SignalAssert.Close(expected, Run(backend, EffectCases.Get("DelayTaps"), x), Tolerance, "DelayTaps");
    }

    /// <summary>y[n] = x[n] + 0.6 y[n - 96], and the output adds 0.5 y[n - 48] from the same buffer.</summary>
    [Theory]
    [MemberData(nameof(Backends))]
    public void EchoFeedsBackThroughTheLine(string backend)
    {
        var x = TestSignals.Noise.Samples;

        var y = new double[x.Length];
        var expected = new float[x.Length];

        for (int n = 0; n < x.Length; n++)
        {
            y[n] = x[n] + (n >= 96 ? 0.6 * y[n - 96] : 0.0);
            expected[n] = (float)(y[n] + (n >= 48 ? 0.5 * y[n - 48] : 0.0));
        }

        SignalAssert.Close(expected, Run(backend, EffectCases.Get("Echo"), x), Tolerance, "Echo");
    }

    /// <summary>A per-sample fractional length, interpolated linearly.</summary>
    [Theory]
    [MemberData(nameof(Backends))]
    public void LinearDelayInterpolates(string backend)
    {
        var x = TestSignals.Noise.Samples;

        var expected = new float[x.Length];

        for (int n = 0; n < x.Length; n++)
        {
            double length = 8.0 + (6.0 * x[n]);
            int whole = (int)Math.Floor(length);
            double fraction = length - whole;

            double earlier = At(x, n - whole);
            double later = At(x, n - whole - 1);

            expected[n] = (float)(earlier + ((later - earlier) * fraction));
        }

        SignalAssert.Close(expected, Run(backend, EffectCases.Get("ModulatedDelay"), x), Tolerance, "ModulatedDelay");
    }

    /// <summary>A length past maxSeconds (0.25 s) is clamped to exactly 12000 samples at 48 kHz, not to the
    /// buffer size (16384).</summary>
    [Theory]
    [MemberData(nameof(Backends))]
    public void LengthIsClampedToMaxSeconds(string backend)
    {
        var effectCase = EffectCase.Create<ClampedDelayEffect>("ClampedDelay", [("samples", 20000.0)]);

        var input = new float[16384];
        input[0] = 1.0f;

        var expected = new float[input.Length];
        expected[12000] = 1.0f;

        SignalAssert.Close(expected, Run(backend, effectCase, input), 0.0, "ClampedDelay");
    }

    [Fact]
    public void NonConstantLengthNeedsMaxSeconds()
    {
        var graph = new DspGraph();

        using (graph.EnterScope())
        {
            var length = graph.AddParameter("time", 10.0, 0.0, 100.0);

            Assert.Throws<ArgumentException>(() => DspGraph.Input.Delay(length));
        }
    }
}
