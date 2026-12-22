namespace SymDsp.Tests;

/// <summary>
/// The float precisions: each backend must stay close to the double goldens, and the backends must agree
/// with each other (MathF vs. Math, conversions, literals are where they could drift apart).
/// </summary>
public class PrecisionTests
{
    private const int BlockSize = 64;

    // The C++ build's float math functions (sinf, expf, logf, tanf) come from the platform's C library, which can
    // differ from the JIT's in the last bit; feedback and envelopes carry that into the output. The JIT and MSVC
    // (Windows), and GCC 15 with glibc 2.43, agreed exactly; GCC 13 with glibc 2.39 (Linux x64 and arm64) and
    // Apple Clang (macOS) were up to 2.7e-5 apart, so 1e-5 failed there. 1e-4 still catches a wrong type or literal.
    // TODO: revisit before an official release: confirm the cause (the C library is likely, not proven), and
    // whether a tighter check is wanted where the math libraries agree.
    private const double CrossBackendTolerance = 1e-4;

    public static IEnumerable<object[]> Data() =>
        from effectCase in EffectCases.All
        from precision in new[] { DspPrecision.Float, DspPrecision.FloatSampleDoubleBlock }
        select new object[] { effectCase.Name, precision };

    [Theory]
    [MemberData(nameof(Data))]
    public void FloatPrecisionStaysCloseToDouble(string caseName, DspPrecision precision)
    {
        var effectCase = EffectCases.Get(caseName);
        var signal = TestSignals.Noise;

        var golden = GoldenStore.TryLoad(caseName, signal.Name)
            ?? throw new InvalidOperationException($"No golden for {caseName}/{signal.Name}.");

        var jit = DspBackend.Jit.Run(effectCase, signal.Samples, BlockSize, precision);

        SignalAssert.Close(golden, jit, effectCase.FloatTolerance, $"{caseName}/{precision}: jit vs double golden");

        if (CppToolchain.Instance is null)
            return;

        var cpp = DspBackend.Cpp.Run(effectCase, signal.Samples, BlockSize, precision);

        SignalAssert.Close(jit, cpp, CrossBackendTolerance, $"{caseName}/{precision}: cpp vs jit");
    }
}
