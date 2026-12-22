namespace SymDsp.StdLib;

public static class Filters
{
    // Q of a 2nd-order Butterworth section (and of the allpass an LR4 crossover sums to).
    private static readonly double ButterworthQ = 1.0 / Math.Sqrt(2.0);

    public static Signal OnePoleLowpass(this Signal input, Signal cutoffHz)
    {
        Signal g = (Math.PI * cutoffHz) / DspGraph.SampleRate;
        Signal alpha = g / (1.0 + g);
        return input.Feedback((x, yPrev) => yPrev + alpha * (x - yPrev));
    }

    /// <summary>
    /// A one-pole smoother, y = (1 - pole)·x + pole·y', as Faust's si.smooth. Starts from 0, so a smoothed
    /// parameter glides up from 0 when the effect starts.
    /// </summary>
    public static Signal Smooth(this Signal input, Signal pole)
    {
        Signal gain = 1.0 - pole;

        return input.Feedback((x, yPrev) => (gain * x) + (pole * yPrev));
    }

    /// <summary>
    /// Smoothing for a control such as a parameter, as Faust's si.smoo: pole 1 - 44.1/SR, a time constant of
    /// about 23 ms at any sample rate.
    /// </summary>
    public static Signal SmoothControl(this Signal input) => input.Smooth(1.0 - (44.1 / DspGraph.SampleRate));

    /// <summary>
    /// SmoothControl that starts at its input's first value (after Prepare or Reset) instead of gliding up
    /// from 0: for controls where the glide would be heard, such as feedback or a wet level.
    /// </summary>
    public static Signal SmoothControlFromFirst(this Signal input) =>
        input.SmoothFromFirst(1.0 - (44.1 / DspGraph.SampleRate));

    /// <summary>
    /// A glide: a one-pole smoother with a time constant in seconds (63% of a change after that time) that
    /// starts at its input's first value. For delay lengths, which bend the pitch while they move.
    /// </summary>
    public static Signal GlideFromFirst(this Signal input, double seconds) =>
        input.SmoothFromFirst(DspMath.Exp(-1.0 / (seconds * DspGraph.SampleRate)));

    /// <summary>Smooth (pole as there) starting at the input's first value after Prepare or Reset.</summary>
    public static Signal SmoothFromFirst(this Signal input, Signal pole)
    {
        var started = DspGraph.Current.CreateState("started", 0.0);

        Signal smoothed = input.Feedback(
            (x, yPrev) => DspMath.Select(started.Read() > 0.5, x + ((yPrev - x) * pole), x));

        started.Write(1.0);

        return smoothed;
    }

    public static Signal SaturatingOnePole(this Signal input, Signal cutoffHz, Signal drive)
    {
        Signal g = (Math.PI * cutoffHz) / DspGraph.SampleRate;
        Signal alpha = g / (1.0 + g);
        Signal saturated = DspMath.Tanh(input * drive) / drive;
        return saturated.Feedback((x, yPrev) => yPrev + alpha * (x - yPrev));
    }

    /// <summary>
    /// Normalized Transposed Direct Form II Biquad (a0 already divided out).
    /// </summary>
    public static Signal Biquad(this Signal x, Signal b0, Signal b1, Signal b2, Signal a1, Signal a2)
    {
        var s1 = DspGraph.Current.CreateState("bq1", 0.0);
        var s2 = DspGraph.Current.CreateState("bq2", 0.0);

        Signal y = (b0 * x) + s1.Read();
        s1.Write((b1 * x) - (a1 * y) + s2.Read());
        s2.Write((b2 * x) - (a2 * y));

        return y;
    }

    /// <summary>
    /// A first-order section (a0 divided out), as Faust's fi.tf1: y = b0·x + b1·x' - a1·y', in transposed
    /// direct form II (one state).
    /// </summary>
    public static Signal Tf1(this Signal x, Signal b0, Signal b1, Signal a1)
    {
        var s = DspGraph.Current.CreateState("tf1", 0.0);

        Signal y = (b0 * x) + s.Read();
        s.Write((b1 * x) - (a1 * y));

        return y;
    }

