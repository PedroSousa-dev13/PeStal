using System.IO;
using Stompbox;
using PeStalUI.Utilities;

namespace PeStalUI.ViewModels;

/// <summary>
/// One engine parameter, for the interface. The engine owns the value (it can change from MIDI or a preset
/// load), so this reads through to it. The 100 ms tick calls <see cref="RefreshValue"/> (cheap, change-only);
/// choice lists are rebuilt only by <see cref="RefreshChoices"/> on rescan / preset-load / chain-change.
/// </summary>
public class ParameterViewModel : ViewModelBase
{
    public PluginParameter Parameter { get; }

    readonly string? effect;
    public ParameterViewModel(PluginParameter parameter, string? effect = null)
    {
        Parameter = parameter;
        this.effect = effect;
        SyncCommand = new RelayCommand(choice => SetSync(choice as string));
    }

    // ---- tempo sync ----

    static readonly (string Label, int Beats, int Per)[] Divisions =
    {
        ("1/1", 4, 1), ("1/2", 2, 1), ("1/4.", 3, 2), ("1/4", 1, 1), ("1/8.", 3, 4), ("1/4T", 2, 3),
        ("1/8", 1, 2), ("1/16.", 3, 8), ("1/8T", 1, 3), ("1/16", 1, 4)
    };

    /// <summary>True for a time or a rate that can follow the tempo.</summary>
    public bool CanSync => Parameter.CanSyncToHostBPM;
    public bool IsSynced => Parameter.HostBPMSyncNumerator > 0 && Parameter.HostBPMSyncDenominator > 0;

    /// <summary>The note value the parameter follows, or a note while it runs free.</summary>
    public string SyncLabel => !IsSynced ? "♪" : Divisions.FirstOrDefault(d =>
        d.Beats == Parameter.HostBPMSyncNumerator && d.Per == Parameter.HostBPMSyncDenominator).Label
        ?? $"{Parameter.HostBPMSyncNumerator}/{Parameter.HostBPMSyncDenominator}";

    /// <summary>Follows a note value ("1/8."), or runs free again (anything else).</summary>
    public RelayCommand SyncCommand { get; }

    void SetSync(string? label)
    {
        var division = Divisions.FirstOrDefault(d => d.Label == label);
        Follow(division.Beats, division.Per);
    }

    /// <summary>Follows a part of the tempo in beats (3/4 is a dotted eighth), or runs free with 0.</summary>
    public void Follow(int beats, int per)
    {
        if (!CanSync) return;
        Parameter.HostBPMSyncNumerator = beats;
        Parameter.HostBPMSyncDenominator = per;
        Parameter.UpdateBPMSync?.Invoke();
        OnPropertyChanged(nameof(IsSynced));
        OnPropertyChanged(nameof(SyncLabel));
        RefreshValue();
    }

    // Display aliases stay separate from the names used in presets and MIDI mappings.
    public string PanelLabel => (effect, Name) switch
    {
        ("Reverb" or "Plate" or "Spring" or "Shimmer", "Time") => "Decay",
        ("AutoWah", "Level") or (_, "Blend") => "Mix",
        ("Phaser" or "Vibrato", "Ratio") => "Spread",
        ("Delay", "Mix") => "Echo Level",
        ("HighLow", "Low") or (_, "LowCut") => "Low Cut",
        ("HighLow", "High") or (_, "HighCut") => "High Cut",
        (_, "PreDelay") => "Pre-Delay",
        (_, "FBack") => "Feedback",
        (_, "FrqWidth") => "Width",
        (_, "Thresh") => "Threshold",
        ("NAMMulti", "Freq") => "Crossover",
        ("Delay", "Delay") => "Time",
        ("Delay", "Warm") => "Warmth",
        ("Delay", "HiLo") => "Filter Bias",
        ("NoiseGate", "Strength") => "Reduction",
        ("NoiseGate", "Soft") => "Soft Knee",
        ("Octave", "Sub") => "Octave Down",
        (_, "Makeup") => "Makeup Gain",
        (_, "Up") => "Octave Up",
        (_, "Reverse") => "Sweep down",
        _ => Name
    };

