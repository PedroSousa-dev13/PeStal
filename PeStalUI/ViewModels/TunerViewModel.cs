using PeStalUI.Utilities;

namespace PeStalUI.ViewModels;

/// <summary>
/// The chromatic tuner's state: nearest note, cents offset and a pitch-history strobe, fed by the engine's
/// Pitch output (~10 detections/second). The note/cents maths is ported from the fork's TunerInterface.cs
/// (note table B0–A6, cents = 1200·log2(f/fNote), jump-snapping smoothing); the smoothing constant is tuned
/// for the 10 Hz update rate instead of the old per-frame one.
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
            Reset();
            OnPropertyChanged(nameof(StringsText));
        }
    }
    public string StringsText => tuningIndex == 0 ? "" : "Low to high    " +
        string.Join("    ", targets[tuningIndex].Notes.Select(n => NoteNames[n % 12] + (n / 12 - 1)));
    const int LowestMidi = 23;   // B0
    const int HighestMidi = 105; // A6
    const double InTuneWindow = 3; // cents
    const int StrobeLength = 36;

    readonly Queue<double> strobe = new();

    string noteName = "—";
    int octave;
    string frequencyText = "";
    string centsText = "";
    double cents;
    bool inTune;
    bool hasSignal;
    double smoothedCents;
    IReadOnlyList<double> strobeHistory = Array.Empty<double>();

    public string NoteName { get => noteName; private set => Set(ref noteName, value); }
    public int Octave { get => octave; private set => Set(ref octave, value); }
    public string FrequencyText { get => frequencyText; private set => Set(ref frequencyText, value); }
    public string CentsText { get => centsText; private set => Set(ref centsText, value); }

    /// <summary>The smoothed cents offset, clamped to the needle's −50…+50 scale.</summary>
    public double Cents { get => cents; private set => Set(ref cents, value); }

    public bool InTune { get => inTune; private set => Set(ref inTune, value); }
    public bool HasSignal { get => hasSignal; private set => Set(ref hasSignal, value); }

    /// <summary>The last pitches as semitone offsets from the target note (NaN = a silent gap).</summary>
    public IReadOnlyList<double> StrobeHistory { get => strobeHistory; private set => Set(ref strobeHistory, value); }

    /// <summary>Clears the display when the tab opens (the detector starts fresh).</summary>
    public void Reset()
    {
        strobe.Clear();
        smoothedCents = 0;

        HasSignal = false;
        InTune = false;
        Cents = 0;
        CentsText = "";
        FrequencyText = "";
        NoteName = "—";
        StrobeHistory = Array.Empty<double>();
    }

    /// <summary>One detector reading (Hz). Below ~20 Hz there is no usable pitch.</summary>
    public void Update(float pitch)
    {
        if (!float.IsFinite(pitch) || pitch <= 20)
        {
            HasSignal = false;
            InTune = false;
            PushStrobe(double.NaN);
            return;
        }

        bool fresh = !HasSignal;
        HasSignal = true;

        double detected = 69 + 12 * Math.Log2(pitch / 440.0);
        int midi = (int)Math.Round(detected);
        if (tuningIndex != 0)
            midi = targets[tuningIndex].Notes.MinBy(n => Math.Abs(n - detected));
        midi = Math.Clamp(midi, LowestMidi, HighestMidi);

        double noteFrequency = 440.0 * Math.Pow(2, (midi - 69) / 12.0);
        double rawCents = 1200 * Math.Log2(pitch / noteFrequency);

        // Ported from TunerInterface: a jump over 10 cents snaps (new note), small moves ease in
        if (fresh || Math.Abs(rawCents - smoothedCents) > 10)
            smoothedCents = rawCents;
        else
            smoothedCents = smoothedCents * 0.85 + rawCents * 0.15;

        NoteName = NoteNames[((midi % 12) + 12) % 12];
        Octave = midi / 12 - 1;
        FrequencyText = $"{pitch:0.0} Hz";
        Cents = Math.Clamp(smoothedCents, -50, 50);
        double rounded = Math.Round(smoothedCents);
        CentsText = rounded.ToString("+0;-0;0") + (Math.Abs(rounded) == 1 ? " cent" : " cents");
        InTune = Math.Abs(smoothedCents) <= InTuneWindow;

        PushStrobe(12 * Math.Log2(pitch / noteFrequency));
    }

    void PushStrobe(double semitoneOffset)
    {
        strobe.Enqueue(semitoneOffset);

        while (strobe.Count > StrobeLength)
            strobe.Dequeue();

        StrobeHistory = strobe.ToArray();
    }
}