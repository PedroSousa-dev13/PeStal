using SymDsp;
using SymDsp.StdLib;

namespace StompboxSymDsp.Effects;

/// <summary>
/// An allpass vibrato (FaustStomp's vibrato.dsp: the phaser's swept allpasses, fully wet, sweeping around
/// 200 Hz). Fixed rather than copied: Depth 0 divided by zero (NaN output) and below 0.1 inverted the sweep, so
/// the spread is now at least 1 (no modulation at 0, unchanged from 0.2 up); FBack starts at 0, as feedback turns the
/// vibrato into a tremolo (8 dB at 0.5); feedback stops at 0.95; the stages
/// stay below Nyquist; FBack is smoothed.
/// </summary>
[DspEffectInfo(Name = "Vibrato", Description = "Pitch modulation effect", Category = "Modulation")]
[DspMeta(StompboxMeta.BackgroundColor, "#066800")]
public class Vibrato : DspEffect
{
    private const double CenterHz = 200;

    public override Signal Build(Signal input)
    {
        var speedHz = Param("Speed", defaultValue: 2, min: 0.1, max: 10, new()
        {
            Description = "Rate of the pitch modulation",
            Power = 2,
            Meta = { [StompboxMeta.CanSyncToHostBpm] = "rate" },
        });

        var depth = Param("Depth", defaultValue: 0.5, min: 0, max: 1, new()
        {
            Description = "Strength of the pitch modulation",
        });

        var feedback = Param("FBack", defaultValue: 0, min: 0, max: 0.95, new()
        {
            Description = "Amount of feedback applied",
            Advanced = true,
        });

        var ratio = Param("Ratio", defaultValue: 1.5, min: 1.1, max: 4, new()
        {
            Description = "Modulation frequency ratio",
            Power = 2.86,
            Advanced = true,
        });

        // From no sweep at 0; the usual ten times the depth from 0.2 up.
        Signal spread = DspMath.Max(depth * 10.0, 1.0 + (depth * 5.0));

        return AllpassSweep.Build(
            input,
            speedHz,
            CenterHz / spread,
            CenterHz * spread,
            ratio,
            feedback.SmoothControl());
    }
}
