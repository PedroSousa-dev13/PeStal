using SymDsp.Examples;

namespace SymDsp.Tests;

/// <summary>
/// One effect plus the parameter values it's tested with. All compilation goes through the public
/// DspCompiler API, so when the pipeline changes only this class needs to follow it.
/// </summary>
public class EffectCase
{
    private readonly Func<DspPrecision, JitDspInstance> _compileJit;
    private readonly Func<string, DspPrecision, string> _compileCpp;
    private readonly Func<IReadOnlyList<string>> _parameterOrder;

    private EffectCase(
        string name,
        IReadOnlyList<(string Name, double Value)> parameters,
        IReadOnlyList<TestSignal> signals,
        double floatTolerance,
        Func<DspPrecision, JitDspInstance> compileJit,
        Func<string, DspPrecision, string> compileCpp,
        Func<IReadOnlyList<string>> parameterOrder)
    {
        Name = name;
        Parameters = parameters;
        Signals = signals;
        FloatTolerance = floatTolerance;

        _compileJit = compileJit;
        _compileCpp = compileCpp;
        _parameterOrder = parameterOrder;
    }

    public string Name { get; }

    /// <summary>Parameter values set before processing. Parameters not listed keep their defaults.</summary>
    public IReadOnlyList<(string Name, double Value)> Parameters { get; }

    public IReadOnlyList<TestSignal> Signals { get; }

    /// <summary>How far float output may be from the double golden.</summary>
    public double FloatTolerance { get; }

    public JitDspInstance CompileJit(DspPrecision precision = DspPrecision.Double) => _compileJit(precision);

    public string CompileCpp(string className, DspPrecision precision = DspPrecision.Double) =>
        _compileCpp(className, precision);

    /// <summary>Parameter names in the index order used by the generated C++ SetParameter(int, double).</summary>
    public IReadOnlyList<string> ParameterOrder() => _parameterOrder();

    public override string ToString() => Name;

    public static EffectCase Create<TEffect>(
        string name,
        (string Name, double Value)[]? parameters = null,
        IReadOnlyList<TestSignal>? signals = null,
        double floatTolerance = 1e-4)
        where TEffect : DspEffectBase, new()
    {
        return new EffectCase(
            name,
            parameters ?? [],
            signals ?? [TestSignals.Impulse, TestSignals.Step, TestSignals.Noise],
            floatTolerance,
            precision => DspCompiler.CompileJit<TEffect>(precision),
            (className, precision) => DspCompiler.CompileCpp<TEffect>(className, precision),
            () => DspCompiler.Build<TEffect>().Parameters.Select(p => p.Name).ToList());
    }
}

public static class EffectCases
{
    public static readonly IReadOnlyList<EffectCase> All =
    [
        EffectCase.Create<PassthroughEffect>("Passthrough"),
        EffectCase.Create<PrevPrevEffect>("PrevPrev"),

        EffectCase.Create<OnePoleLowpassEffect>("OnePoleLowpass", [("cutoff", 2500.0)]),
        EffectCase.Create<SaturatingOnePoleEffect>("SaturatingOnePole", [("cutoff", 2500.0), ("drive", 3.0)]),
        EffectCase.Create<ButterworthLP2Effect>("ButterworthLP2", [("cutoff", 2500.0)]),
        EffectCase.Create<ButterworthHP2Effect>("ButterworthHP2", [("cutoff", 2500.0)]),
        EffectCase.Create<AllpassLR4Effect>("AllpassLR4", [("cutoff", 2500.0)]),
        EffectCase.Create<Crossover2SumEffect>("Crossover2Sum", [("cutoff", 2500.0)]),
        EffectCase.Create<Crossover4SumEffect>("Crossover4Sum"),

        EffectCase.Create<AmpFollowerEffect>("AmpFollower", signals: TestSignals.All),
        EffectCase.Create<SimpleGateEffect>("SimpleGate", [("threshold", -30.0)], TestSignals.All),
        EffectCase.Create<GateMonoEffect>("GateMono", [("threshold", -30.0)], TestSignals.All),

        EffectCase.Create<MultibandNoiseGate>("MultibandNoiseGate", [("threshold", -30.0)], TestSignals.All),
        EffectCase.Create<ModulatedSaturatingFilter>("ModulatedSaturatingFilter", [("lfoRate", 5.0)]),

        // A float LFO phase drifts from double, which moves the delay time a little, and white noise turns
        // that into an output difference of about 5e-4 (-67 dB).
        EffectCase.Create<Chorus>("Chorus", [("rate", 3.0)], floatTolerance: 1e-3),
        EffectCase.Create<AnalogDelay>("AnalogDelay", [("timeMS", 5.0), ("feedback", 0.7)]),

        EffectCase.Create<DelayTapsEffect>("DelayTaps"),
        EffectCase.Create<EchoEffect>("Echo", [("time", 0.002), ("feedback", 0.6)]),
        EffectCase.Create<ModulatedDelayEffect>("ModulatedDelay"),
    ];

    public static EffectCase Get(string name) => All.Single(c => c.Name == name);

    /// <summary>Every (case, signal) pair.</summary>
    public static IEnumerable<object[]> Data() =>
        All.SelectMany(c => c.Signals.Select(s => new object[] { c.Name, s.Name }));
}
