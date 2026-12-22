using SymDsp.StdLib;

namespace SymDsp.Tests;

// Small effects that wrap single StdLib blocks, so each block can be tested on its own.

public class PassthroughEffect : DspEffect
{
    public override Signal Build(Signal input) => input;
}

public class PrevPrevEffect : DspEffect
{
    public override Signal Build(Signal input) => input.Prev().Prev();
}

public class OnePoleLowpassEffect : DspEffect
{
    public override Signal Build(Signal input) => input.OnePoleLowpass(Param("cutoff", 1000.0, 20.0, 20000.0));
}

public class SaturatingOnePoleEffect : DspEffect
{
    public override Signal Build(Signal input) =>
        input.SaturatingOnePole(Param("cutoff", 1000.0, 20.0, 20000.0), Param("drive", 1.0, 0.1, 10.0));
}

public class ButterworthLP2Effect : DspEffect
{
    public override Signal Build(Signal input) => input.ButterworthLP2(Param("cutoff", 1000.0, 20.0, 20000.0));
}

public class ButterworthHP2Effect : DspEffect
{
    public override Signal Build(Signal input) => input.ButterworthHP2(Param("cutoff", 1000.0, 20.0, 20000.0));
}

public class AllpassLR4Effect : DspEffect
{
    public override Signal Build(Signal input) => input.AllpassLR4(Param("cutoff", 1000.0, 20.0, 20000.0));
}

public class Crossover2SumEffect : DspEffect
{
    public override Signal Build(Signal input)
    {
        var (low, high) = input.Crossover2LR4(Param("cutoff", 1000.0, 20.0, 20000.0));

        return low + high;
    }
}

public class Crossover4SumEffect : DspEffect
{
    public override Signal Build(Signal input)
    {
        var bands = input.Crossover4LR4(
            Param("f1", 200.0, 20.0, 20000.0),
            Param("f2", 1500.0, 20.0, 20000.0),
            Param("f3", 6000.0, 20.0, 20000.0));

        return bands.Aggregate((a, b) => a + b);
    }
}

public class AmpFollowerEffect : DspEffect
{
    public override Signal Build(Signal input) =>
        input.AmpFollowerAR(Param("attack", 0.005, 0.0001, 1.0), Param("release", 0.08, 0.001, 2.0));
}

public class SimpleGateEffect : DspEffect
{
    public override Signal Build(Signal input) =>
        input.SimpleGate(
            Param("threshold", -40.0, -90.0, 0.0),
            Param("attack", 0.005, 0.0001, 1.0),
            Param("release", 0.08, 0.001, 2.0),
            Param("softness", 6.0, 0.1, 24.0),
            Param("strength", 24.0, 0.0, 60.0));
}

public class GateMonoEffect : DspEffect
{
    public override Signal Build(Signal input) =>
        input.GateMono(
            Param("threshold", -40.0, -90.0, 0.0),
            Param("attack", 0.001, 0.0001, 1.0),
            Param("hold", 0.01, 0.0, 1.0),
            Param("release", 0.05, 0.001, 2.0));
}

/// <summary>Three taps of one signal: a constant, a parameter, and the current sample.</summary>
public class DelayTapsEffect : DspEffect
{
    public override Signal Build(Signal input) =>
        input.Delay(3) + (0.5 * input.Delay(Param("time", 10.0, 0.0, 100.0), maxSeconds: 0.01)) + (0.25 * input.Delay(0));
}

/// <summary>Feedback through a delay, plus a tap of the loop's output, which reads the same buffer.</summary>
public class EchoEffect : DspEffect
{
    public override Signal Build(Signal input)
    {
        var feedback = Param("feedback", 0.5, 0.0, 0.95);

        var echo = input.DelayFeedback(
            Param("time", 0.25, 0.001, 1.0) * SampleRate,
            (x, delayed) => x + (delayed * feedback),
            maxSeconds: 1.0);

        return echo + (0.5 * echo.Delay(48));
    }
}

/// <summary>A per-sample fractional length. It follows the input, so float and double stay close.</summary>
public class ModulatedDelayEffect : DspEffect
{
    public override Signal Build(Signal input) => input.LinearDelay(8.0 + (6.0 * input), maxSeconds: 0.001);
}

