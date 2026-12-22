using SymDsp.StdLib;

namespace SymDsp.Tests;

/// <summary>StdLib's PitchShift, against direct computation and by the frequency it moves a sine to.</summary>
public class PitchShiftTests
{
    private const int BlockSize = 64;
    private const double Tolerance = 1e-5;
    private const double WindowSeconds = 0.02;

    public static IEnumerable<object[]> Backends() => DspBackend.AvailableNames();

    private static float[] Run(string backend, EffectCase effectCase, float[] input) =>
        DspBackend.Get(backend).Run(effectCase, input, BlockSize);

    private static EffectCase Shifter(double semitones) =>
        EffectCase.Create<PitchShiftEffect>("PitchShift", [("semitones", semitones)]);

    /// <summary>
    /// The shifter written out: the phase steps by (1 - ratio) / window each sample and wraps, and each tap
    /// reads 1 + phase × window samples back, linearly interpolated, with gain sin(π·phase).
    /// </summary>
    private class DirectShifter(double semitones)
    {
        private readonly double _window = WindowSeconds * TestSignals.SampleRate;
        private readonly double _ratio = Math.Pow(2.0, semitones / 12.0);
        private double _phase;

        public double Next(Func<int, double> x, int n)
        {
            double next = _phase + ((1.0 - _ratio) / _window);
            _phase = next - Math.Floor(next);

            double otherNext = _phase + 0.5;
            double otherPhase = otherNext - Math.Floor(otherNext);

            return (Tap(x, n, _phase) * Math.Sin(_phase * Math.PI)) +
                (Tap(x, n, otherPhase) * Math.Sin(otherPhase * Math.PI));
        }

        private double Tap(Func<int, double> x, int n, double phase)
        {
            double length = 1.0 + (phase * _window);
            int whole = (int)Math.Floor(length);
            double fraction = length - whole;

            double earlier = x(n - whole);
            double later = x(n - whole - 1);

            return earlier + ((later - earlier) * fraction);
        }
    }

    private static float[] Sine(double hz, double seconds)
    {
        var x = new float[(int)(seconds * TestSignals.SampleRate)];

        for (int i = 0; i < x.Length; i++)
            x[i] = (float)(0.5 * Math.Sin(2.0 * Math.PI * hz * i / TestSignals.SampleRate));

        return x;
    }

    /// <summary>The power of y at one frequency (a single DFT bin), over y from start on.</summary>
    private static double PowerAt(float[] y, int start, double hz)
    {
        double re = 0.0, im = 0.0;

        for (int i = start; i < y.Length; i++)
        {
            double angle = 2.0 * Math.PI * hz * i / TestSignals.SampleRate;

            re += y[i] * Math.Cos(angle);
            im += y[i] * Math.Sin(angle);
        }

        return (re * re) + (im * im);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void MatchesDirectComputation(string backend)
    {
        var x = TestSignals.Noise.Samples;

        foreach (double semitones in new[] { 12.0, -7.0, 0.5 })
        {
            var shifter = new DirectShifter(semitones);
            var expected = new float[x.Length];

            for (int n = 0; n < x.Length; n++)
                expected[n] = (float)shifter.Next(k => k >= 0 ? x[k] : 0.0, n);

            SignalAssert.Close(expected, Run(backend, Shifter(semitones), x), Tolerance, $"PitchShift {semitones}");
        }
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void ZeroSemitonesIsADelay(string backend)
    {
        var x = TestSignals.Noise.Samples;

        // 1 + window / 2: 481 samples at 48 kHz.
        int delay = 1 + (int)(WindowSeconds * TestSignals.SampleRate / 2.0);

        var expected = new float[x.Length];

        for (int n = delay; n < x.Length; n++)
            expected[n] = x[n - delay];

        SignalAssert.Close(expected, Run(backend, Shifter(0.0), x), Tolerance, "PitchShift 0");
    }

    /// <summary>
    /// A 1 kHz sine comes out at 1 kHz × 2^(semitones / 12): that frequency holds most of the output's power
    /// (the rest is the crossfades' sidebands), and there's next to nothing left at 1 kHz.
    /// </summary>
    [Theory]
    [MemberData(nameof(Backends))]
    public void MovesASineToTheShiftedFrequency(string backend)
    {
        var x = Sine(1000.0, 0.5);
        int start = (int)(0.05 * TestSignals.SampleRate);

        foreach (double semitones in new[] { 12.0, 7.0, -12.0 })
        {
            var y = Run(backend, Shifter(semitones), x);

            double shiftedHz = 1000.0 * Math.Pow(2.0, semitones / 12.0);

            double total = 0.0;

            for (int i = start; i < y.Length; i++)
                total += (double)y[i] * y[i];

            // A bin's power over N samples is N² / 4 × amplitude²; the total is N / 2 × amplitude².
            double n = y.Length - start;
            double shiftedShare = PowerAt(y, start, shiftedHz) * 2.0 / n / total;
            double originalShare = PowerAt(y, start, 1000.0) * 2.0 / n / total;

            Assert.True(shiftedShare > 0.5, $"{semitones} st: {shiftedShare:0.000} of the power at {shiftedHz:0} Hz");
            Assert.True(originalShare < 0.01, $"{semitones} st: {originalShare:0.000} of the power left at 1 kHz");
        }
    }

    /// <summary>
    /// Inside a DelayLoop, reading the loop's own line (a shimmer's feedback): y = x + 0.5 × shift(y), against
    /// direct computation. The taps are at least a sample back, so the loop is causal.
    /// </summary>
    [Theory]
    [MemberData(nameof(Backends))]
    public void WorksInsideADelayLoop(string backend)
    {
        var x = TestSignals.Noise.Samples;

        var shifter = new DirectShifter(12.0);
        var y = new double[x.Length];
        var expected = new float[x.Length];

        for (int n = 0; n < x.Length; n++)
        {
            y[n] = x[n] + (0.5 * shifter.Next(k => k >= 0 ? y[k] : 0.0, n));
            expected[n] = (float)y[n];
        }

        var effectCase = EffectCase.Create<PitchShiftLoopEffect>("PitchShiftLoop");

        SignalAssert.Close(expected, Run(backend, effectCase, x), Tolerance, "PitchShiftLoop");
    }

    [Fact]
    public void WindowMustBePositive()
    {
        var graph = new DspGraph();

        using (graph.EnterScope())
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => DspGraph.Input.PitchShift(12.0, 0.0));
        }
    }
}
