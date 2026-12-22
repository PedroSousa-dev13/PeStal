using System.Collections.ObjectModel;
using PeStalUI.Utilities;

namespace PeStalUI.ViewModels;

/// <summary>
/// One complete amp lane in the rig — capture (NAM), tone controls, level and cabinet — as one entry in the
/// amp selector and one set of cards in the editor, plus the pedals that belong to this lane only: PRE (before
/// the capture) and POST (after the cabinet). Slots are A, B, C, D in rig order.
/// </summary>
public class AmpUnitViewModel : ViewModelBase
{
    public AmpUnitViewModel(int slot, PluginCardViewModel? ampCard, PluginCardViewModel? toneCard,
        PluginCardViewModel? cabCard, ParameterViewModel? level, IEnumerable<PluginCardViewModel>? prePedals = null,
        IEnumerable<PluginCardViewModel>? postPedals = null, PluginCardViewModel? micCard = null)
    {
        Slot = slot;
        AmpCard = ampCard;
        ToneCard = toneCard;
        CabCard = cabCard;
        Level = level;
        MicCard = micCard;

        if (prePedals != null)
            foreach (PluginCardViewModel card in prePedals) PrePedals.Add(card);

        if (postPedals != null)
            foreach (PluginCardViewModel card in postPedals) PostPedals.Add(card);
    }

    public int Slot { get; }

    /// <summary>Slot letter: A, B, C…</summary>
    public string Letter => ((char)('A' + Math.Clamp(Slot, 1, 26) - 1)).ToString();

    /// <summary>Selector caption: AMP A, AMP B, AMP C…</summary>
    public string Label => "AMP " + Letter;

    public PluginCardViewModel? AmpCard { get; }
    public PluginCardViewModel? ToneCard { get; }
    public PluginCardViewModel? CabCard { get; }
    public ParameterViewModel? Level { get; }

    /// <summary>The lane's own microphone simulator (after the cabinet), or null when the lane has none.</summary>
    public PluginCardViewModel? MicCard { get; }
    public bool HasMic => MicCard != null;

    /// <summary>Pedals before the capture, in signal order — they affect this amp only.</summary>
    public ObservableCollection<PluginCardViewModel> PrePedals { get; } = new();

    /// <summary>Pedals after the cabinet, in signal order — they affect this amp only.</summary>
    public ObservableCollection<PluginCardViewModel> PostPedals { get; } = new();

    public bool HasPrePedals => PrePedals.Count > 0;
    public bool HasPostPedals => PostPedals.Count > 0;
    public bool NoPrePedals => PrePedals.Count == 0;
    public bool NoPostPedals => PostPedals.Count == 0;

    /// <summary>Library destination keys of this lane's two sides (for the AMP page "+ Pedal" buttons).</summary>
    public string PreDestinationKey => $"lane-{Slot}-pre";
    public string PostDestinationKey => $"lane-{Slot}-post";

    /// <summary>True while that side of the lane has room for another pedal (G1: MaxLaneFx per side).</summary>
    public bool CanAddPre => PrePedals.Count < Services.EngineService.MaxLaneFx;
    public bool CanAddPost => PostPedals.Count < Services.EngineService.MaxLaneFx;

    public ParameterViewModel? Gain => AmpCard?.AmpControls.FirstOrDefault(p => p.Name == "Gain");
    public ParameterViewModel? Master => AmpCard?.AmpControls.FirstOrDefault(p => p.Name == "Volume");
    public ParameterViewModel? Bass => ToneCard?.ToneControls.FirstOrDefault(p => p.Name == "Bass");
    public ParameterViewModel? Middle => ToneCard?.ToneControls.FirstOrDefault(p => p.Name == "Middle");
    public ParameterViewModel? Treble => ToneCard?.ToneControls.FirstOrDefault(p => p.Name == "Treble");
    public ParameterViewModel? Presence => ToneCard?.ToneControls.FirstOrDefault(p => p.Name == "Presence");

    public bool HasAmp => AmpCard != null;
    public bool HasTone => ToneCard != null;
    public bool HasCab => CabCard != null;
    public bool HasLevel => Level != null;

    public string Name => AmpCard?.Name ?? "No amp";
    public string BackgroundColor => AmpCard?.BackgroundColor ?? "#FF3942";

    string captureName = "";

    public string CaptureName
    {
        get => captureName;
        set
        {
            if (Set(ref captureName, value ?? ""))
                OnPropertyChanged(nameof(HasCapture));
        }
    }

    public bool HasCapture => captureName.Length > 0;

    string irName = "";

    public string IrName
    {
        get => irName;
        set
        {
            if (Set(ref irName, value ?? ""))
                OnPropertyChanged(nameof(HasIr));
        }
    }

    public bool HasIr => irName.Length > 0;

    string levelLabel = "LEVEL";

    /// <summary>"LEVEL" for a single amp, "BLEND A" / "BLEND B"… while several amps are mixed.</summary>
    public string LevelLabel
    {
        get => levelLabel;
        set => Set(ref levelLabel, value);
    }

    bool isSelected;

    public bool IsSelected
    {
        get => isSelected;
        set => Set(ref isSelected, value);
    }
}
