namespace SymDsp.Tests;

/// <summary>
/// Runs an effect case over an input signal in blocks, the way a host would.
/// New backends (e.g. Roslyn) get a subclass here, and every test picks them up.
/// </summary>
public abstract class DspBackend
{
    public abstract string Name { get; }

    /// <summary>
    /// Returns the effect's output; an effect with several outputs gives them one after another, each as long as
    /// the input (see SplitOutputs).
    /// </summary>
    public abstract float[] Run(
        EffectCase effectCase,
        float[] input,
        int blockSize,
        DspPrecision precision = DspPrecision.Double);

    /// <summary>Like Run, and also returns each output parameter's value after the last block, by name.</summary>
    public abstract (float[] Output, IReadOnlyDictionary<string, double> OutputParams) RunWithOutputParams(
        EffectCase effectCase,
        float[] input,
        int blockSize,
        DspPrecision precision = DspPrecision.Double);

    public override string ToString() => Name;

    public static readonly DspBackend Jit = new JitBackend();
    public static readonly DspBackend Cpp = new CppBackend();

    /// <summary>Backends usable on this machine. C++ is left out when no compiler is found.</summary>
    public static IEnumerable<DspBackend> Available()
    {
        yield return Jit;

        if (CppToolchain.Instance is not null)
            yield return Cpp;
    }

    public static DspBackend Get(string name) => Available().Single(b => b.Name == name);

    /// <summary>Splits Run's result for a multi-output effect into its outputs.</summary>
    public static float[][] SplitOutputs(float[] output, int inputLength) =>
        output.Chunk(inputLength).ToArray();

    public static IEnumerable<object[]> AvailableNames() => Available().Select(b => new object[] { b.Name });
}

public class JitBackend : DspBackend
{
    public override string Name => "jit";

    public override float[] Run(EffectCase effectCase, float[] input, int blockSize, DspPrecision precision) =>
        RunWithOutputParams(effectCase, input, blockSize, precision).Output;

    public override (float[] Output, IReadOnlyDictionary<string, double> OutputParams) RunWithOutputParams(
        EffectCase effectCase,
        float[] input,
        int blockSize,
        DspPrecision precision)
    {
        var jit = effectCase.CompileJit(precision);
        jit.Prepare(TestSignals.SampleRate);

        foreach (var (name, value) in effectCase.Parameters)
            jit.SetParameter(name, value);

        int numOutputs = jit.NumOutputs;
        var output = new float[input.Length * numOutputs];
        var inBlock = new float[blockSize];
        var outBlocks = Enumerable.Range(0, numOutputs).Select(_ => new float[blockSize]).ToArray();

        for (int start = 0; start < input.Length; start += blockSize)
        {
            int count = Math.Min(blockSize, input.Length - start);

            Array.Copy(input, start, inBlock, 0, count);

            if (numOutputs == 1)
                jit.Process(inBlock, outBlocks[0], count);
            else
                jit.Process(inBlock, outBlocks, count);

            for (int k = 0; k < numOutputs; k++)
                Array.Copy(outBlocks[k], 0, output, k * input.Length + start, count);
        }

        var outputParams = jit.OutputParameterNames.ToDictionary(name => name, jit.GetParameter);

        return (output, outputParams);
    }
}

public class CppBackend : DspBackend
{
    public override string Name => "cpp";

    public override float[] Run(EffectCase effectCase, float[] input, int blockSize, DspPrecision precision) =>
        RunWithOutputParams(effectCase, input, blockSize, precision).Output;

    public override (float[] Output, IReadOnlyDictionary<string, double> OutputParams) RunWithOutputParams(
        EffectCase effectCase,
        float[] input,
        int blockSize,
        DspPrecision precision)
    {
        var toolchain = CppToolchain.Instance
            ?? throw new InvalidOperationException("No C++ toolchain available.");

        string exePath = toolchain.GetDriver(effectCase, precision);

        var order = effectCase.ParameterOrder();
        var parameterArgs = effectCase.Parameters.Select(p =>
        {
            int index = IndexOf(order, p.Name, effectCase.Name);
            return FormattableString.Invariant($"{index}={p.Value:R}");
        });

        var (output, outputParams) =
            toolchain.RunDriverWithOutputParams(exePath, input, blockSize, TestSignals.SampleRate, parameterArgs);

        var byName = outputParams.ToDictionary(p => order[p.Key], p => p.Value);

        return (output, byName);
    }

    private static int IndexOf(IReadOnlyList<string> order, string name, string caseName)
    {
        for (int i = 0; i < order.Count; i++)
        {
            if (order[i] == name)
                return i;
        }

        throw new InvalidOperationException($"Case '{caseName}' sets unknown parameter '{name}'.");
    }
}
