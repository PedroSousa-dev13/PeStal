namespace PeStalUI.Services;

/// <summary>The four places an effect can live in the rig: shared input (before every lane), shared output
/// (after the summed mix), or one side of a specific amp lane.</summary>
public enum FxZone
{
    SharedPre,
    SharedPost,
    LanePre,
    LanePost
}

/// <summary>
/// Where an effect sits (or should land): the zone, the amp slot for lane zones (0 for shared zones) and the
/// position inside that zone's list. Shared indexes count only the effects of the shared segment (0 = first
/// effect of the shared PRE, or the first effect of the shared POST).
/// </summary>
public readonly record struct FxTarget(FxZone Zone, int Slot, int Index)
{
    public bool IsLane => Zone is FxZone.LanePre or FxZone.LanePost;
    public bool IsPost => Zone is FxZone.SharedPost or FxZone.LanePost;

    public static FxTarget SharedPre(int index) => new(FxZone.SharedPre, 0, index);
    public static FxTarget SharedPost(int index) => new(FxZone.SharedPost, 0, index);
    public static FxTarget LanePre(int slot, int index) => new(FxZone.LanePre, slot, index);
    public static FxTarget LanePost(int slot, int index) => new(FxZone.LanePost, slot, index);
}
