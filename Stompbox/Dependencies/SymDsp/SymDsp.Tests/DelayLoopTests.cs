namespace SymDsp.Tests;

/// <summary>DelayLoop: feedback through a delay line whose taps the loop picks, checked against direct computation.</summary>
public class DelayLoopTests
{
    private const int BlockSize = 64;
    private const double Tolerance = 1e-5;

    public static IEnumerable<object[]> Backends() => DspBackend.AvailableNames();

    private static float[] Run(string backend, EffectCase effectCase, float[] input) =>
        DspBackend.Get(backend).Run(effectCase, input, BlockSize);

    private static double At(double[] y, int n) => n >= 0 ? y[n] : 0.0;

    [Theory]
    [MemberData(nameof(Backends))]
    public void ModulatedTapsInterpolateInsideTheLoop(string backend)
    {
        var x = TestSignals.Noise.Samples;
        double sampleRate = TestSignals.SampleRate;

        var y = new double[x.Length];
        var expected = new float[x.Length];
        double phase = 0.0;

        for (int n = 0; n < x.Length; n++)
        {
            double next = phase + (3.0 / sampleRate);
            phase = next - Math.Floor(next);

            double length = 20.0 + (12.0 * Math.Sin(phase * (2.0 * Math.PI)));
            int whole = (int)Math.Floor(length);
            double fraction = length - whole;

            double earlier = At(y, n - whole);
            double later = At(y, n - whole - 1);

            y[n] = x[n] + (0.7 * (earlier + ((later - earlier) * fraction)));
            expected[n] = (float)(y[n] + (0.5 * At(y, n - 30)));
        }

        var effectCase = EffectCase.Create<ModulatedLoopEffect>("ModulatedLoop");

        SignalAssert.Close(expected, Run(backend, effectCase, x), Tolerance, "ModulatedLoop");
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void IntegerTapsMatchDelayFeedback(string backend)
    {
        var x = TestSignals.Noise.Samples;

        var loop = Run(backend, EffectCase.Create<EchoLoopEffect>("EchoLoop", [("time", 0.002), ("feedback", 0.6)]), x);
        var feedback = Run(backend, EffectCases.Get("Echo"), x);

        Assert.Equal(feedback, loop);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void TapsAreAtLeastOneSample(string backend)
    {
        var x = TestSignals.Noise.Samples;

        var y = new double[x.Length];
        var expected = new float[x.Length];

        for (int n = 0; n < x.Length; n++)
        {
            y[n] = x[n] + (0.5 * At(y, n - 1));
            expected[n] = (float)y[n];
        }

        var effectCase = EffectCase.Create<ZeroTapLoopEffect>("ZeroTapLoop");

        SignalAssert.Close(expected, Run(backend, effectCase, x), Tolerance, "ZeroTapLoop");
    }

    [Fact]
    public void AnUndelayedLoopOutputIsRefused()
    {
        var jit = Assert.Throws<InvalidOperationException>(() => DspCompiler.CompileJit<UndelayedLoopEffect>());
        Assert.Contains("DelayLoop", jit.Message);

        Assert.Throws<InvalidOperationException>(() => DspCompiler.CompileCpp<UndelayedLoopEffect>("Undelayed"));
    }
}