/// <summary>A length parameter that can go far past maxSeconds (0.25 s, 12000 samples at 48 kHz).</summary>
public class ClampedDelayEffect : DspEffect
{
    public override Signal Build(Signal input) => input.Delay(Param("samples", 10.0, 0.0, 100000.0), maxSeconds: 0.25);
}

/// <summary>A 2-way LR4 crossover with both bands as outputs: low, then high.</summary>
public class Crossover2SplitEffect : DspMultiOutputEffect
{
    public override Signal[] Build(Signal input)
    {
        var (low, high) = input.Crossover2LR4(Param("cutoff", 1000.0, 20.0, 20000.0));

        return [low, high];
    }
}

public class Crossover2LowEffect : DspEffect
{
    public override Signal Build(Signal input) => input.Crossover2LR4(Param("cutoff", 1000.0, 20.0, 20000.0)).Low;
}

public class Crossover2HighEffect : DspEffect
{
    public override Signal Build(Signal input) => input.Crossover2LR4(Param("cutoff", 1000.0, 20.0, 20000.0)).High;
}

/// <summary>
/// Output parameters: the input's last value, a follower's level (state and block-rate coefficients) and a
/// block-rate value, declared between and after input parameters so they share the index space.
/// </summary>
public class OutputParamEffect : DspEffect
{
    public override Signal Build(Signal input)
    {
        var gain = Param("gain", 0.5, 0.0, 1.0);

        OutputParam("Last", input, -1.0, 1.0);
        OutputParam("Level", input.AmpFollowerAR(0.001, 0.05));

        var offset = Param("offset", 0.0, -1.0, 1.0);

        OutputParam("Gain", gain, 0.0, 1.0, new() { Description = "The gain parameter", Power = 2.0 });

        return (input * gain) + offset;
    }
}

/// <summary>
/// A modulated, interpolated feedback delay (a flanger's core): y = x + 0.7·y(n - L), L = 20 + 12·sin(2π·phase)
/// samples, phase a 3 Hz Phasor. The output also taps y 30 samples back from outside the loop.
/// </summary>
public class ModulatedLoopEffect : DspEffect
{
    public override Signal Build(Signal input)
    {
        Signal length = 20.0 + (12.0 * DspMath.Sin(((Signal)3.0).Phasor() * (2.0 * Math.PI)));

        var y = input.DelayLoop((x, loop) => x + (0.7 * loop.LinearDelay(length, maxSeconds: 0.01)));

        return y + (0.5 * y.Delay(30));
    }
}

/// <summary>The Echo effect, written with DelayLoop (the Echo case runs it at y = x + 0.6·y(n - 96)).</summary>
public class EchoLoopEffect : DspEffect
{
    public override Signal Build(Signal input)
    {
        var feedback = Param("feedback", 0.5, 0.0, 0.95);
        var time = Param("time", 0.25, 0.001, 1.0);

        var echo = input.DelayLoop((x, loop) => x + (loop.Delay(time * SampleRate, maxSeconds: 1.0) * feedback));

        return echo + (0.5 * echo.Delay(48));
    }
}

/// <summary>Taps the loop's output 0 samples back, which the loop raises to 1: y = x + 0.5·y(n - 1).</summary>
public class ZeroTapLoopEffect : DspEffect
{
    public override Signal Build(Signal input) =>
        input.DelayLoop((x, loop) => x + (0.5 * loop.Delay(0)));
}

/// <summary>Uses the loop's output without a delay, which can't be compiled.</summary>
public class UndelayedLoopEffect : DspEffect
{
    public override Signal Build(Signal input) =>
        input.DelayLoop((x, loop) => x + (0.5 * loop));
}

/// <summary>AllpassDelay at a length gliding between 14 and 26 samples (a 3 Hz sine).</summary>
public class GlidingAllpassDelayEffect : DspEffect
{
    public override Signal Build(Signal input)
    {
        Signal length = 20.0 + (6.0 * DspMath.Sin(((Signal)3.0).Phasor() * (2.0 * Math.PI)));

        return input.AllpassDelay(length, maxSeconds: 0.001);
    }
}

/// <summary>AllpassDelay at a whole length, which should be a plain delay.</summary>
public class WholeAllpassDelayEffect : DspEffect
{
    public override Signal Build(Signal input) => input.AllpassDelay(12.0, maxSeconds: 0.001);
}

public class WholeDelayEffect : DspEffect
{
    public override Signal Build(Signal input) => input.Delay(12.0);
}

