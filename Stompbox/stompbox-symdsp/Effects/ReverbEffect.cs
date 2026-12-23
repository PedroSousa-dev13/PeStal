using SymDsp;
using SymDsp.StdLib;

namespace StompboxSymDsp.Effects;

public abstract class ReverbEffect : DspEffect
{
    // Keep both filters out of the signal at their original, fully open settings.
    protected Signal ShapeTail(Signal tail)
    {
        var delay = Param("PreDelay", 0, 0, 200, new()
        {
            Description = "Gap before the first reflections", Format = "{0:0}ms", Power = 2,
        });
        var low = Param("LowCut", 20, 20, 500, new()
        {
            Description = "Cut bass from the tail. Minimum bypasses the filter",
            Format = "{0:0}Hz", Advanced = true, Power = 2,
        });
        var high = Param("HighCut", 20000, 1000, 20000, new()
        {
            Description = "Cut treble from the tail. Maximum bypasses the filter",
            Format = "{0:0}Hz", Advanced = true, Power = 2,
        });
        Signal delayed = tail.LinearDelay(delay.SmoothControlFromFirst() * (0.001 * DspGraph.SampleRate), 0.201);
        Signal hp = delayed.ButterworthHP2(low.SmoothControlFromFirst());
        Signal bass = delayed.DryWetMix(hp, DspMath.Select(low > 20.0, 1.0, 0.0).SmoothControlFromFirst());
        Signal lp = bass.ButterworthLP2(DspMath.Min(high.SmoothControlFromFirst(), 0.45 * DspGraph.SampleRate));
        return bass.DryWetMix(lp, DspMath.Select(high < 20000.0, 1.0, 0.0).SmoothControlFromFirst());
    }
}
