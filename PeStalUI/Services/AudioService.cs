using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using AudioIOSharp;

namespace PeStalUI.Services;

/// <summary>
/// The audio device: an AudioIOSharp engine running the <see cref="PeStalAudioClient"/>, with the configuration
/// remembered between runs (%APPDATA%\PeStal\audio.json). When the configured device can't open, AudioIOSharp
/// falls back to its internal clock and keeps looking for the device — the app never dies on audio.
/// </summary>
public class AudioService : IDisposable
{
    public static string SettingsFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PeStal");

    static string SettingsFile => Path.Combine(SettingsFolder, "audio.json");

    readonly EngineService engineService;
    readonly PeStalAudioClient client;

    public AudioEngine? Engine { get; private set; }

    /// <summary>On the UI thread when the engine's state changed (for the status line).</summary>
    public event Action? StateChanged;

    /// <summary>A2: latest output samples for the spectrum/waveform (UI thread; lock-free tap).</summary>
    public int ReadAudioSamples(float[] destination) => client.ReadLatest(destination);

    /// <summary>The current sample rate (0 when the device is not open).</summary>
    public double SampleRate => State.Format?.SampleRate ?? 0;

    /// <summary>The factor currently applied to the engine (1 / 2 / 4).</summary>
    public int InputChannels => client.InputChannels;
    public int Oversampling { get; set; } = 1;

    /// <summary>Changes engine oversampling off the audio thread (1 / 2 / 4).</summary>
    public void SetOversampling(int factor) => client.SetOversampling(factor);

    public AudioService(EngineService engineService)
    {
        this.engineService = engineService;
        client = new PeStalAudioClient(engineService);
    }

    public async Task StartAsync()
    {
        AudioConfig config = LoadSettings() ?? AudioEngine.DefaultConfig(inputs: true);
        Oversampling = UiSettings.Instance.Oversampling;

        Engine = new AudioEngine(config, AudioEngine.PlatformDrivers("PeStal"), Driver =>
        {
            AudioConfig? saved = LoadSettings();
            return saved != null && string.Equals(saved.Driver, Driver, StringComparison.OrdinalIgnoreCase) ? saved : null;
        });

        Engine.Log += (level, message) => Console.Error.WriteLine($"Audio[{level}]: {message}");
        Engine.StateChanged += () => StateChanged?.Invoke();

        await Engine.Start();
        await Engine.Attach(client);
    }

    /// <summary>Moves to a new configuration; returns the one in use (saved for the next run). Throws when the
    /// device can't take it — the engine keeps the previous one.</summary>
    public async Task<AudioConfig> ApplyConfigAsync(AudioConfig config)
    {
        if (Engine == null) throw new InvalidOperationException("The audio engine isn't running.");

        AudioConfig used = await Engine.SetConfig(config);
        SaveSettings(used);
        return used;
    }

    /// <summary>The drivers the settings can choose from (the internal clock first).</summary>
    public IReadOnlyList<AudioDriver> Drivers => Engine?.Drivers ?? Array.Empty<AudioDriver>();

    public AudioState State => Engine?.State ?? new AudioState(false, "", null, null, 0, 0, 0, null, false, false, "The audio engine isn't running.");

    /// <summary>A short line for the top bar: what's running, or what's wrong.</summary>
    public string DescribeState()
    {
        AudioState state = State;

        if (!state.Open)
            return state.Error ?? "Audio stopped";

        if (state.Fallback)
            return $"Internal clock — {state.Error ?? "device unavailable"}";

        int rate = (int)(state.Format?.SampleRate ?? 0);
        return $"{state.Driver} · {state.Device} · {rate} Hz · {state.BufferSize} smp";
    }

    public void Stop()
    {
        AudioEngine? engine = Engine;

        if (engine == null) return;

        Engine = null;

        try
        {
            engine.Detach(client).GetAwaiter().GetResult();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Audio detach: " + e);
        }

        engine.Dispose();
    }

    public void Dispose() => Stop();

    // ---- settings (a small JSON of what the user chose) ----

    class SettingsDto
    {
        public string Driver { get; set; } = "";
        public string? Device { get; set; }
        public int? SampleRate { get; set; }
        public int? BufferSize { get; set; }
    }

    AudioConfig? LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsFile)) return null;

            SettingsDto? dto = JsonSerializer.Deserialize<SettingsDto>(File.ReadAllText(SettingsFile));

            return dto == null || string.IsNullOrEmpty(dto.Driver) ? null : new AudioConfig
            {
                Driver = dto.Driver,
                Device = dto.Device,
                SampleRate = dto.SampleRate,
                BufferSize = dto.BufferSize,
            };
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Audio settings: " + e);
            return null;
        }
    }

    void SaveSettings(AudioConfig config)
    {
        try
        {
            Directory.CreateDirectory(SettingsFolder);

            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(new SettingsDto
            {
                Driver = config.Driver,
                Device = config.Device,
                SampleRate = config.SampleRate,
                BufferSize = config.BufferSize,
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Audio settings save: " + e);
        }
    }
}