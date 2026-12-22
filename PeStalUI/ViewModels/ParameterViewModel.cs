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

    public ParameterViewModel(PluginParameter parameter) => Parameter = parameter;

    public string Name => Parameter.Name;
    public string Description => Parameter.Description;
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

    /// <summary>0..1 over the parameter's range (the engine's own taper, RangePower, included).</summary>
    public double NormalizedValue
    {
        get => Parameter.NormalizedValue;
        set
        {
            // The knob template is built for every parameter (hidden for the others) and its two-way binding
            // writes back whenever this notifies: only a real knob may drive the engine. A file parameter's
            // range is its file list, so a write-back would clamp the selection to a stale range.
            if (!IsKnob) return;

            if (IsOutput || !double.IsFinite(value)) return;
            Parameter.NormalizedValue = (float)Math.Clamp(value, 0d, 1d);
            lastNormalized = Parameter.NormalizedValue;
            lastDisplay = Parameter.DisplayValue;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayValue));
        }
    }

    public double DefaultNormalizedValue => Parameter.GetNormalizedValue(Parameter.DefaultValue);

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
        }

        string display = Parameter.DisplayValue;
        if (display != lastDisplay)
        {
            lastDisplay = display;
            OnPropertyChanged(nameof(DisplayValue));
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