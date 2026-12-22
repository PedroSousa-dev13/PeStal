namespace SymDsp.Tests;

/// <summary>
/// Backends must not drift apart. Every case is run through each backend and compared with the JIT.
/// </summary>
public class CrossBackendTests
{
    private const int BlockSize = 64;

    // Both backends compute in double; differences come from libm vs. .NET math in the last bits.
    private const double Tolerance = 1e-5;

    [CppTheory]
    [MemberData(nameof(EffectCases.Data), MemberType = typeof(EffectCases))]
    public void CppMatchesJit(string caseName, string signalName)
    {
        var effectCase = EffectCases.Get(caseName);
        var signal = TestSignals.Get(signalName);

        var jit = DspBackend.Jit.Run(effectCase, signal.Samples, BlockSize);
        var cpp = DspBackend.Cpp.Run(effectCase, signal.Samples, BlockSize);

        SignalAssert.Close(jit, cpp, Tolerance, $"{caseName}/{signalName}: cpp vs jit");
    }
}

/// <summary>
/// State must carry across Process calls: any block size has to give the same output as one big block.
/// Uses the most stateful cases (many states, feedback, block-rate coefficients, a delay line).
/// </summary>
public class BlockSizeTests
{
    public static IEnumerable<object[]> Data() =>
        from backend in DspBackend.Available()
        from caseName in new[] { "MultibandNoiseGate", "ModulatedSaturatingFilter", "Echo" }
        select new object[] { backend.Name, caseName };

    [Theory]
    [MemberData(nameof(Data))]
    public void OutputDoesNotDependOnBlockSize(string backendName, string caseName)
    {
        var backend = DspBackend.Get(backendName);
        var effectCase = EffectCases.Get(caseName);
        var input = TestSignals.Noise.Samples;

        var whole = backend.Run(effectCase, input, input.Length);

        foreach (int blockSize in new[] { 1, 7, 64 })
        {
            var blocked = backend.Run(effectCase, input, blockSize);

            SignalAssert.Close(whole, blocked, 0.0, $"{caseName} on {backendName}, block size {blockSize}");
        }
    }
}
