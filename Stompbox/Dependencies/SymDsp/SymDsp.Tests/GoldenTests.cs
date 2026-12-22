namespace SymDsp.Tests;

/// <summary>
/// Freezes the current JIT output so refactors can be checked against it. Regenerate with
/// SYMDSP_UPDATE_GOLDEN=1 only when a change in output is intended, and review the diff.
/// </summary>
public class GoldenTests
{
    private const int BlockSize = 64;
    private const double Tolerance = 1e-5;

    [Theory]
    [MemberData(nameof(EffectCases.Data), MemberType = typeof(EffectCases))]
    public void JitMatchesGolden(string caseName, string signalName)
    {
        var effectCase = EffectCases.Get(caseName);
        var signal = TestSignals.Get(signalName);

        var actual = DspBackend.Jit.Run(effectCase, signal.Samples, BlockSize);

        if (GoldenStore.UpdateMode)
        {
            GoldenStore.Save(caseName, signalName, actual);
            return;
        }

        var expected = GoldenStore.TryLoad(caseName, signalName);

        Assert.True(
            expected is not null,
            $"No golden at {GoldenStore.PathFor(caseName, signalName)}. Run the tests with SYMDSP_UPDATE_GOLDEN=1 to create it.");

        SignalAssert.Close(expected!, actual, Tolerance, $"{caseName}/{signalName} vs golden");
    }
}
