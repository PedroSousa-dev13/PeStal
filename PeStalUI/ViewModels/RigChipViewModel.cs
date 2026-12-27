using Stompbox;
using PeStalUI.Services;
using PeStalUI.Utilities;

namespace PeStalUI.ViewModels;

/// <summary>Where a chip sits in the rig: shared input, one side of an amp lane, the amp itself, or shared
/// output. The signal strip uses it for layout, drop targets and move limits.</summary>
public enum RigChipStage
{
    SharedPre,
    LanePre,
    Amp,
    LanePost,
    SharedPost
}

/// <summary>
/// One block of the rig as a chip in the signal strip: a shared effect, an amp lane's pedal, or an amp.
/// Effects move with ‹ › or drag (inside their own zone, or across zones through the engine's MoveFxTo);
/// amps are fixed in the middle of the chain — they never move, and only disappear while a second amp exists.
/// </summary>
public class RigChipViewModel : ViewModelBase
{
    public RigBlock Block { get; }
    public MainViewModel Owner { get; }
    public EngineService Engine => Owner.Engine;

    /// <summary>The chip's position in the strip's item list (chips are rebuilt on every change).</summary>
    public int Index { get; }

    /// <summary>Amp slot for lane pedals and amps (1 = AMP A…), 0 for shared effects.</summary>
    public int LaneSlot { get; init; }

    /// <summary>Which part of the rig the chip belongs to.</summary>
    public RigChipStage Stage { get; init; }

    /// <summary>Position inside its own zone list (shared PRE, shared POST, a lane's PRE or POST).</summary>
    public int LaneIndex { get; init; }

    /// <summary>How many chips its zone holds (amps: 1).</summary>
    public int ZoneSize { get; init; } = 1;

    public RigChipViewModel(RigBlock block, MainViewModel owner, int index)
    {
        Block = block;
        Owner = owner;
        Index = index;
    }

    public AmpUnitViewModel? Unit { get; private set; }

    public void AttachUnit(AmpUnitViewModel? unit)
    {
        Unit = unit;
        OnPropertyChanged(nameof(Unit));
    }

    public bool IsFx => Block.Kind == RigBlockKind.Fx;
    public bool IsAmp => Block.Kind == RigBlockKind.Amp;
    public bool IsStructural => !IsFx;

    /// <summary>True for a pedal that belongs to one amp lane (PRE or POST).</summary>
    public bool IsLaneFx => IsFx && Stage is RigChipStage.LanePre or RigChipStage.LanePost;

    /// <summary>True for a shared pedal before or after the amp group.</summary>
    public bool IsSharedFx => IsFx && !IsLaneFx;

    /// <summary>Caption under the tile title in the signal chain.</summary>
    public string KindLabel => IsFx
        ? (Enabled == true ? (fxCard?.IsCapturePedal == true ? fxCard.PedalFamily.ToUpperInvariant() : "EFFECT") : "BYPASSED")
        : Engine.AmpCount >= 2 ? "PARALLEL" : "AMPLIFIER";

    /// <summary>Amps are fixed in the middle of the chain; effects move inside their own zone with ‹ ›.</summary>
    public bool CanMoveLeft => IsFx && LaneIndex > 0;
    public bool CanMoveRight => IsFx && LaneIndex < ZoneSize - 1;
    bool? lastEnabled;
    PluginCardViewModel? fxCard;
    string? lastTitle, lastFamily;

    public void RefreshBypass()
    {
        if (!IsFx) return;
        string title = Title;
        if (lastTitle != title)
        {
            lastTitle = title;
            OnPropertyChanged(nameof(Title));
        }
        if (lastFamily != fxCard?.PedalFamily)
        {
            lastFamily = fxCard?.PedalFamily;
            OnPropertyChanged(nameof(BackgroundColor));
            OnPropertyChanged(nameof(PedalFamily));
            OnPropertyChanged(nameof(KindLabel));
        }
        if (lastEnabled == Enabled) return;
        lastEnabled = Enabled;
        OnPropertyChanged(nameof(Enabled));
        OnPropertyChanged(nameof(KindLabel));
    }

    bool isSelected;

    /// <summary>True for the tile the current page is editing (lit border on the chain).</summary>
    public bool IsSelected
    {
        get => isSelected;
        set => Set(ref isSelected, value);
    }

    /// <summary>Effects are always removable; an amp only while there are two (the last amp stays).</summary>
    public bool CanRemove => IsFx || (IsAmp && Engine.AmpCount >= 2);

    PluginCardViewModel? Effect => fxCard ??= Owner.FxCards.FirstOrDefault(c => c.Id == Block.FxPluginId);
    public string? PedalFamily => IsFx ? Effect?.PedalFamily : null;

    /// <summary>What the chip shows: the effect's name, or the amp's role (AMP / AMP A / AMP B).</summary>
    public string Title
    {
        get
        {
            if (IsAmp)
            {
                if (Engine.AmpCount < 2) return "AMP";
                return "AMP " + (char)('A' + Math.Clamp(Block.AmpSlot, 1, EngineService.MaxAmps) - 1);
            }

            return Effect?.PedalTitle ?? Engine.Client.PluginFactory.GetPlugin(Block.FxPluginId ?? "")?.Name ?? Block.FxPluginId ?? "?";
        }
    }

    /// <summary>Where this effect lives, in words: "SHARED INPUT", "AMP B · PRE", "SHARED OUTPUT"…</summary>
    public string LocationLabel => Stage switch
    {
        RigChipStage.SharedPre => "SHARED INPUT",
        RigChipStage.SharedPost => "SHARED OUTPUT",
        RigChipStage.LanePre => "AMP " + SlotLetter + " · PRE",
        RigChipStage.LanePost => "AMP " + SlotLetter + " · POST",
        _ => "AMPLIFIER"
    };

    string SlotLetter => ((char)('A' + Math.Clamp(LaneSlot, 1, EngineService.MaxAmps) - 1)).ToString();

    /// <summary>Where the effect sits right now (effects only; null for amps).</summary>
    public FxTarget? Target => !IsFx ? null : Stage switch
    {
        RigChipStage.SharedPre => FxTarget.SharedPre(LaneIndex),
        RigChipStage.SharedPost => FxTarget.SharedPost(LaneIndex),
        RigChipStage.LanePre => FxTarget.LanePre(LaneSlot, LaneIndex),
        RigChipStage.LanePost => FxTarget.LanePost(LaneSlot, LaneIndex),
        _ => null
    };

    /// <summary>The dot's colour: the effect's own, or PeStal's red for amp blocks.</summary>
    public string BackgroundColor
    {
        get
        {
            if (!IsFx) return "#FF3942";

            IAudioPlugin? plugin = Engine.Client.PluginFactory.GetPlugin(Block.FxPluginId ?? "");
            return Effect?.SkinColor ?? plugin?.BackgroundColor ?? "#FF3942";
        }
    }

    /// <summary>The bypass LED (effects only; null hides it).</summary>
    public bool? Enabled
    {
        get
        {
            if (!IsFx) return null;

            IAudioPlugin? plugin = Engine.Client.PluginFactory.GetPlugin(Block.FxPluginId ?? "");
            return plugin?.Enabled;
        }
        set
        {
            if (value == null || !IsFx) return;

            IAudioPlugin? plugin = Engine.Client.PluginFactory.GetPlugin(Block.FxPluginId ?? "");
            if (plugin != null)
            {
                plugin.Enabled = value.Value;
                lastEnabled = null;
                RefreshBypass();
            }
        }
    }
}
