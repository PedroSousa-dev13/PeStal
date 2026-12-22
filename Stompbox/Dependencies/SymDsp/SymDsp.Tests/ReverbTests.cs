namespace SymDsp.Tests;

/// <summary>StdLib's AllpassDelay, SmoothControlFromFirst and Freeverb blocks, against direct computation.</summary>
public class ReverbTests
{
    private const int BlockSize = 64;
    private const double Tolerance = 1e-5;

    public static IEnumerable<object[]> Backends() => DspBackend.AvailableNames();

    private static float[] Run(string backend, EffectCase effectCase, float[] input) =>
        DspBackend.Get(backend).Run(effectCase, input, BlockSize);

    private static double At(double[] y, int n) => n >= 0 ? y[n] : 0.0;

    private static double At(float[] x, int n) => n >= 0 ? x[n] : 0.0;

    // The first-order allpass (Thiran) tap: y = η·x(n - whole) + x(n - whole - 1) - η·y', with the fraction
    // in [0.5, 1.5).
    private static double Thiran(Func<int, double> x, double length, int n, double yPrev)
    {
        double whole = Math.Floor(length - 0.5);
        double fraction = length - whole;
        double eta = (1.0 - fraction) / (1.0 + fraction);

        return (eta * (x(n - (int)whole) - yPrev)) + x(n - (int)whole - 1);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void AllpassDelayGlides(string backend)
    {
        var x = TestSignals.Noise.Samples;
        double sampleRate = TestSignals.SampleRate;

        var expected = new float[x.Length];
        double phase = 0.0, y = 0.0;

        for (int n = 0; n < x.Length; n++)
        {
            double next = phase + (3.0 / sampleRate);
            phase = next - Math.Floor(next);

            double length = 20.0 + (6.0 * Math.Sin(phase * (2.0 * Math.PI)));

            y = Thiran(k => At(x, k), length, n, y);
            expected[n] = (float)y;
        }

        var effectCase = EffectCase.Create<GlidingAllpassDelayEffect>("GlidingAllpassDelay");

        SignalAssert.Close(expected, Run(backend, effectCase, x), Tolerance, "GlidingAllpassDelay");
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void AllpassDelayAtAWholeLengthIsADelay(string backend)
    {
        var x = TestSignals.Noise.Samples;

        var allpass = Run(backend, EffectCase.Create<WholeAllpassDelayEffect>("WholeAllpassDelay"), x);
        var delay = Run(backend, EffectCase.Create<WholeDelayEffect>("WholeDelay"), x);

        Assert.Equal(delay, allpass);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void FreeverbStagesMatchDirectComputation(string backend)
    {
        var x = TestSignals.Noise.Samples;

        var line = new double[x.Length];
        var combOut = new double[x.Length];
        var apLine = new double[x.Length];
        var expected = new float[x.Length];

        double tapComb = 0.0, lowpass = 0.0, tapAllpass = 0.0;

        for (int n = 0; n < x.Length; n++)
        {
            // Comb: out = the line 30.4 back; line = x + 0.8 · lowpass(out), lowpass pole 0.3.
            tapComb = Thiran(k => At(line, k), 30.4, n, tapComb);
            lowpass = (0.7 * tapComb) + (0.3 * lowpass);
            line[n] = x[n] + (0.8 * lowpass);
            combOut[n] = tapComb;

            // Allpass: line = in + 0.5 · (the line 11.7 back); out = (the line 11.7 back) - in.
            tapAllpass = Thiran(k => At(apLine, k), 11.7, n, tapAllpass);
            apLine[n] = combOut[n] + (0.5 * tapAllpass);
            expected[n] = (float)(tapAllpass - combOut[n]);
        }

        var effectCase = EffectCase.Create<FreeverbStagesEffect>("FreeverbStages");

        SignalAssert.Close(expected, Run(backend, effectCase, x), Tolerance, "FreeverbStages");
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void SmoothControlFromFirstStartsAtTheValue(string backend)
    {
        var x = TestSignals.Impulse.Samples;

        var output = Run(backend, EffectCase.Create<SmoothFromFirstEffect>("SmoothFromFirst"), x);

        Assert.All(output, v => Assert.Equal(0.7f, v));
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void FreeverbKeepsNoiseAtItsLevel(string backend)
    {
        // A second of noise; the tail (RT60 0.3 s) has built up by the second half.
        var random = new Random(3);
        var x = new float[(int)TestSignals.SampleRate];

        for (int i = 0; i < x.Length; i++)
            x[i] = (float)(random.NextDouble() - 0.5);

        foreach (var (room, damping) in new[] { (1.0, 20000.0), (0.5, 1000.0), (1.5, 5000.0) })
        {
            var effectCase = EffectCase.Create<FreeverbEffect>("Freeverb", [("room", room), ("damping", damping)]);
            var y = Run(backend, effectCase, x);

            double inEnergy = 0.0, outEnergy = 0.0;

            for (int i = x.Length / 2; i < x.Length; i++)
            {
                inEnergy += (double)x[i] * x[i];
                outEnergy += (double)y[i] * y[i];
            }

            double db = 10.0 * Math.Log10(outEnergy / inEnergy);

            Assert.InRange(db, -1.0, 1.0);
        }
    }

    /// <summary>The comb and allpass with whole-sample taps (interpolate: false), against direct computation.</summary>
    [Theory]
    [MemberData(nameof(Backends))]
    public void WholeSampleFreeverbStagesMatchDirectComputation(string backend)
    {
        var x = TestSignals.Noise.Samples;

        var line = new double[x.Length];
        var combOut = new double[x.Length];
        var apLine = new double[x.Length];
        var expected = new float[x.Length];

        double lowpass = 0.0;

        for (int n = 0; n < x.Length; n++)
        {
            // Comb: out = the line 30 back; line = x + 0.8 · lowpass(out), lowpass pole 0.3.
            combOut[n] = At(line, n - 30);
            lowpass = (0.7 * combOut[n]) + (0.3 * lowpass);
            line[n] = x[n] + (0.8 * lowpass);

            // Allpass: line = in + 0.5 · (the line 11 back); out = (the line 11 back) - in.
            double tap = At(apLine, n - 11);

            apLine[n] = combOut[n] + (0.5 * tap);
            expected[n] = (float)(tap - combOut[n]);
        }

        var effectCase = EffectCase.Create<WholeSampleFreeverbStagesEffect>("WholeSampleFreeverbStages");

        SignalAssert.Close(expected, Run(backend, effectCase, x), Tolerance, "WholeSampleFreeverbStages");
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void FixedRoomFreeverbKeepsNoiseAtItsLevel(string backend)
    {
        var random = new Random(3);
        var x = new float[(int)TestSignals.SampleRate];

        for (int i = 0; i < x.Length; i++)
            x[i] = (float)(random.NextDouble() - 0.5);

        foreach (double damping in new[] { 20000.0, 1000.0, 5000.0 })
        {
            var effectCase = EffectCase.Create<FixedRoomFreeverbEffect>("FixedRoomFreeverb", [("damping", damping)]);
            var y = Run(backend, effectCase, x);

            double inEnergy = 0.0, outEnergy = 0.0;

            for (int i = x.Length / 2; i < x.Length; i++)
            {
                inEnergy += (double)x[i] * x[i];
                outEnergy += (double)y[i] * y[i];
            }

            double db = 10.0 * Math.Log10(outEnergy / inEnergy);

            Assert.InRange(db, -1.0, 1.0);
        }
    }
}