/// <summary>A Freeverb comb into a Freeverb allpass, at fractional lengths.</summary>
public class FreeverbStagesEffect : DspEffect
{
    public override Signal Build(Signal input) =>
        input.FreeverbComb(30.4, 0.8, 0.3, maxSeconds: 0.001).FreeverbAllpass(11.7, 0.5, maxSeconds: 0.001);
}

/// <summary>The value parameter through SmoothControlFromFirst.</summary>
public class SmoothFromFirstEffect : DspEffect
{
    public override Signal Build(Signal input) => Param("value", 0.7, 0.0, 1.0).SmoothControlFromFirst();
}

/// <summary>StdLib's Freeverb, fully wet.</summary>
public class FreeverbEffect : DspEffect
{
    public override Signal Build(Signal input)
    {
        var room = Param("room", 1.0, 0.5, 1.5);
        var decay = Param("decay", 0.3, 0.1, 10.0);
        var damping = Param("damping", 20000.0, 1000.0, 20000.0);

        return input.Freeverb(room, decay, damping, maxRoomScale: 1.5);
    }
}

/// <summary>FreeverbStagesEffect with whole-sample taps.</summary>
public class WholeSampleFreeverbStagesEffect : DspEffect
{
    public override Signal Build(Signal input) =>
        input.FreeverbComb(30.0, 0.8, 0.3, maxSeconds: 0.001, interpolate: false)
            .FreeverbAllpass(11.0, 0.5, maxSeconds: 0.001, interpolate: false);
}

/// <summary>StdLib's FixedRoomFreeverb at 1.2 × Freeverb's tunings, fully wet.</summary>
public class FixedRoomFreeverbEffect : DspEffect
{
    public override Signal Build(Signal input)
    {
        var damping = Param("damping", 20000.0, 1000.0, 20000.0);

        return input.FixedRoomFreeverb(1.2, 0.3, damping);
    }
}

/// <summary>StdLib's Plate, fully wet.</summary>
public class PlateEffect : DspEffect
{
    public override Signal Build(Signal input) =>
        input.Plate(Param("decay", 2.0, 0.1, 10.0), Param("damping", 20000.0, 1000.0, 20000.0));
}

/// <summary>StdLib's ShimmerPlate at 10 s, shifting by `semitones` with a 50 ms window.</summary>
public class ShimmerPlateEffect : DspEffect
{
    public override Signal Build(Signal input)
    {
        var shimmer = Param("shimmer", 1.0, 0.0, 1.0);
        var semitones = Param("semitones", 12.0, -12.0, 12.0);

        return input.ShimmerPlate(10.0, 20000.0, shimmer, line => line.PitchShift(semitones, 0.05));
    }
}

/// <summary>StdLib's PitchShift with a 20 ms window.</summary>
public class PitchShiftEffect : DspEffect
{
    public override Signal Build(Signal input) => input.PitchShift(Param("semitones", 12.0, -24.0, 24.0), 0.02);
}

/// <summary>A shimmer-style loop: the input plus half the loop's output an octave up, written back to the loop.
/// The shifter reads the loop's own line.</summary>
public class PitchShiftLoopEffect : DspEffect
{
    public override Signal Build(Signal input) =>
        input.DelayLoop((x, loop) => x + (0.5 * loop.PitchShift(12.0, 0.02)));
}

/// <summary>A four-entry table read at the input × 8 (beyond both ends for the noise signal).</summary>
public class TableReadEffect : DspEffect
{
    public static readonly DspTable Table = new("steps", [10.0, 20.0, 30.0, 40.0]);

    public override Signal Build(Signal input) => Table.Read(input * 8.0);
}

/// <summary>The same table interpolated at (input + 0.5) × 5, from 0 to past the last entry.</summary>
public class TableLookupEffect : DspEffect
{
    public override Signal Build(Signal input) => TableReadEffect.Table.TableLookup((input + 0.5) * 5.0);
}

/// <summary>A table read at a block-rate index (a parameter), scaling the input.</summary>
public class BlockRateTableEffect : DspEffect
{
    public override Signal Build(Signal input) => input * TableReadEffect.Table.Read(Param("index", 2.0, 0.0, 3.0));
}

public class ButterworthLP1Effect : DspEffect
{
    public override Signal Build(Signal input) => input.ButterworthLP1(1000.0);
}
