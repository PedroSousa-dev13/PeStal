namespace SymDsp.Tests;

/// <summary>
/// A DspMultiOutputEffect computes several outputs in one pass. Each must be what a single-output effect with
/// the same expression gives, in every backend.
/// </summary>
public class MultiOutputTests
{
    private const int BlockSize = 64;

    private static readonly (string Name, double Value)[] Cutoff = [("cutoff", 1500.0)];

    public static IEnumerable<object[]> Backends() => DspBackend.AvailableNames();

    [Theory]
    [MemberData(nameof(Backends))]
    public void OutputsMatchSingleOutputEffects(string backend)
    {
        var input = TestSignals.Noise.Samples;
        var run = DspBackend.Get(backend);

        var split = EffectCase.Create<Crossover2SplitEffect>("Crossover2Split", Cutoff);
        var low = EffectCase.Create<Crossover2LowEffect>("Crossover2Low", Cutoff);
        var high = EffectCase.Create<Crossover2HighEffect>("Crossover2High", Cutoff);

        var outputs = DspBackend.SplitOutputs(run.Run(split, input, BlockSize), input.Length);

        Assert.Equal(2, outputs.Length);

        // The same arithmetic in the same order, so the same bits.
        Assert.Equal(run.Run(low, input, BlockSize), outputs[0]);
        Assert.Equal(run.Run(high, input, BlockSize), outputs[1]);
    }

    [Fact]
    public void JitChecksTheOutputCount()
    {
        var jit = DspCompiler.CompileJit<Crossover2SplitEffect>();

        Assert.Equal(2, jit.NumOutputs);
        Assert.Throws<InvalidOperationException>(() => jit.Process(new float[4], new float[4], 4));
        Assert.Throws<ArgumentException>(() => jit.Process(new float[4], [new float[4]], 4));
    }

    [Fact]
    public void CppDeclaresTheOutputs()
    {
        string multi = DspCompiler.CompileCpp<Crossover2SplitEffect>("Split");
        string single = DspCompiler.CompileCpp<Crossover2LowEffect>("Low");

        Assert.Contains("static constexpr int NumOutputs = 2;", multi);
        Assert.Contains("void Process(const float* in, float* const* out, int numSamples)", multi);

        Assert.Contains("static constexpr int NumOutputs = 1;", single);
        Assert.Contains("void Process(const float* in, float* out, int numSamples)", single);
    }
}