    /// <summary>
    /// A first-order Butterworth lowpass by the bilinear transform with the cutoff prewarped, as Faust's
    /// fi.lowpass(1, f): exactly -3 dB at the cutoff and a zero at Nyquist.
    /// </summary>
    public static Signal ButterworthLP1(this Signal input, Signal cutoffHz)
    {
        Signal k = DspMath.Tan(cutoffHz * (Math.PI / DspGraph.SampleRate));
        Signal b = k / (1.0 + k);

        return input.Tf1(b, b, (k - 1.0) / (k + 1.0));
    }

    /// <summary>
    /// The shared part of the 2nd-order Butterworth sections: the bilinear transform with the cutoff prewarped,
    /// K = tan(π·f/SR), so one tan and one division per update (the RBJ form needs sin and cos). Written as
    /// f · (π/SR) so the constant part is computed once per block even when f changes per sample.
    /// </summary>
    private static (Signal K2, Signal Norm, Signal A1, Signal A2) ButterworthSection(Signal cutoffHz)
    {
        Signal k = DspMath.Tan(cutoffHz * (Math.PI / DspGraph.SampleRate));
        Signal kOverQ = k * (1.0 / ButterworthQ);
        Signal k2 = k * k;
        Signal norm = 1.0 / (1.0 + kOverQ + k2);

        Signal a1 = 2.0 * (k2 - 1.0) * norm;
        Signal a2 = (1.0 - kOverQ + k2) * norm;

        return (k2, norm, a1, a2);
    }

    public static Signal ButterworthLP2(this Signal input, Signal cutoffHz)
    {
        var (k2, norm, a1, a2) = ButterworthSection(cutoffHz);

        Signal b0 = k2 * norm;

        return input.Biquad(b0, 2.0 * b0, b0, a1, a2);
    }

    public static Signal ButterworthHP2(this Signal input, Signal cutoffHz)
    {
        var (_, norm, a1, a2) = ButterworthSection(cutoffHz);

        return input.Biquad(norm, -2.0 * norm, norm, a1, a2);
    }

    /// <summary>
    /// A peaking (bell) EQ: levelDb of boost or cut at freqHz, bandwidthHz wide, as Faust's fi.peak_eq. The
    /// bilinear transform of a 2nd-order section with the center prewarped and the bandwidth prewarped too; when
    /// boosting the pole sets the bandwidth, when cutting the zero does, so boosts and cuts mirror each other.
    /// Only the level-dependent part is per sample when the level is.
    /// </summary>
    public static Signal PeakEq(this Signal input, Signal levelDb, Signal freqHz, Signal bandwidthHz)
    {
        Signal sampleRate = DspGraph.SampleRate;

        Signal c = 1.0 / DspMath.Tan(freqHz * (Math.PI / sampleRate));
        Signal c2 = c * c;

        // a·c and g·a·c, with a = π·B·T / sin(ω·T), the prewarped bandwidth.
        Signal ac = bandwidthHz * (Math.PI / sampleRate) / DspMath.Sin(freqHz * (2.0 * Math.PI / sampleRate)) * c;
        Signal gac = DspMath.Abs(levelDb).DbToLinear() * ac;

        Signal boost = levelDb > 0.0;
        Signal zeroTerm = DspMath.Select(boost, gac, ac);
        Signal poleTerm = DspMath.Select(boost, ac, gac);

        Signal invD = 1.0 / (1.0 + poleTerm + c2);

        Signal b0 = (1.0 + zeroTerm + c2) * invD;
        Signal b1 = 2.0 * (1.0 - c2) * invD;
        Signal b2 = (1.0 - zeroTerm + c2) * invD;
        Signal a2 = (1.0 - poleTerm + c2) * invD;

        // a1 equals b1: the analog section has equal s² and constant terms in numerator and denominator.
        return input.Biquad(b0, b1, b2, b1, a2);
    }

