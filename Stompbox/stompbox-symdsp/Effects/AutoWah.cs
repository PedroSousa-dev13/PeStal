using SymDsp;
using SymDsp.StdLib;

namespace StompboxSymDsp.Effects;

/// <summary>
/// An envelope-controlled wah (FaustStomp's autowah.dsp: ve.autowah, a <see cref="CryBaby"/> whose pedal
/// follows the input's level, mixed with the dry signal by Level). Fixed rather than copied: the envelope is
/// limited to 1, the pedal's full travel (Faust passed it on as is: an input peak above about 2.5 pushed the
/// resonance past Nyquist and the filter blew up); Level is smoothed; the coefficient smoothing takes the same time
/// at any sample rate.
/// </summary>
[DspEffectInfo(Name = "AutoWah", Description = "Wah effect with auto open/close", Category = "Modulation")]
[DspMeta(StompboxMeta.BackgroundColor, "#e00095")]
[DspMeta(StompboxMeta.ForegroundColor, "#ffffff")]
public class AutoWah : DspEffect
{

    public override Signal Build(Signal input)
    {
        var level = Param("Level", defaultValue: 0.5, min: 0, max: 1, new()
        {
            Description = "Wah effect strength",
        });

        var sensitivity = Param("Sensitivity", 0, -24, 36, new() { Description = "Envelope input gain", Format = "{0:0}dB" });
        var decay = Param("Decay", 100, 10, 1000, new() { Description = "Envelope release time", Format = "{0:0}ms", Power = 2 });
        var manual = Param("Manual", 0, 0, 1, new() { Description = "Resting position of the sweep" });
        var resonance = Param("Resonance", 1, 0.5, 2, new() { Description = "Filter resonance", Power = 1.585, Advanced = true });
        var reverse = Param("Reverse", 0, 0, 1, new() { Description = "Sweep down on louder notes", Step = 1, Advanced = true });
        Signal release = DspMath.Exp(-1.0 / (decay.SmoothControlFromFirst() * (0.001 * DspGraph.SampleRate)));
        Signal rectified = DspMath.Abs(input);

        Signal envelope = rectified.Feedback(
            (x, previous) => DspMath.Max(x, (release * previous) + ((1.0 - release) * x)));

        Signal motion = DspMath.Min(envelope * sensitivity.DbToLinear().SmoothControlFromFirst(), 1.0);
        Signal position = manual.SmoothControlFromFirst() + ((1.0 - manual.SmoothControlFromFirst()) * motion);
        Signal sweep = DspMath.Select(reverse > 0.5, 1.0 - position, position);
        Signal wah = CryBaby.Build(input, sweep, resonance.SmoothControlFromFirst());

        return input.DryWetMix(wah, level.SmoothControl());
    }
}
