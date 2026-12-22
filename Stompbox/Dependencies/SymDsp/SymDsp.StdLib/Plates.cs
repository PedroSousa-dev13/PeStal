namespace SymDsp.StdLib;

/// <summary>
/// Jon Dattorro's plate reverb ("Effect Design, Part 1: Reverberator and Other Filters", J. Audio Eng. Soc.
/// 45(9), 1997, figure 1, after Griesinger): four input diffusers, then a "figure eight" tank of two halves, each
/// a modulated allpass, a delay, a damping lowpass, an allpass and a delay, feeding the other half. The output is
/// the sum of fourteen taps from the tank's lines (Dattorro's left and right outputs, summed to mono). The paper's
/// lengths are samples at 29761 Hz, scaled to the sample rate.
/// </summary>
public static class Plates
{
    private const double TuningSampleRate = 29761.0;

    // Dattorro's LFO excursion (samples at 29761 Hz) and a rate in the range he suggests.
    private const double Excursion = 16.0;
    private const double LfoHz = 1.0;

    // One trip around the tank: both halves' lines, in seconds. The decay multiplier is applied four times on
    // the way (twice per half).
    private const double LoopSeconds = (672 + 4453 + 1800 + 3720 + 908 + 4217 + 2656 + 3163) / TuningSampleRate;

    // The output's level once the tank's energy is normalized (below): measured so white noise comes out at its
    // own level, fully wet.
    private const double OutputNormalization = 0.46;

    /// <summary>
    /// A plate reverb:
    /// - decaySeconds is the time to fall 60 dB (RT60) at low frequencies: the tank's decay multiplier is set
    ///   from it and the tank's length.
    /// - dampingHz is the cutoff of the tank's lowpasses: higher frequencies decay faster than decaySeconds.
    /// The output is scaled so that, fully wet, white noise comes out at about its own level whatever the decay
    /// and damping. The controls are smoothed inside: pass them unsmoothed.
    /// </summary>
    public static Signal Plate(this Signal input, Signal decaySeconds, Signal dampingHz) =>
        PlateNetwork(input, decaySeconds, dampingHz, feed: null);

    /// <summary>
    /// A plate reverb with a pitch-shifted path in its tank (a shimmer): where the tank's right half feeds its
    /// left, the feed becomes √(1 - shimmer²) × itself + shimmer × shift(line) (shimmer 0..1), so the tail rises
    /// (or falls) by the shift once per trip around the tank (about 0.73 s). line is the tank's line at the end of
    /// the right half; shift may only read it delayed (StdLib's PitchShift does), and can filter what it returns.
    /// - The mix is equal-power: shifted and unshifted signal are at different pitches, so their energies add and
    ///   the tail keeps its length at any shimmer.
    /// - The tail always decays: in the tank the loop gain is the decay's, not a whole reverb's response (whose
    ///   resonances made a shimmer around a reverb swell or run away on tonal input). The worst case is a shift
    ///   of 0, where the two paths add in phase, up to √2; a trip around the tank loses more than that while
    ///   decaySeconds is under 14.5 s, so it's capped at 12 here. (At shift 0 the tail is then longer than
    ///   decaySeconds.)
    /// decaySeconds and dampingHz are as in Plate().
    /// </summary>
    public static Signal ShimmerPlate(this Signal input, Signal decaySeconds, Signal dampingHz, Signal shimmer,
        Func<Signal, Signal> shift)
    {
        Signal shifted = shimmer.SmoothControlFromFirst();
        Signal kept = DspMath.Sqrt(1.0 - (shimmer * shimmer)).SmoothControlFromFirst();

        return PlateNetwork(input, DspMath.Min(decaySeconds, MaxShimmerDecaySeconds), dampingHz,
            (line, rightEnd) => (kept * rightEnd) + (shifted * shift(line)));
    }

    // The longest decay ShimmerPlate allows: below the 14.5 s at which a trip around the tank (LoopSeconds, four
    // decay multipliers) loses only the √2 that a shift of 0 can add.
    private const double MaxShimmerDecaySeconds = 12.0;

