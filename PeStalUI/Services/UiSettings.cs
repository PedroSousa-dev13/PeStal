using System.IO;
using System.Text.Json;

namespace PeStalUI.Services;

/// <summary>
/// UI preferences remembered between runs (%APPDATA%\PeStal\ui.json, next to audio.json):
/// motion level, spectrum visibility/mode, and the first-run tour flag.
/// </summary>
public class UiSettings
{
    public static string SettingsFolder => AudioService.SettingsFolder;
    static string SettingsFile => Path.Combine(SettingsFolder, "ui.json");

    public static UiSettings Instance { get; } = Load();

    /// <summary>full | reduced | off</summary>
    public string Motion { get; set; } = "full";

    public bool SpectrumOn { get; set; } = false;

    /// <summary>spectrum | waveform</summary>
    public string SpectrumMode { get; set; } = "spectrum";

    public Dictionary<string, string> PedalSkins { get; set; } = new();

    public bool TourDone { get; set; } = false;

    /// <summary>mono | stereo — how the audio client feeds the mono engine.</summary>
    public string InputMode { get; set; } = "mono";

    /// <summary>Input trim applied before the engine (1.0 = unity).</summary>
    public double InputTrim { get; set; } = 1.0;

    /// <summary>The IN and OUT gains in dB, and the tempo: they belong to the player, not to a preset.</summary>
    public double InputGain { get; set; }
    public double OutputVolume { get; set; }
    public double Tempo { get; set; } = 120;

    /// <summary>1 | 2 | 4 — engine oversampling factor.</summary>
    public int Oversampling { get; set; } = 1;

    /// <summary>The window as it was left (0 = never), in device-independent pixels.</summary>
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    public bool IsCalibrated => InputTrim > 0.5 && InputTrim < 2.0 && Oversampling > 0;

    public bool MotionEnabled => Motion != "off";
    public bool FullMotion => Motion == "full";

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsFolder);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("UI settings save: " + e);
        }
    }

    static UiSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFile))
            {
                UiSettings? loaded = JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(SettingsFile));
                if (loaded != null) return loaded;
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("UI settings load: " + e);
        }

        return new UiSettings();
    }
}