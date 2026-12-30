using SymDsp;
using SymDsp.StdLib;

namespace StompboxSymDsp.Effects;

/// <summary>
/// A distortion pedal: a gain stage into a clipping curve that blends a soft (tanh) and a hard (clamp) clipper,
/// then a tone lowpass and the output level. It complements the Screamer's mid-hump overdrive: flatter EQ, more
/// gain and harder edges — the pedal for tight rhythm and thick chords.
/// - Drive sets the pre-gain, 1 to 128 (0 to +42 dB) exponentially, smoothed.
/// - Edge blends the clippers: 0 is the soft tanh knee, 1 the hard clip at the same ceiling (±1).
/// - Tone is the post-clip lowpass, 600 Hz to 8 kHz exponentially (dark to bright).
/// - Level is the output, ±20 dB.
/// The clippers are odd-symmetric, so the output carries no DC offset to block.
/// </summary>
[DspEffectInfo(Name = "Distortion", Description = "Hard/soft clipping distortion", Category = "Drive")]
[DspMeta(StompboxMeta.BackgroundColor, "#8c3a1e")]
[DspMeta(StompboxMeta.ForegroundColor, "#ffffff")]
public class Distortion : DspEffect
{
    private const double MaxPreGain = 128.0;

    public override Signal Build(Signal input)
    {
        var drive = Param("Drive", defaultValue: 0.5, min: 0, max: 1, new()
        {
            Description = "Drive/strength",
        });

        var edge = Param("Edge", defaultValue: 0.5, min: 0, max: 1, new()
        {
            Description = "Soft to hard clipping",
            Format = "{0:0.00}",
            Advanced = true,
        });

        var tone = Param("Tone", defaultValue: 0.55, min: 0, max: 1, new()
        {
            Description = "Amount of high frequency roll-off",
            Format = "{0:0.00}",
        });

        // A volume pot: silent at zero, near the clean guitar's level at noon, about 20 dB over it at the top.
        var level = Param("Level", defaultValue: -17.7, min: -46, max: 0, new()
        {
            Description = "Output volume level",
            Power = 0.7,
        });

        // Pre-gain: 1 .. 128 exponentially, so the knob feels even from clean to fuzz-adjacent.
        Signal preGain = DspMath.Exp(drive.SmoothControlFromFirst() * Math.Log(MaxPreGain));
        Signal gained = input * preGain;

        // Soft: tanh (unit ceiling). Hard: clamp to ±1. Edge crossfades between them.
        Signal edgeMix = edge.SmoothControlFromFirst();
        Signal soft = DspMath.Tanh(gained);
        Signal hard = DspMath.Min(DspMath.Max(gained, -1.0), 1.0);
        Signal clipped = ((1.0 - edgeMix) * soft) + (edgeMix * hard);

        // Tone: 600 Hz .. 8 kHz, exponentially.
        Signal toneHz = 600.0 * DspMath.Exp(tone.SmoothControlFromFirst() * Math.Log(8000.0 / 600.0));
        Signal toned = clipped.ButterworthLP2(toneHz);

        return toned * DspMath.Select(level <= -46.0, 0.0, level.DbToLinear()).SmoothControlFromFirst();
    }
}
