namespace SymDsp.StdLib;

public static class Analyzers
{
    public static Signal AmpFollowerAR(this Signal input, Signal attackSec, Signal releaseSec)
    {
        Signal envIn = DspMath.Abs(input);
        Signal attCoeff = DspMath.Exp(-1.0 / (attackSec * DspGraph.SampleRate));
        Signal relCoeff = DspMath.Exp(-1.0 / (releaseSec * DspGraph.SampleRate));

        return envIn.Feedback((x, prevEnv) =>
        {
            Signal coeff = DspMath.Select(x > prevEnv, attCoeff, relCoeff);
            return x + coeff * (prevEnv - x);
        });
    }
}