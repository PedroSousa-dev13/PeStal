namespace SymDsp.Tests;

/// <summary>Constant tables (DspTable, StdLib TableLookup) and the first-order filters, against direct computation.</summary>
public class TableTests
{
    private const int BlockSize = 64;
    private const double Tolerance = 1e-5;

    private static readonly double[] Steps = [10.0, 20.0, 30.0, 40.0];

    public static IEnumerable<object[]> Backends() => DspBackend.AvailableNames();

    private static float[] Run(string backend, EffectCase effectCase, float[] input) =>
        DspBackend.Get(backend).Run(effectCase, input, BlockSize);

    [Theory]
    [MemberData(nameof(Backends))]
    public void ReadTruncatesAndClamps(string backend)
    {
        var x = TestSignals.Noise.Samples;

        var expected = x.Select(v => (float)Steps[(int)Math.Max(0.0, Math.Min(v * 8.0, 3.0))]).ToArray();

        var effectCase = EffectCase.Create<TableReadEffect>("TableRead");

        SignalAssert.Close(expected, Run(backend, effectCase, x), Tolerance, "TableRead");
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void LookupInterpolates(string backend)
    {
        var x = TestSignals.Noise.Samples;

        var expected = x.Select(v =>
        {
            double position = Math.Max(0.0, Math.Min((v + 0.5) * 5.0, 3.0));
            int whole = (int)Math.Floor(position);
            double next = Steps[Math.Min(whole + 1, 3)];

            return (float)(Steps[whole] + ((next - Steps[whole]) * (position - whole)));
        }).ToArray();

        var effectCase = EffectCase.Create<TableLookupEffect>("TableLookup");

        SignalAssert.Close(expected, Run(backend, effectCase, x), Tolerance, "TableLookup");
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void ReadAtBlockRate(string backend)
    {
        var x = TestSignals.Noise.Samples;

        var effectCase = EffectCase.Create<BlockRateTableEffect>("BlockRateTable", [("index", 1.7)]);

        SignalAssert.Close(x.Select(v => v * 20.0f).ToArray(), Run(backend, effectCase, x), Tolerance, "BlockRateTable");
    }

    [Fact]
    public void CppDeclaresTheTable()
    {
        string code = DspCompiler.CompileCpp<TableReadEffect>("TableRead");

        Assert.Contains("static constexpr double stepsTable[4]", code);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void ButterworthLP1IsTheBilinearFirstOrder(string backend)
    {
        var x = TestSignals.Noise.Samples;

        double k = Math.Tan(Math.PI * 1000.0 / TestSignals.SampleRate);
        double b = k / (1.0 + k);
        double a1 = (k - 1.0) / (k + 1.0);

        var expected = new float[x.Length];
        double xPrev = 0.0, yPrev = 0.0;

        for (int n = 0; n < x.Length; n++)
        {
            double y = (b * (x[n] + xPrev)) - (a1 * yPrev);

            xPrev = x[n];
            yPrev = y;
            expected[n] = (float)y;
        }

        var effectCase = EffectCase.Create<ButterworthLP1Effect>("ButterworthLP1");

        SignalAssert.Close(expected, Run(backend, effectCase, x), Tolerance, "ButterworthLP1");
    }
}
