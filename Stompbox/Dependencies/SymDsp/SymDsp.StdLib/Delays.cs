namespace SymDsp.StdLib;

public static class Delays
{
    /// <summary>
    /// Delay by a fractional number of samples, interpolating linearly between the two nearest samples.
    /// Both taps are clamped to maxSeconds, so within a sample of the maximum the delay stops at it.
    /// </summary>
    public static Signal LinearDelay(this Signal x, Signal samples, double maxSeconds)
    {
        Signal whole = DspMath.Floor(samples);
        Signal fraction = samples - whole;

        Signal earlier = x.Delay(whole, maxSeconds);
        Signal later = x.Delay(whole + 1.0, maxSeconds);

        return earlier + ((later - earlier) * fraction);
    }

    /// <summary>
    /// Delay by a fractional number of samples with a first-order allpass (Thiran) interpolator: unlike linear
    /// interpolation it has no high-frequency loss, so it suits taps inside feedback loops (reverbs, tuned
    /// combs), where a lowpass would compound on every pass. The delay is exact at low frequencies; it's meant
    /// for lengths that change slowly (a glide), not for fast modulation, since the interpolator has state.
    /// The fraction is kept between 0.5 and 1.5 samples, so the shortest delay is 0.5 samples (1.5 inside a
    /// DelayLoop, whose taps are at least 1). maxSeconds must cover the longest length plus a sample.
    /// </summary>
    public static Signal AllpassDelay(this Signal x, Signal samples, double maxSeconds)
    {
        Signal whole = DspMath.Floor(samples - 0.5);
        Signal fraction = samples - whole;
        Signal eta = (1.0 - fraction) / (1.0 + fraction);

        Signal earlier = x.Delay(whole, maxSeconds);
        Signal later = x.Delay(whole + 1.0, maxSeconds);

        // y = η·x(n - whole) + x(n - whole - 1) - η·y'
        return earlier.Feedback((e, yPrev) => (eta * (e - yPrev)) + later);
    }

    /// <summary>
    /// A delay-line pitch shifter (the "rotating tape heads" of Faust's ef.transpose and the classic shimmer
    /// reverbs): two taps sweep through a window of windowSeconds at 1 - ratio samples per sample, half a
    /// window apart, so the signal is read faster (up) or slower (down) than it's written. When a tap reaches
    /// the end of the window it jumps back to the start, where its gain is 0.
    /// - The taps' gains are sin(π·phase) and the other tap's, |cos(π·phase)|: an equal-power crossfade, as
    ///   the taps are half a window apart and so mostly uncorrelated in the dense material a shimmer feeds it.
    ///   On a dry, steady tone the two can be in phase, and the level then ripples by up to +3 dB at twice the
    ///   rate the taps sweep. Longer windows ripple and splice less often but smear attacks (30 to 100 ms are
    ///   usual).
    /// - The taps read 1 to 1 + window samples back (linearly interpolated), so it works on a DelayLoop's
    ///   output, inside the loop; the delay is window / 2 on average. At 0 semitones it's a plain delay of
    ///   1 + window / 2 samples.
    /// - It doesn't filter: shifting up by an octave folds whatever is above a quarter of the sample rate back
    ///   down, so lowpass first when that matters.
    /// semitones can change every sample; it moves the taps' speed, not their position, so it doesn't click.
    /// </summary>
    public static Signal PitchShift(this Signal x, Signal semitones, double windowSeconds)
    {
        if (!(windowSeconds > 0.0 && double.IsFinite(windowSeconds)))
            throw new ArgumentOutOfRangeException(nameof(windowSeconds), "The window must be longer than 0.");

        Signal window = windowSeconds * DspGraph.SampleRate;
        Signal ratio = DspMath.Exp(semitones * (Math.Log(2.0) / 12.0));

        // How far the taps move through the window each sample, as a fraction of it.
        Signal step = (1.0 - ratio) * ((1.0 / windowSeconds) / DspGraph.SampleRate);

        Signal phase = step.Feedback((s, previous) => (previous + s).Fract());
        Signal otherPhase = (phase + 0.5).Fract();

        // The taps read up to window + 2 samples back: 1 ms covers the 2 at any rate above 2 kHz.
        double maxSeconds = windowSeconds + 0.001;

        Signal tap = x.LinearDelay(1.0 + (phase * window), maxSeconds);
        Signal otherTap = x.LinearDelay(1.0 + (otherPhase * window), maxSeconds);

        return (tap * DspMath.Sin(phase * Math.PI)) + (otherTap * DspMath.Sin(otherPhase * Math.PI));
    }
}