    private static Signal PlateNetwork(Signal input, Signal decaySeconds, Signal dampingHz,
        Func<Signal, Signal, Signal>? feed)
    {
        Signal scale = DspGraph.SampleRate * (1.0 / TuningSampleRate);

        Signal Length(int tuning) => DspMath.Floor((tuning * scale) + 0.5);

        // Rounding adds at most half a sample, and modulation the excursion: covered at 14.9 kHz and up, with a
        // sample more for the interpolated taps.
        double MaxSeconds(int tuning, double extra = 0.0) => (tuning + extra + 2.0) / TuningSampleRate;

        // The decay multiplier: the tank loses 60 dB in decaySeconds, four multipliers per LoopSeconds.
        Signal decay = DspMath.Exp((-3.0 * Math.Log(10.0) * LoopSeconds / 4.0) / decaySeconds);
        Signal smoothedDecay = decay.SmoothControlFromFirst();

        // Dattorro's decay diffusion 2 follows the decay.
        Signal decayDiffusion2 = DspMath.Min(DspMath.Max(smoothedDecay + 0.15, 0.25), 0.5);

        Signal damp = DspMath.Exp(dampingHz * (-2.0 * Math.PI / DspGraph.SampleRate));
        Signal smoothedDamp = damp.SmoothControlFromFirst();

        Signal phase = ((Signal)LfoHz).Phasor() * (2.0 * Math.PI);
        Signal excursion = Excursion * scale;

        Signal leftModulation = excursion * DspMath.Sin(phase);
        Signal rightModulation = excursion * DspMath.Cos(phase);

        Signal diffused = input;

        foreach (var (tuning, g) in new[] { (142, 0.75), (107, 0.75), (379, 0.625), (277, 0.625) })
            diffused = Allpass(diffused, Length(tuning), g, MaxSeconds(tuning), interpolate: false).Output;

        Signal leftDelayIn = default, leftAllpassLine = default, leftEndIn = default;
        Signal rightDelayIn = default, rightAllpassLine = default;

        // The loop's line is the right half's last delay (Dattorro's node 59-63).
        Signal rightEndIn = diffused.DelayLoop((x, line) =>
        {
            Signal rightEnd = line.Delay(Length(3163), MaxSeconds(3163));

            Signal left = x + (smoothedDecay * (feed is null ? rightEnd : feed(line, rightEnd)));

            (leftDelayIn, _) = Allpass(left, Length(672) + leftModulation, -0.7, MaxSeconds(672, Excursion),
                interpolate: true);

            Signal leftDamped = leftDelayIn.Delay(Length(4453), MaxSeconds(4453)).Smooth(smoothedDamp);

            (leftEndIn, leftAllpassLine) = Allpass(smoothedDecay * leftDamped, Length(1800), decayDiffusion2,
                MaxSeconds(1800), interpolate: false);

            Signal leftEnd = leftEndIn.Delay(Length(3720), MaxSeconds(3720));

            Signal right = x + (smoothedDecay * leftEnd);

            (rightDelayIn, _) = Allpass(right, Length(908) + rightModulation, -0.7, MaxSeconds(908, Excursion),
                interpolate: true);

            Signal rightDamped = rightDelayIn.Delay(Length(4217), MaxSeconds(4217)).Smooth(smoothedDamp);

            (Signal rightOut, rightAllpassLine) = Allpass(smoothedDecay * rightDamped, Length(2656), decayDiffusion2,
                MaxSeconds(2656), interpolate: false);

            return rightOut;
        });

        // Dattorro's taps (table 2): his left output, then his right.
        Signal Tap(Signal line, int tuning, int lineTuning) => line.Delay(Length(tuning), MaxSeconds(lineTuning));

        Signal output =
            Tap(rightDelayIn, 266, 4217) + Tap(rightDelayIn, 2974, 4217) - Tap(rightAllpassLine, 1913, 2656) +
            Tap(rightEndIn, 1996, 3163) - Tap(leftDelayIn, 1990, 4453) - Tap(leftAllpassLine, 187, 1800) -
            Tap(leftEndIn, 1066, 3720) +
            Tap(leftDelayIn, 353, 4453) + Tap(leftDelayIn, 3627, 4453) - Tap(leftAllpassLine, 1228, 1800) +
            Tap(leftEndIn, 2673, 3720) - Tap(rightDelayIn, 2111, 4217) - Tap(rightAllpassLine, 335, 2656) -
            Tap(rightEndIn, 121, 3163);

        // The output's energy gain on white noise, in two parts:
        // - Six taps are before any decay multiplier, eight after one multiplier and one damping lowpass (energy
        //   gain (1 - p)/(1 + p) on white noise): 1 + (8/6)·decay²·(1 - p)/(1 + p).
        // - Recirculation, as a comb of half the tank (gain decay², one damping lowpass):
        //   1 + c / √(((1 - p)² - c)((1 + p)² - c)), c = g²(1 - p)², as Reverbs.Freeverb's combs.
        // Measured within ±0.6 dB of this from 0.5 to 10 s and 1 to 20 kHz damping.
        Signal oneMinusDampSquared = (1.0 - damp) * (1.0 - damp);
        Signal onePlusDampSquared = (1.0 + damp) * (1.0 + damp);
        Signal halfGain = decay * decay;
        Signal c = (halfGain * halfGain) * oneMinusDampSquared;
        Signal recirculation = 1.0 + (c / DspMath.Sqrt((oneMinusDampSquared - c) * (onePlusDampSquared - c)));
        Signal firstPass = 1.0 + ((8.0 / 6.0) * halfGain * ((1.0 - damp) / (1.0 + damp)));
        Signal energy = firstPass * recirculation;

        Signal gain = (OutputNormalization / DspMath.Sqrt(energy)).SmoothControlFromFirst();

        return output * gain;
    }

    /// <summary>
    /// A Schroeder allpass, H = (z^-L - g) / (1 - g·z^-L): the line w = x + g·w(n - L), the output
    /// w(n - L) - g·w. Flat for |g| &lt; 1. Returns the output and the line, for taps.
    /// </summary>
    private static (Signal Output, Signal Line) Allpass(Signal x, Signal samples, Signal g, double maxSeconds,
        bool interpolate)
    {
        Signal delayed = default;

        Signal line = x.DelayLoop((input, loop) =>
        {
            delayed = interpolate ? loop.LinearDelay(samples, maxSeconds) : loop.Delay(samples, maxSeconds);

            return input + (g * delayed);
        });

        return (delayed - (g * line), line);
    }
}