    /// <summary>
    /// 2nd-order Linkwitz-Riley (LR2) allpass equalizer matching the phase shift of an LR4 split at cutoffHz.
    /// </summary>
    public static Signal AllpassLR4(this Signal input, Signal cutoffHz)
    {
        Signal w0 = (2.0 * Math.PI * cutoffHz) / DspGraph.SampleRate;
        Signal cosW0 = DspMath.Cos(w0);
        Signal alpha = DspMath.Sin(w0) / (2.0 * ButterworthQ);
        Signal invA0 = 1.0 / (1.0 + alpha);

        Signal b0 = (1.0 - alpha) * invA0;
        Signal b1 = (-2.0 * cosW0) * invA0;

        return input.Biquad(b0, b1, 1.0, b1, b0);
    }

    /// <summary>
    /// A 2nd-order allpass with its poles at radius·e^(±i·theta), as Faust's phaser ap2p: the phase turns
    /// through 360° around theta (radians per sample), more sharply the closer radius is to 1. Phasers and
    /// allpass vibratos sweep theta.
    /// </summary>
    public static Signal ResonantAllpass2(this Signal input, Signal radius, Signal theta)
    {
        Signal a2 = radius * radius;
        Signal a1 = -2.0 * radius * DspMath.Cos(theta);

        return input.Biquad(a2, a1, 1.0, a1, a2);
    }

    /// <summary>The coefficients of a Butterworth (k = 1/Q = √2) TPT state-variable filter.</summary>
    private readonly record struct SvfCoefficients(Signal G, Signal InvD, Signal TwoInvD, Signal GInvD);

    private static SvfCoefficients ButterworthSvfCoefficients(Signal cutoffHz)
    {
        Signal g = DspMath.Tan(cutoffHz * (Math.PI / DspGraph.SampleRate));
        Signal d = (g * (g + Math.Sqrt(2.0))) + 1.0;

        return new SvfCoefficients(g, 1.0 / d, 2.0 / d, g / d);
    }

    /// <summary>
    /// Zavalishin's topology-preserving (TPT) state-variable filter, as Faust's fi.svf: the low, band and high
    /// outputs of one 2nd-order Butterworth section. Unlike a biquad, its states are the integrators' outputs, so
    /// it stays well behaved when the cutoff jumps, and it keeps precision at low cutoffs.
    /// </summary>
    private static (Signal Low, Signal Band, Signal High) ButterworthSvf(Signal x, SvfCoefficients c)
    {
        var s1 = DspGraph.Current.CreateState("svf1", 0.0);
        var s2 = DspGraph.Current.CreateState("svf2", 0.0);

        Signal t = s1.Read() + (c.G * (x - s2.Read()));
        Signal band = c.InvD * t;
        Signal low = s2.Read() + (c.GInvD * t);

        s1.Write((c.TwoInvD * t) - s1.Read());
        s2.Write((2.0 * low) - s2.Read());

        Signal high = x - (low + (Math.Sqrt(2.0) * band));

        return (low, band, high);
    }

    /// <summary>
    /// 4th-order Linkwitz-Riley (LR4 = 24 dB/oct) 2-way crossover: two Butterworth sections per band, as Faust's
    /// fi.crossover2LR4. Built on state-variable filters rather than biquads, so a sudden cutoff change doesn't
    /// spike (biquads overshot ~30x on a 100x drop); the settled output is the same.
    /// </summary>
    public static (Signal Low, Signal High) Crossover2LR4(this Signal input, Signal cutoffHz)
    {
        var c = ButterworthSvfCoefficients(cutoffHz);
        var first = ButterworthSvf(input, c);

        Signal low = ButterworthSvf(first.Low, c).Low;
        Signal high = ButterworthSvf(first.High, c).High;

        return (low, high);
    }

    /// <summary>
    /// Phase-coherent 4-band Linkwitz-Riley 4th-order crossover (matching Faust's fi.crossover4LR4).
    /// </summary>
    public static Signal[] Crossover4LR4(this Signal input, Signal f1, Signal f2, Signal f3)
    {
        // First split at f2 with phase alignment for f1 and f3
        var (lowMid, midHigh) = input.Crossover2LR4(f2);
        var (band0, band1) = lowMid.AllpassLR4(f3).Crossover2LR4(f1);
        var (band2, band3) = midHigh.AllpassLR4(f1).Crossover2LR4(f3);

        return new Signal[] { band0, band1, band2, band3 };
    }
}
