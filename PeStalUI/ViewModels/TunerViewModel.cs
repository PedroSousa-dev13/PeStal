using PeStalUI.Utilities;

namespace PeStalUI.ViewModels;

/// <summary>One string of the chosen tuning: click it to lock the tuner to it, click again to go back to Auto.</summary>
public sealed class TunerString : ViewModelBase
{
    bool isTarget, isTuned, isLocked;

    public TunerString(int midi, string name, RelayCommand select) => (Midi, Name, SelectCommand) = (midi, name, select);

    public int Midi { get; }
    public string Name { get; }
    public RelayCommand SelectCommand { get; }

    /// <summary>The string the readout is showing.</summary>
    public bool IsTarget { get => isTarget; set => Set(ref isTarget, value); }

    /// <summary>It stayed in tune the last time it was played.</summary>
    public bool IsTuned { get => isTuned; set => Set(ref isTuned, value); }
    public bool IsLocked { get => isLocked; set => Set(ref isLocked, value); }
}

/// <summary>
/// The tuner's state: nearest note or string, cents offset and pitch history, fed by the engine's Pitch output
/// (50 detections/second) on every frame. All smoothing is in seconds, so it feels the same at any refresh rate.
/// </summary>
public class TunerViewModel : ViewModelBase
{
    static readonly string[] NoteNames = { "C", "C#", "D", "Eb", "E", "F", "F#", "G", "Ab", "A", "Bb", "B" };

    static readonly (string Name, int[] Notes)[] targets =
    {
        ("Chromatic", []),
        ("E Standard", [40,45,50,55,59,64]),
        ("Drop D", [38,45,50,55,59,64]),
        ("Eb Standard", [39,44,49,54,58,63]),
        ("Drop C#", [37,44,49,54,58,63]),
        ("D Standard", [38,43,48,53,57,62]),
        ("Drop C", [36,43,48,53,57,62]),
        ("C# Standard", [37,42,47,52,56,61]),
        ("Drop B", [35,42,47,52,56,61]),
        ("C Standard", [36,41,46,51,55,60]),
        ("Drop A", [33,40,45,50,54,59]),
        ("Open G", [38,43,50,55,59,62]),
        ("Open D", [38,45,50,54,57,62]),
        ("DADGAD", [38,45,50,55,57,62])
    };
    public string[] Tunings { get; } = targets.Select(t => t.Name).ToArray();
    int tuningIndex;
    public int TuningIndex
    {
        get => tuningIndex;
        set
        {
            if (value < 0 || value >= targets.Length || !Set(ref tuningIndex, value)) return;
            BuildStrings();
            Reset();
        }
    }

    TunerString[] strings = [];

    /// <summary>The chosen tuning's strings, low to high. Empty in Chromatic.</summary>
    public TunerString[] Strings { get => strings; private set { if (Set(ref strings, value)) OnPropertyChanged(nameof(HasStrings)); } }
    public bool HasStrings => strings.Length > 0;
    public bool IsAuto => strings.All(s => !s.IsLocked);
    public RelayCommand AutoCommand { get; }

    public TunerViewModel() => AutoCommand = new RelayCommand(() => Lock(null));

    void BuildStrings()
    {
        Strings = targets[tuningIndex].Notes.Select(midi =>
        {
            TunerString? item = null;
            return item = new TunerString(midi, NoteNames[midi % 12] + (midi / 12 - 1), new RelayCommand(() => Lock(item)));
        }).ToArray();
        OnPropertyChanged(nameof(IsAuto));
    }

    void Lock(TunerString? item)
    {
        bool release = item == null || item.IsLocked;
        foreach (TunerString each in strings) each.IsLocked = !release && each == item;
        OnPropertyChanged(nameof(IsAuto));
        ClearReading();
        ClearHistory();
    }

    const int LowestMidi = 23;   // B0
    const int HighestMidi = 105; // A6
    const double InTuneWindow = 3;    // cents
    const double LeaveTuneWindow = 4; // a little wider, so a note on the edge does not flicker
    const double NoteHysteresis = 0.6; // semitones: a note between two keeps the current one
    const double HoldTime = 1.5;      // seconds the last reading stays on screen, dimmed
    const double TextInterval = 0.1;  // seconds between number changes, so they can be read
    const double TunedTime = 0.4;     // seconds in (or out of) tune before a string's mark changes
    const double StrobeInterval = 0.05;
    const int StrobeLength = 101;     // five seconds

    readonly Queue<double> strobe = new();

    string noteName = "—";
    int octave;
    string frequencyText = "";
    string centsText = "";
    double cents;
    bool inTune;
    bool hasSignal;
    bool isHolding;
    double smoothedCents;
    int currentMidi;
    double silence, textAge, strobeAge, settled;
    IReadOnlyList<double> strobeHistory = Array.Empty<double>();

    public string NoteName { get => noteName; private set => Set(ref noteName, value); }
    public int Octave { get => octave; private set => Set(ref octave, value); }
    public string FrequencyText { get => frequencyText; private set => Set(ref frequencyText, value); }
    public string CentsText { get => centsText; private set => Set(ref centsText, value); }

