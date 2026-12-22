namespace SymDsp.StdLib;

public static class Basics
{
    private static readonly double InvLn10 = 1.0 / Math.Log(10.0);
    private static readonly double DbToLn = Math.Log(10.0) / 20.0;

    public static Signal LinearToDb(this Signal linear) =>
        20.0 * DspMath.Log(DspMath.Max(DspMath.Abs(linear), 1e-12)) * InvLn10;

    public static Signal DbToLinear(this Signal db) =>
        DspMath.Exp(db * DbToLn);

    public static Signal DryWetMix(this Signal dry, Signal wet, Signal mix) =>
        (dry * (1.0 - mix)) + (wet * mix);

    /// <summary>The fractional part, x - floor(x), in [0, 1).</summary>
    public static Signal Fract(this Signal x) =>
        x - DspMath.Floor(x);
}