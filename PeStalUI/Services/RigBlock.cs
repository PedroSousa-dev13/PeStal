namespace PeStalUI.Services;

/// <summary>What a rig block is: an effect, or a complete amp unit.</summary>
public enum RigBlockKind
{
    /// <summary>One effect plugin, in its own chain named after the plugin instance.</summary>
    Fx,

    /// <summary>
    /// One complete amp lane: the chain [PRE pedals…, NAM, AmpTone, Level, Cabinet, (MicSim), POST pedals…] —
    /// capture, tonestack, blend level, cabinet/IR, with pedals that belong to this amp only. Up to four amp
    /// lanes (slots A–D), always wired in one parallel group in the middle of the chain.
    /// </summary>
    Amp
}

/// <summary>
/// One block of the rig backbone. The engine's graph is built from the ordered block list
/// (<see cref="EngineService"/>): shared effects are named chains of their own (before the amps = shared PRE,
/// after them = shared POST); an amp lane is the role chain its position gives it (Split1 / Branch1… / Amp1).
/// The amp's unit instances and its lane pedals are kept here so the lane can be re-emitted whenever its
/// contents or its role chain change.
/// </summary>
public sealed class RigBlock
{
    public RigBlockKind Kind { get; }

    /// <summary>FX blocks only: the plugin instance id (which is also the chain name).</summary>
    public string? FxPluginId { get; }

    /// <summary>Amp blocks only: 1 = AMP A, 2 = AMP B, 3 = AMP C, 4 = AMP D.</summary>
    public int AmpSlot { get; set; }

    // Amp blocks only: the four instances of the amp unit, in chain order.
    public string? AmpNamId { get; set; }
    public string? AmpEqId { get; set; }
    public string? AmpLevelId { get; set; }
    public string? AmpCabId { get; set; }

    /// <summary>Amp blocks only: an optional MicSim instance between the cabinet and the lane's POST pedals.</summary>
    public string? AmpMicId { get; set; }

    /// <summary>Amp blocks only: pedals before the amp (after the shared input, before the NAM capture).</summary>
    public List<string> PreFx { get; } = new();

    /// <summary>Amp blocks only: pedals after the cabinet (summed with the other lanes, before the shared output).</summary>
    public List<string> PostFx { get; } = new();

    /// <summary>Amp blocks only: the engine chain currently holding the lane (null = needs SetChain).</summary>
    public string? AmpChainName { get; set; }

    /// <summary>Amp blocks only: what was last sent with SetChain (chain + plugin ids) — re-emit when it differs.</summary>
    public string? AmpLaneSignature { get; set; }

    RigBlock(RigBlockKind kind, string? fxPluginId = null)
    {
        Kind = kind;
        FxPluginId = fxPluginId;
    }

    public static RigBlock Fx(string pluginId) => new(RigBlockKind.Fx, pluginId);

    public static RigBlock Amp(int slot, string? namId, string? eqId, string? levelId, string? cabId) =>
        new(RigBlockKind.Amp)
        {
            AmpSlot = slot,
            AmpNamId = namId,
            AmpEqId = eqId,
            AmpLevelId = levelId,
            AmpCabId = cabId
        };

    /// <summary>The lane pedal list for a side: PRE (before the NAM) or POST (after the cabinet).</summary>
    public List<string> Lane(bool post) => post ? PostFx : PreFx;

    /// <summary>Every plugin instance the lane owns: unit pieces, mic and lane pedals.</summary>
    public IEnumerable<string> OwnedPluginIds()
    {
        foreach (string id in PreFx) yield return id;
        if (AmpNamId != null) yield return AmpNamId;
        if (AmpEqId != null) yield return AmpEqId;
        if (AmpLevelId != null) yield return AmpLevelId;
        if (AmpCabId != null) yield return AmpCabId;
        if (AmpMicId != null) yield return AmpMicId;
        foreach (string id in PostFx) yield return id;
    }

    public override string ToString() =>
        Kind == RigBlockKind.Fx ? "Fx " + FxPluginId : "Amp " + (char)('A' + Math.Clamp(AmpSlot, 1, EngineService.MaxAmps) - 1);
}