    /// <summary>The smoothed cents offset, clamped to the needle's −50…+50 scale.</summary>
    public double Cents { get => cents; private set => Set(ref cents, value); }

    public bool InTune { get => inTune; private set => Set(ref inTune, value); }
    public bool HasSignal { get => hasSignal; private set => Set(ref hasSignal, value); }

    /// <summary>The note just faded out: its reading stays on screen for a moment.</summary>
    public bool IsHolding { get => isHolding; private set => Set(ref isHolding, value); }

    /// <summary>The last pitches as semitone offsets from the target note (NaN = a silent gap).</summary>
    public IReadOnlyList<double> StrobeHistory { get => strobeHistory; private set => Set(ref strobeHistory, value); }

    /// <summary>Clears the display when the tab opens or the tuning changes (the detector starts fresh).</summary>
    public void Reset()
    {
        foreach (TunerString item in strings) item.IsTuned = false;
        ClearHistory();
        ClearReading();
    }

    void ClearHistory()
    {
        strobe.Clear();
        strobeAge = 0;
        StrobeHistory = Array.Empty<double>();
    }

    void ClearReading()
    {
        smoothedCents = 0;
        currentMidi = 0;
        silence = settled = 0;

        HasSignal = false;
        IsHolding = false;
        InTune = false;
        Cents = 0;
        CentsText = "";
        FrequencyText = "";
        NoteName = "—";
        foreach (TunerString item in strings) item.IsTarget = false;
    }

    /// <summary>One detector reading (Hz) and the seconds since the last one. Below ~20 Hz there is no usable pitch.</summary>
    public void Update(float pitch, double seconds = 0.1)
    {
        if (!float.IsFinite(pitch) || pitch <= 20)
        {
            if (HasSignal) (IsHolding, silence, settled) = (true, 0, 0);
            HasSignal = false;
            InTune = false;
            silence += seconds;
            if (IsHolding && silence >= HoldTime) ClearReading();
            PushStrobe(double.NaN, seconds);
            return;
        }

        bool fresh = !HasSignal;
        double detected = 69 + 12 * Math.Log2(pitch / 440.0);
        int midi = Target(detected);
        double rawCents = 100 * (detected - midi);

        // Far from the needle: follow at once. Close to it: steady enough to read
        double time = Math.Abs(rawCents - smoothedCents) > 8 ? 0.03 : 0.09;
        bool changed = fresh || midi != currentMidi;
        smoothedCents = changed || Math.Abs(rawCents - smoothedCents) > 50 ? rawCents
            : smoothedCents + (rawCents - smoothedCents) * (1 - Math.Exp(-seconds / time));

        if (changed) settled = 0;
        currentMidi = midi;
        HasSignal = true;
        IsHolding = false;

        NoteName = NoteNames[((midi % 12) + 12) % 12];
        Octave = midi / 12 - 1;
        Cents = Math.Clamp(smoothedCents, -50, 50);
        InTune = Math.Abs(smoothedCents) <= (InTune && !changed ? LeaveTuneWindow : InTuneWindow);

        textAge += seconds;
        if (changed || textAge >= TextInterval - 1e-6)
        {
            textAge = 0;
            FrequencyText = $"{440.0 * Math.Pow(2, (midi - 69 + smoothedCents / 100) / 12):0.0} Hz";
            double rounded = Math.Round(smoothedCents);
            CentsText = rounded.ToString("+0;-0;0") + (Math.Abs(rounded) == 1 ? " cent" : " cents");
        }

        MarkStrings(seconds);
        PushStrobe(changed ? double.NaN : rawCents / 100, seconds); // a gap between notes, not a line
    }

    int Target(double detected)
    {
        if (strings.FirstOrDefault(s => s.IsLocked) is { } locked) return locked.Midi;
        if (HasSignal && currentMidi != 0 && Math.Abs(detected - currentMidi) <= NoteHysteresis) return currentMidi;
        int midi = HasStrings ? strings.MinBy(s => Math.Abs(s.Midi - detected))!.Midi : (int)Math.Round(detected);
        return Math.Clamp(midi, LowestMidi, HighestMidi);
    }

    void MarkStrings(double seconds)
    {
        // Counts up in tune and down out of tune, so the pick attack alone never changes a mark
        settled = InTune ? Math.Max(settled, 0) + seconds : Math.Min(settled, 0) - seconds;

        foreach (TunerString item in strings)
        {
            item.IsTarget = item.Midi == currentMidi;
            if (item.IsTarget && Math.Abs(settled) >= TunedTime) item.IsTuned = settled > 0;
        }
    }

    void PushStrobe(double semitoneOffset, double seconds)
    {
        strobeAge += seconds;
        if (strobeAge < StrobeInterval - 1e-6) return;
        strobeAge = Math.Min(strobeAge - StrobeInterval, StrobeInterval);

        strobe.Enqueue(semitoneOffset);

        while (strobe.Count > StrobeLength)
            strobe.Dequeue();

        StrobeHistory = strobe.ToArray();
    }
}
