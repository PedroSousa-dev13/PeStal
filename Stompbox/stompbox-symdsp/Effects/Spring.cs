using SymDsp;
using SymDsp.StdLib;

namespace StompboxSymDsp.Effects;

/// <summary>
/// A spring reverb tank: two springs of different lengths, each a feedback delay line with a damping lowpass,
/// whose sum passes through a chain of short allpass delays — the dispersive bounce that gives a spring its
/// chirp and drip. The wet path is band-limited like a real tank (high-pass 250 Hz, the top set by Tone).
/// - Time is the decay: each line's feedback comes from its own length, so both springs fall 60 dB in Time.
/// - Tone is the damping cutoff, 800 Hz to 6 kHz, so highs die faster than lows.
/// - Blend is the Reverb's mix: dry 1 - Blend², wet Blend × the tank's level.
/// </summary>
[DspEffectInfo(Name = "Spring", Description = "Spring reverb tank", Category = "Reverb")]
[DspMeta(StompboxMeta.BackgroundColor, "#5c7d57")]
[DspMeta(StompboxMeta.ForegroundColor, "#ffffff")]
public class Spring : ReverbEffect
{
    private const double WetLevel = 0.36;

    // The two springs' loop lengths, in seconds (a real tank's are tens of milliseconds).
    private const double LineASeconds = 0.0311;
    private const double LineBSeconds = 0.0389;

    // The bounce's dispersive allpass delays, in seconds: short, growing, overlapping.
    private static readonly double[] BounceSeconds = { 0.00071, 0.00097, 0.00131, 0.00167, 0.00209, 0.00251 };

    public override Signal Build(Signal input)
    {
        var time = Param("Time", defaultValue: 1.8, min: 0.2, max: 6, new()
        {
            Description = "Length of reverb decay",
            Format = "{0:0.0}s",
            Power = 2,
        });

        var tone = Param("Tone", defaultValue: 0.55, min: 0, max: 1, new()
        {
            Description = "Brightness of the reverb tail",
            Format = "{0:0.00}",
        });

        var blend = Param("Blend", defaultValue: 40, min: 0, max: 100, new()
        {
            Description = "Dry/wet effect blend",
            Format = "{0:0}",
            Step = 1,
        });

        // 800 Hz .. 6 kHz, exponentially.
        Signal dampingHz = 800.0 * DspMath.Exp(tone.SmoothControlFromFirst() * Math.Log(7.5));

        Signal tank = SpringLine(input, LineASeconds, time, dampingHz) + SpringLine(input, LineBSeconds, time, dampingHz);

        Signal bounced = tank;

        foreach (double seconds in BounceSeconds)
            bounced = bounced.AllpassDelay(seconds * DspGraph.SampleRate, seconds + 0.002);

        // The tank's band: a spring carries roughly 250 Hz to 6 kHz.
        var drip = Param("Drip", 1, 0, 1, new() { Description = "Dispersive spring bounce", Advanced = true });
        Signal wet = tank.DryWetMix(bounced, drip.SmoothControlFromFirst()).ButterworthHP2(250.0);

        Signal mix = (blend * 0.01).SmoothControlFromFirst();
        Signal dry = 1.0 - (mix * mix);

        return (dry * input) + ((mix * WetLevel) * ShapeTail(wet));
    }

    /// <summary>One spring: a feedback delay line with a damping lowpass in the loop. The feedback comes from
    /// the RT60 (time) and the loop's own length, so both springs decay together, as Reverbs.Freeverb's combs.</summary>
    private static Signal SpringLine(Signal input, double lineSeconds, Signal time, Signal dampingHz)
    {
        Signal samples = lineSeconds * DspGraph.SampleRate;
        Signal logGainPerSample = (-3.0 * Math.Log(10.0)) / (time * DspGraph.SampleRate);
        Signal feedback = DspMath.Exp(samples * logGainPerSample).SmoothControlFromFirst();
        Signal damp = DspMath.Exp(dampingHz * (-2.0 * Math.PI / DspGraph.SampleRate)).SmoothControlFromFirst();

        Signal output = default;

        input.DelayLoop((x, loop) =>
        {
            output = loop.LinearDelay(samples, lineSeconds + 0.002).Smooth(damp);
            return x + (feedback * output);
        });

        return output;
    }
}
