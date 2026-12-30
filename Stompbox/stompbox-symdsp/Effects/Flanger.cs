using SymDsp;
using SymDsp.StdLib;

namespace StompboxSymDsp.Effects;

/// <summary>
/// A feedback flanger (FaustStomp's flanger_mono.dsp): a delay swept by a sine LFO between 1 and 11 ms, with
/// feedback through the swept tap, mixed with the input. Fixed rather than copied: the output is normalized by
/// 1 + Depth instead of halved, so Depth 0 is unity gain (it was -6 dB) and Depth 1 is as before; FBack stops at
/// 0.95 (at 1 the loop has no loss at low frequencies, only the interpolation's damping, and it built up to
/// about 3x the input); Depth and FBack are smoothed. Faust's loop also fed back one sample later than it tapped
/// (its ~ adds a sample); here the feedback reads the same tap as the output, the usual flanger.
/// </summary>
[DspEffectInfo(Name = "Flanger", Description = "Flanging effect", Category = "Modulation")]
[DspMeta(StompboxMeta.BackgroundColor, "#94008c")]
[DspMeta(StompboxMeta.ForegroundColor, "#ffffff")]
public class Flanger : DspEffect
{
    private const double SweepSeconds = 0.01;

    public override Signal Build(Signal input)
    {
        var rateHz = Param("Rate", defaultValue: 0.2, min: 0, max: 5, new()
        {
            Description = "Speed of the sweep",
            Power = 2.5,
            Meta = { [StompboxMeta.CanSyncToHostBpm] = "rate" },
        });

        var depth = Param("Depth", defaultValue: 1, min: 0, max: 1, new()
        {
            Description = "How deep the comb notches are",
        });

        var feedback = Param("FBack", defaultValue: 0.5, min: 0, max: 0.95, new()
        {
            Description = "System feedback level",
        });

        var manual = Param("Manual", 1, 0.1, 6, new() { Description = "Minimum delay of the sweep", Format = "{0:0.0}ms" });
        var balance = Param("Mix", 100, 0, 100, new() { Description = "Blend the flanger with the clean input" });
        var width = Param("Width", 1, 0, 1, new() { Description = "How far the sweep travels above Manual" });

        Signal lfo = (1.0 + DspMath.Sin(rateHz.Phasor() * (2.0 * Math.PI))) * 0.5;
        Signal delaySamples = ((manual.SmoothControlFromFirst() * 0.001) + (SweepSeconds * width.SmoothControlFromFirst() * lfo)) * DspGraph.SampleRate;

        Signal smoothedFeedback = feedback.SmoothControl();
        Signal flanged = default;

        input.DelayLoop((x, loop) =>
        {
            flanged = loop.LinearDelay(delaySamples, maxSeconds: 0.006 + SweepSeconds + 0.001);

            return x + (smoothedFeedback * flanged);
        });

        Signal mix = depth.SmoothControl();

        return input.DryWetMix((input + (mix * flanged)) / (1.0 + mix), (balance * 0.01).SmoothControlFromFirst());
    }
}