    public string? PedalReading
    {
        get
        {
            if (effect == null || !IsKnob) return null;
            float v = Parameter.Value;
            return (effect, Name) switch
            {
                ("Reverb" or "Plate" or "Spring" or "Shimmer", "Time") => $"{v:0.00} s",
                ("MicSim", "Mic A Angle" or "Mic B Angle") => $"{v * 60:0.#}°",
                ("MicSim", "Mic A Distance" or "Mic B Distance") => $"{(1 - v) * 100:0}%",
                ("MicSim", _) or ("NAM", "Quality") or ("AutoWah", "Level") or ("Compressor", "Blend")
                    or ("Cabinet" or "ConvoReverb", "Dry" or "Wet") or (_, "FBack") => $"{v * 100:0}%",
                ("Delay", "Mix") => Dial,
                ("ConvoReverb", "Decay") or (_, "Mix" or "Blend" or "Dry" or "Up" or "Sub") => $"{v:0}%",
                ("EQ-7" or "BEQ-7", _) => $"{v:0.#} dB",
                (_, "Delay" or "PreDelay" or "Attack" or "Release" or "Hold") or ("AutoWah", "Decay") => $"{v:0.#} ms",
                ("Flanger", "Manual") => $"{v:0.0} ms",
                ("HighLow", "Low") or (_, "LowCut") when v <= Parameter.MinValue => "Off",
                ("HighLow", "High") or (_, "HighCut") when v >= Parameter.MaxValue => "Off",
                ("HighLow", "Low" or "High") or (_, "LowCut" or "HighCut") or ("NAMMulti", "Freq") =>
                    v >= 1000 ? $"{v/1000:0.##} kHz" : $"{v:0} Hz",
                (_, "Rate" or "Speed") => $"{v:0.##} Hz",
                (_, "Gain" or "Volume" or "Thresh" or "Knee" or "Strength" or "Soft" or "Makeup") => $"{v:0.#} dB",
                (_, "Shift") => $"{Math.Round(v, MidpointRounding.AwayFromZero):0} st",
                (_, "Interval") => $"{v:0.#} st",
                (_, "Fine") => $"{v * 100:0} ct",
                ("Compressor", "Ratio") => $"{v:0.#}:1",
                // A pedal scale, whatever unit the engine stores: Hz on the Screamer's Tone, dB on a drive's Level.
                _ => Dial
            };
        }
    }

    string Dial => $"{NormalizedValue * 10:0.#}";

    public string Name => Parameter.Name;
    public string Description => (effect, Name) switch
    {
        ("Screamer", "Tone") => $"Dark to bright (0–10). Filter cutoff: {Parameter.Value:0} Hz (400–5000 Hz).",
        ("Delay", "Mix") => "Echo level added to the dry signal. Near 8.5 the first echo is as loud as the guitar.",
        ("Screamer" or "Distortion" or "Fuzz", "Level") => "Pedal volume: 0 is silent, 5 is near the guitar's own level, 10 is a strong boost.",
        ("AutoWah", "Sensitivity") => "How easily your picking opens the filter. Turn it up for a softer touch.",
        _ => Parameter.Description
    };
    public bool IsAdvanced => Parameter.IsAdvanced;
    public bool IsOutput => Parameter.IsOutput;

    public EParameterType ParameterType => Parameter.ParameterType;

    public bool IsKnob => ParameterType is EParameterType.Knob or EParameterType.VSlider;
    public bool IsBool => ParameterType is EParameterType.Bool or EParameterType.Power;
    public bool IsChoice => ParameterType is EParameterType.Enum or EParameterType.Int or EParameterType.File;

    // ---- change-only caches (the tick must not re-notify unchanged values) ----

    double lastNormalized = double.NaN;
    string? lastDisplay;
    bool lastBool;
    string? lastSelected;
    IReadOnlyList<string>? lastChoices;

    // ---- knob ----

    // MicSim stores proximity (+0..8 dB at 140 Hz), not a measured distance.
    // Flip only the UI mapping; the native preset and MIDI ranges stay unchanged.
    double MapDistance(double n) => effect == "MicSim" && Name is ("Mic A Distance" or "Mic B Distance") ? 1 - n : n;

