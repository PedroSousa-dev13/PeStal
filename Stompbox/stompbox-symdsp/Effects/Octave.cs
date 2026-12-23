using SymDsp;
using SymDsp.StdLib;

namespace StompboxSymDsp.Effects;

/// <summary>
/// An octave-down pedal: the input is shifted one octave down by a delay-line pitch shifter (StdLib's
/// PitchShift: two tape-head taps sweeping a window) and mixed under the dry signal — the octave-fuzz and
/// bass-line voice the library had no pedal for.
/// - Sub is the octave voice's level (0..100), Dry the direct signal's (0..100).
/// - Tone lowpasses the octave voice, 400 Hz to 4 kHz exponentially: lower is rounder and tracks cleaner.
/// The shifter's window is fixed at 40 ms: long enough to splice rarely, short enough not to smear attacks.
/// </summary>
[DspEffectInfo(Name = "Octave", Description = "Octave-down voice under the dry signal", Category = "Modulation")]
[DspMeta(StompboxMeta.BackgroundColor, "#6a4b9c")]
[DspMeta(StompboxMeta.ForegroundColor, "#ffffff")]
public class Octave : DspEffect
{
    private const double WindowSeconds = 0.04;

    public override Signal Build(Signal input)
    {
        var sub = Param("Sub", defaultValue: 70, min: 0, max: 100, new()
        {
            Description = "Level of the octave-down voice",
            Format = "{0:0}",
            Step = 1,
        });

        var dry = Param("Dry", defaultValue: 100, min: 0, max: 100, new()
        {
            Description = "Level of the direct signal",
            Format = "{0:0}",
            Step = 1,
        });

        var tone = Param("Tone", defaultValue: 0.5, min: 0, max: 1, new()
        {
            Description = "Brightness of the octave voice",
            Format = "{0:0.00}",
        });

        // 400 Hz .. 4 kHz, exponentially: the octave voice stays round, so the shifter's artefacts stay low.
        Signal toneHz = 400.0 * DspMath.Exp(tone.SmoothControlFromFirst() * Math.Log(10.0));
        Signal voice = input.PitchShift(-12.0, WindowSeconds).ButterworthLP2(toneHz);

        Signal wet = (sub * 0.01).SmoothControlFromFirst();
        Signal direct = (dry * 0.01).SmoothControlFromFirst();

        var up = Param("Up", 0, 0, 100, new() { Description = "Level of the octave-up voice" });
        Signal upper = input.ButterworthLP2(9000.0).PitchShift(12.0, WindowSeconds);
        return (direct * input) + (wet * voice) + ((up * 0.01).SmoothControlFromFirst() * upper);
    }
}
