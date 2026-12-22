namespace SymDsp.Tests;

/// <summary>
/// Output parameters report a value at the last sample of each Process call, the same in every backend. They
/// share the index space with input parameters, and setting one does nothing.
/// </summary>
public class OutputParamTests
{
    private const int BlockSize = 64;

    public static IEnumerable<object[]> Backends() => DspBackend.AvailableNames();

    [Theory]
    [MemberData(nameof(Backends))]
    public void OutputsHoldTheLastSamplesValues(string backend)
    {
        var input = TestSignals.Noise.Samples;

        // Setting an output parameter (Level) must be ignored.
        var effectCase = EffectCase.Create<OutputParamEffect>("OutputParam", [("gain", 0.25), ("Level", 5.0)]);

        var (output, outputs) = DspBackend.Get(backend).RunWithOutputParams(effectCase, input, BlockSize);

        Assert.Equal(input[^1] * 0.25f, output[^1]);
        Assert.Equal(input[^1], outputs["Last"], 7);
        Assert.Equal(0.25, outputs["Gain"], 12);

        // The follower, recomputed here: |x| rises with a 1 ms attack, falls with a 50 ms release.
        double sr = TestSignals.SampleRate;
        double att = Math.Exp(-1.0 / (0.001 * sr));
        double rel = Math.Exp(-1.0 / (0.05 * sr));
        double env = 0.0;

        foreach (float x in input)
        {
            double a = Math.Abs((double)x);
            env = a + ((a > env ? att : rel) * (env - a));
        }

        Assert.Equal(env, outputs["Level"], 6);
    }

    [Fact]
    public void JitOutputsStartAtMinAndIgnoreSets()
    {
        var jit = DspCompiler.CompileJit<OutputParamEffect>();

        Assert.Equal(["Last", "Level", "Gain"], jit.OutputParameterNames);
        Assert.Equal(-1.0, jit.GetParameter("Last"));

        jit.SetParameter("Last", 0.5);

        Assert.Equal(-1.0, jit.GetParameter("Last"));
        Assert.Throws<ArgumentException>(() => jit.GetParameter("Nope"));
    }

    [Fact]
    public void CppDescribesTheOutputs()
    {
        string cpp = DspCompiler.CompileCpp<OutputParamEffect>("Outputs");

        Assert.Contains("static constexpr int NumParameters = 5;", cpp);
        Assert.Contains("double Last = -1.0; // output [-1.0, 1.0], set by Process", cpp);
        Assert.Contains("{ \"gain\", 0.5, 0.0, 1.0, nullptr, nullptr, 0.0, 1.0, false, false, nullptr, 0 },", cpp);
        Assert.Contains("{ \"Gain\", 0.0, 0.0, 1.0, \"The gain parameter\", nullptr, 0.0, 2.0, false, true, nullptr, 0 },", cpp);
        Assert.Contains("double GetParameter(int index) const", cpp);
        Assert.DoesNotContain("case 1: Last =", cpp);
    }

    [Fact]
    public void NamesAreUnique()
    {
        Assert.Throws<ArgumentException>(() => DspCompiler.Build<OutputNamedLikeParamEffect>());
        Assert.Throws<ArgumentException>(() => DspCompiler.Build<ParamNamedLikeOutputEffect>());
    }

    private class OutputNamedLikeParamEffect : DspEffect
    {
        public override Signal Build(Signal input)
        {
            var gain = Param("gain", 0.5);

            OutputParam("gain", gain);

            return input;
        }
    }

    private class ParamNamedLikeOutputEffect : DspEffect
    {
        public override Signal Build(Signal input)
        {
            OutputParam("level", input);

            return input * Param("level", 0.5);
        }
    }
}