    /// <summary>0..1 over the parameter's range (the engine's own taper, RangePower, included).</summary>
    public double NormalizedValue
    {
        get => MapDistance(Parameter.NormalizedValue);
        set
        {
            // The knob template is built for every parameter (hidden for the others) and its two-way binding
            // writes back whenever this notifies: only a real knob may drive the engine. A file parameter's
            // range is its file list, so a write-back would clamp the selection to a stale range.
            if (!IsKnob) return;

            if (IsOutput || !double.IsFinite(value)) return;

            // Turning the knob by hand leaves the tempo; the binding writing back what it was just given does not
            if (IsSynced)
            {
                if (Math.Abs(value - NormalizedValue) < 1e-3) return;
                SetSync(null);
            }

            Parameter.NormalizedValue = (float)MapDistance(Math.Clamp(value, 0d, 1d));
            lastNormalized = Parameter.NormalizedValue;
            lastDisplay = Parameter.DisplayValue;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Description));
            OnPropertyChanged(nameof(DisplayValue));
            OnPropertyChanged(nameof(PedalReading));
        }
    }

    public double DefaultNormalizedValue => MapDistance(Parameter.GetNormalizedValue(Parameter.DefaultValue));

    public string DisplayValue => Parameter.DisplayValue;

    // ---- bool ----

    public bool BoolValue
    {
        get => Parameter.Value > (Parameter.MinValue + Parameter.MaxValue) / 2f;
        set
        {
            // Same as NormalizedValue: the hidden switch of a non-bool parameter must not write back
            // (a file parameter would jump to the last file, or to -1 with a stale range).
            if (!IsBool) return;

            Parameter.Value = value ? Parameter.MaxValue : Parameter.MinValue;
            lastBool = BoolValue;
            OnPropertyChanged();
        }
    }

    // ---- enum / int / file ----

    /// <summary>The choices as the interface shows them (files by name).</summary>
    public IReadOnlyList<string> ChoiceValues { get; private set; } = Array.Empty<string>();

    // The amp combo displays a subset, while SelectedChoice still maps through the complete engine list.
    public IReadOnlyList<string> AmpChoices { get; private set; } = Array.Empty<string>();

    public string? SelectedChoice
    {
        get
        {
            if (ParameterType == EParameterType.Int && Parameter.IntValues is { Length: > 0 })
            {
                int valueIndex = Array.IndexOf(Parameter.IntValues, (int)Parameter.Value);
                return valueIndex >= 0 && valueIndex < ChoiceValues.Count ? ChoiceValues[valueIndex] : null;
            }

            int index = (int)Parameter.Value;
            return index >= 0 && index < ChoiceValues.Count ? ChoiceValues[index] : null;
        }
        set
        {
            if (value == null) return;

            int index = -1;

            for (int i = 0; i < ChoiceValues.Count; i++)
            {
                if (ChoiceValues[i] == value)
                {
                    index = i;
                    break;
                }
            }

            if (index >= 0)
            {
                if (ParameterType == EParameterType.Int && Parameter.IntValues is { Length: > 0 })
                    Parameter.Value = Parameter.IntValues[index];
                else
                    Parameter.Value = index;

                lastSelected = SelectedChoice;
                lastDisplay = Parameter.DisplayValue;
                OnPropertyChanged();
                OnPropertyChanged(nameof(DisplayValue));
            }
        }
    }

    /// <summary>
    /// Cheap value refresh for the 100 ms tick: reads the engine and notifies only what actually changed.
    /// Does NOT re-enumerate choice lists (that is <see cref="RefreshChoices"/>).
    /// </summary>
    public void RefreshValue()
    {
        double normalized = Parameter.NormalizedValue;
        if (!normalized.Equals(lastNormalized))
        {
            lastNormalized = normalized;
            OnPropertyChanged(nameof(NormalizedValue));
            OnPropertyChanged(nameof(Description));
            OnPropertyChanged(nameof(PedalReading));
        }

        string display = Parameter.DisplayValue;
        if (display != lastDisplay)
        {
            lastDisplay = display;
            OnPropertyChanged(nameof(DisplayValue));
            OnPropertyChanged(nameof(PedalReading));
        }

        bool boolValue = BoolValue;
        if (boolValue != lastBool)
        {
            lastBool = boolValue;
            OnPropertyChanged(nameof(BoolValue));
        }

        string? selected = SelectedChoice;
        if (selected != lastSelected)
        {
            lastSelected = selected;
            OnPropertyChanged(nameof(SelectedChoice));
        }
    }

    /// <summary>
    /// Rebuilds the choice list from the engine (after a rescan, preset load or chain change). Only notifies
    /// when the list really changed, so combo boxes keep their selection and write-back in step.
    /// </summary>
    public void RefreshChoices()
    {
        if (IsChoice)
            Parameter.UpdateEnumValues();

        // The engine derives a file parameter's maximum from its list (count - 1); a rescan changes it.
        // Keep the client copy in step so the normalized range and bool midpoint stay right.
        if (ParameterType == EParameterType.File)
            Parameter.MaxValue = Math.Max(Parameter.MinValue, (Parameter.EnumValues?.Length ?? 0) - 1);

        IReadOnlyList<string> choices = ParameterType switch
        {
            EParameterType.File => (Parameter.EnumValues ?? Array.Empty<string>()).Select(FileDisplayName).ToList(),
            EParameterType.Int => (Parameter.IntValues ?? Array.Empty<int>()).Select(v => v.ToString()).ToList(),
            _ => Parameter.EnumValues ?? Array.Empty<string>(),
        };

        bool changed = lastChoices == null || !choices.SequenceEqual(lastChoices);

        if (changed)
        {
            ChoiceValues = choices;
            lastChoices = choices;
            if (Name == "Model")
            {
                AmpChoices = choices.Where(v => !PeStalUI.Services.AssetImport.IsPedalModel(v)).ToArray();
                OnPropertyChanged(nameof(AmpChoices));
            }
            OnPropertyChanged(nameof(ChoiceValues));
        }

        RefreshValue();
    }

    /// <summary>Full refresh (choices + value) — used at construction and after explicit rescans.</summary>
    public void Refresh() => RefreshChoices();

    static string FileDisplayName(string path) =>
        string.IsNullOrEmpty(path) ? "" : Path.GetFileName(path);
}