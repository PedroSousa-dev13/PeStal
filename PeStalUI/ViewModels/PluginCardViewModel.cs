using System.Collections.ObjectModel;
using Stompbox;
using PeStalUI.Services;
using PeStalUI.Utilities;

namespace PeStalUI.ViewModels;

/// <summary>
/// One plugin as a card in the interface: a header (name, category colour, bypass LED) and its parameters,
/// generated from the engine's schema — the same card serves the amp, the cab, the EQ and every effect.
/// </summary>
public class PluginCardViewModel : ViewModelBase
{
    public IAudioPlugin Plugin { get; }
    public EngineService Engine { get; }

    /// <summary>What kind of card this is (the section it belongs to): "Amp", "Tonestack", "Cabinet", "Fx".</summary>
    public string Role { get; }

    readonly ParameterViewModel? modelParam;
    readonly ParameterViewModel? impulseParam;
    bool? lastEnabled;
    string? lastCaptureName;
    string? lastIrName;

    public PluginCardViewModel(IAudioPlugin plugin, EngineService engine, string role)
    {
        Plugin = plugin;
        Engine = engine;
        Role = role;

        foreach (PluginParameter parameter in plugin.Parameters)
        {
            if (parameter.IsOutput) continue; // outputs (the tuner's pitch, meters) get their own displays later

            ParameterViewModel viewModel = new(parameter, role is "Fx" or "MicSim" or "Cabinet" ? plugin.Name : null);
            viewModel.Refresh();

            if (parameter.IsAdvanced)
                AdvancedParameters.Add(viewModel);
            else
                BasicParameters.Add(viewModel);

            if (parameter.ParameterType == EParameterType.File)
            {
                if (parameter.Name == "Model") modelParam = viewModel;
                else if (parameter.Name == "Impulse") impulseParam = viewModel;
            }
        }

        if (impulseParam != null)
            impulseParam.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(ParameterViewModel.ChoiceValues)) return;
                OnPropertyChanged(nameof(HasImpulses));
            };
        lastEnabled = Plugin.Enabled;
        lastCaptureName = modelParam?.SelectedChoice;
        if (IsCapturePedal) ResolveSkin(lastCaptureName);
        lastIrName = impulseParam?.SelectedChoice;

        if (role == "MicSim")
        {
            MicAType = FindParameter("Mic A");
            MicAPosition = FindParameter("Mic A Position");
            MicAAngle = FindParameter("Mic A Angle");
            MicADistance = FindParameter("Mic A Distance");
            MicAPhase = FindParameter("Mic A Phase");

            MicBType = FindParameter("Mic B");
            MicBPosition = FindParameter("Mic B Position");
            MicBAngle = FindParameter("Mic B Angle");
            MicBDistance = FindParameter("Mic B Distance");
            MicBPhase = FindParameter("Mic B Phase");

            MicBlend = FindParameter("Mic Blend");
        }
    }

    /// <summary>A parameter by name (the MicSim speaker pad binds to these directly).</summary>
    ParameterViewModel? FindParameter(string name) =>
        BasicParameters.Concat(AdvancedParameters).FirstOrDefault(p => p.Name == name);

    // ---- MicSim: the placement parameters by name, for the CAB page's speaker pad ----

    public ParameterViewModel? MicAType { get; }
    public ParameterViewModel? MicAPosition { get; }
    public ParameterViewModel? MicAAngle { get; }
    public ParameterViewModel? MicADistance { get; }
    public ParameterViewModel? MicAPhase { get; }
    public ParameterViewModel? MicBType { get; }
    public ParameterViewModel? MicBPosition { get; }
    public ParameterViewModel? MicBAngle { get; }
    public ParameterViewModel? MicBDistance { get; }
    public ParameterViewModel? MicBPhase { get; }
    public ParameterViewModel? MicBlend { get; }

    /// <summary>The selected NAM capture's display name (the File parameter "Model"), or null when absent.</summary>
    public string? CaptureName => modelParam?.SelectedChoice;

    /// <summary>The selected cabinet IR's display name (the File parameter "Impulse"), or null when absent.</summary>
    public string? IrName => impulseParam?.SelectedChoice;

    public string Name => Plugin.Name;
    public bool IsGraphicPedal => Name is "EQ-7" or "BEQ-7";

    /// <summary>True for the convolution reverb: its "Impulse" is a reverb IR (imported as one, B2).</summary>
    public bool IsConvoReverb => Name == "ConvoReverb";
    public ParameterViewModel? Model => modelParam;
    public ParameterViewModel? Impulse => impulseParam;
    public bool HasImpulses => impulseParam?.ChoiceValues.Count > 0;
    public IReadOnlyList<ParameterViewModel> ToneControls => BasicParameters.Concat(AdvancedParameters).ToList();
    public IReadOnlyList<ParameterViewModel> CabControls =>
        BasicParameters.Concat(AdvancedParameters).Where(p => p != impulseParam).ToList();
    public IReadOnlyList<ParameterViewModel> AmpControls =>
        BasicParameters.Where(p => p != modelParam).ToList();
    public string PowerLabel => Plugin.Enabled ? "Enabled" : "Bypassed";
    public string Id => Plugin.ID;
    string detectedSkin = "Capture";
    string lastSkin = "Auto";
    public IReadOnlyList<string> SkinChoices => PedalProfile.Choices;
    public bool HasPedalCapture => IsCapturePedal && !string.IsNullOrEmpty(CaptureName);
    public string SkinChoice
    {
        get => IsCapturePedal && CaptureName is { Length: > 0 } stem &&
            UiSettings.Instance.PedalSkins.TryGetValue(stem, out var skin) && SkinChoices.Contains(skin) ? skin : "Auto";
        set
        {
            if (!HasPedalCapture || !SkinChoices.Contains(value) || value == SkinChoice) return;
            var settings = UiSettings.Instance;
            if (value == "Auto") settings.PedalSkins.Remove(CaptureName!);
            else settings.PedalSkins[CaptureName!] = value;
            settings.Save();
            NotifySkin();
        }
    }
    public string PedalFamily => !IsCapturePedal ? Name : SkinChoice == "Auto" ? detectedSkin : SkinChoice;
    public string SkinColor => PedalProfile.Color(PedalFamily);
    public string SkinLabel => IsCapturePedal ? $"{PedalFamily} · {Name}" : PedalFamily;
    public string FaceplateTitle => PedalFamily.ToUpperInvariant();
    public double FaceplateWidth => IsGraphicPedal ? 620 : IsCapturePedal || IsConvoReverb ? 576 : BasicParameters.Count switch
    {
        1 or 2 => 320,
        3 => 414,
        _ => 516
    };

    async Task ReadMetadata(string stem, string folder)
    {
        var family = await Task.Run(() => PedalProfile.Read(folder, stem));
        if (lastCaptureName != stem || family == detectedSkin) return;
        detectedSkin = family;
        NotifySkin();
    }

    void ResolveSkin(string? stem)
    {
        detectedSkin = PedalProfile.Detect(stem ?? "");
        NotifySkin();
        if (!string.IsNullOrEmpty(stem)) _ = ReadMetadata(stem, CaptureLibrary.EngineFolder(Engine));
    }

    void NotifySkin()
    {
        lastSkin = SkinChoice;
        OnPropertyChanged(nameof(HasPedalCapture));
        OnPropertyChanged(nameof(SkinChoice));
        OnPropertyChanged(nameof(PedalFamily));
        OnPropertyChanged(nameof(SkinLabel));
        OnPropertyChanged(nameof(SkinColor));
        OnPropertyChanged(nameof(FaceplateTitle));
    }

    public bool IsCapturePedal => Role == "Fx" && Name is "NAM" or "NAMMulti";
    public string Category => IsCapturePedal ? "Pedal" : Plugin.Category;
    public string PedalTitle => IsCapturePedal && CaptureName is { Length: > 0 } model
        ? (AssetImport.IsPedalModel(model) ? model[AssetImport.PedalPrefix.Length..] : model)
        : IsConvoReverb && IrName is { Length: > 0 } ir ? "Reverb " + ir : Name;

    /// <summary>Hide the category caption when it just repeats the name (e.g. Delay · Delay).</summary>
    public bool ShowCategory => !string.IsNullOrWhiteSpace(Category)
        && !string.Equals(Category, Name, StringComparison.OrdinalIgnoreCase);
    public string BackgroundColor => Plugin.BackgroundColor;
    public string ForegroundColor => Plugin.ForegroundColor;

    public ObservableCollection<ParameterViewModel> BasicParameters { get; } = new();
    public ObservableCollection<ParameterViewModel> AdvancedParameters { get; } = new();

    public bool HasAdvanced => AdvancedParameters.Count > 0;

    /// <summary>An amp capture's processing quality.</summary>
    public ParameterViewModel? Quality => FindParameter("Quality");
    public bool HasQuality => Quality != null;

    /// <summary>The bypass LED (nullable: the toggle's IsChecked is).</summary>
    public bool? Enabled
    {
        get => Plugin.Enabled;
        set
        {
            if (value == null) return;

            Plugin.Enabled = value.Value;
            lastEnabled = Plugin.Enabled;
            OnPropertyChanged(nameof(Enabled));
            OnPropertyChanged(nameof(PowerLabel));
        }
    }

    /// <summary>Cheap value refresh for the 100 ms tick (no choice-list rebuild).</summary>
    public void RefreshValues()
    {
        foreach (ParameterViewModel parameter in BasicParameters)
            parameter.RefreshValue();

        foreach (ParameterViewModel parameter in AdvancedParameters)
            parameter.RefreshValue();

        bool? enabled = Plugin.Enabled;
        if (enabled != lastEnabled)
        {
            lastEnabled = enabled;
            OnPropertyChanged(nameof(Enabled));
            OnPropertyChanged(nameof(PowerLabel));
        }

        string? capture = CaptureName;
        if (capture != lastCaptureName)
        {
            lastCaptureName = capture;
            if (IsCapturePedal) ResolveSkin(capture);
            OnPropertyChanged(nameof(CaptureName));
            OnPropertyChanged(nameof(PedalTitle));
        }

        if (IsCapturePedal && lastSkin != SkinChoice) NotifySkin();

        string? ir = IrName;
        if (ir != lastIrName)
        {
            lastIrName = ir;
            OnPropertyChanged(nameof(IrName));
            OnPropertyChanged(nameof(PedalTitle));
        }
    }

    /// <summary>Rebuilds choice lists (after a rescan / preset load / chain change), then refreshes values.</summary>
    public void RefreshChoices()
    {
        foreach (ParameterViewModel parameter in BasicParameters)
            parameter.RefreshChoices();

        foreach (ParameterViewModel parameter in AdvancedParameters)
            parameter.RefreshChoices();
    }

    public void RescanFiles()
    {
        foreach (PluginParameter parameter in Plugin.Parameters)
        {
            if (parameter.ParameterType == EParameterType.File && !string.IsNullOrEmpty(parameter.FilePath))
                Engine.RescanFiles(parameter.FilePath!);
        }

        RefreshChoices();
    }
}