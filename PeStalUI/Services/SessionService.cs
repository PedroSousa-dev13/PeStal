using System.Globalization;
using System.IO;
using System.Text.Json;

namespace PeStalUI.Services;

/// <summary>
/// The rig as it was left, saved as a preset or not (%APPDATA%\PeStal\session.json): written shortly after every change
/// and on closing, and put back on the next start. Also knows whether the rig differs from its preset on disk.
/// UI thread only, except for <see cref="Restore"/> before the window exists.
/// </summary>
public sealed class SessionService
{
    static string SessionFile => Path.Combine(AudioService.SettingsFolder, "session.json");

    // Held under this name while it is replayed: still there on the next start, it took the app down with it
    static string RestoringFile => SessionFile + ".restoring";

    static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(400);
    static readonly TimeSpan WriteAfter = TimeSpan.FromSeconds(1);

    // The interface writes some values back, rounded, as it first shows them
    static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(600);

    readonly EngineService engine;
    string saved = "";    // the rig as its preset holds it
    string current = "";
    string? written;
    DateTime nextCheck, changedAt, settleUntil;

    public SessionService(EngineService engine) => this.engine = engine;

    /// <summary>The rig has changes its preset doesn't.</summary>
    public bool HasChanges { get; private set; }

    /// <summary>The captures and responses the restored rig asked for that are no longer in the library.</summary>
    public IReadOnlyList<string> Missing { get; private set; } = Array.Empty<string>();

    /// <summary>The page that was open, for the window.</summary>
    public string? Page { get; set; }

    /// <summary>Puts the last rig back. False when there is none, or it can't be read.</summary>
    public bool Restore()
    {
        try
        {
            if (!File.Exists(SessionFile)) return false;

            File.Move(SessionFile, RestoringFile, true);
            Dto? session = JsonSerializer.Deserialize<Dto>(File.ReadAllText(RestoringFile));
            if (session?.Program == null || session.Saved == null || !session.Program.Contains("SetChain ")) return false;

            Page = session.Page;
            string? preset = session.Preset != null && engine.PresetExists(session.Preset) ? session.Preset : null;

            if (preset != null && !session.HasChanges && PresetTime(preset) != session.PresetTime)
            {
                // Nothing of its own, and the preset was replaced since: the preset it is
                engine.LoadPreset(preset);
                Settle();
            }
            else
            {
                engine.RestoreProgram(session.Program, preset);
                Missing = engine.MissingFiles(session.Program.Split('\n'));
                saved = session.Saved;
                HasChanges = session.HasChanges;
                if (!HasChanges) Settle();
            }

            File.Move(RestoringFile, SessionFile, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine("Session restore: " + e.Message);
            return false;
        }
    }

    /// <summary>A preset was just loaded: the rig is what it holds, once the interface has shown it.</summary>
    public void Settle()
    {
        settleUntil = DateTime.UtcNow + SettleTime;
        nextCheck = default;
        HasChanges = false;
    }

    /// <summary>The rig was just saved as its preset.</summary>
    public void MarkSaved()
    {
        settleUntil = default;
        saved = current = engine.Client.GetProgram();
        HasChanges = false;
        changedAt = DateTime.UtcNow;
        Write();
    }

    /// <summary>Looks for changes, and writes them down once they pause. From the interface's timer.</summary>
    public void Update(bool immediately = false)
    {
        DateTime now = DateTime.UtcNow;
        if ((now < nextCheck && !immediately) || engine.IsPresetLoading) return;
        nextCheck = now + CheckEvery;

        string program = engine.Client.GetProgram();
        bool settling = saved.Length == 0 || now < settleUntil;

        if (settling) saved = program;

        if (program != current)
        {
            current = program;
            changedAt = now;
            HasChanges = !SameRig(program, saved);
        }

        if (!settling && now - changedAt >= WriteAfter) Write();
    }

    /// <summary>Writes the rig down now: the window is closing.</summary>
    public void Save()
    {
        if (!engine.IsPresetLoading)
        {
            string program = engine.Client.GetProgram();
            if (saved.Length == 0 || DateTime.UtcNow < settleUntil) saved = program;
            current = program;
            HasChanges = !SameRig(program, saved);
        }

        Write();
    }

    void Write()
    {
        if (current.Length == 0) return;

        string? preset = engine.CurrentPreset;
        string text = JsonSerializer.Serialize(new Dto
        {
            Preset = preset, PresetTime = preset == null ? null : PresetTime(preset), HasChanges = HasChanges,
            Page = Page, Program = current, Saved = saved
        });

        if (text == written) return;

        try
        {
            // Never half a file, whatever happens to the machine
            Directory.CreateDirectory(AudioService.SettingsFolder);
            File.WriteAllText(SessionFile + ".new", text);
            File.Move(SessionFile + ".new", SessionFile, true);
            written = text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Session save: " + e.Message);
        }
    }

    DateTime? PresetTime(string name)
    {
        try { return File.GetLastWriteTimeUtc(Path.Combine(engine.Client.PluginPath, "Presets", name)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// The same sound: the preset's name and the tempo, which is tapped while playing, don't count, and neither does a
    /// number that only changed by rounding.
    /// </summary>
    public static bool SameRig(string a, string b)
    {
        static string[] Lines(string program) => program
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => !line.StartsWith("SetPreset", StringComparison.Ordinal) && !line.StartsWith("SetBPM ", StringComparison.Ordinal))
            .ToArray();

        string[] first = Lines(a), second = Lines(b);
        if (first.Length != second.Length) return false;

        for (int i = 0; i < first.Length; i++)
        {
            if (first[i] == second[i]) continue;

            int x = first[i].LastIndexOf(' '), y = second[i].LastIndexOf(' ');

            if (x < 0 || x != y || !first[i].AsSpan(0, x).SequenceEqual(second[i].AsSpan(0, y))
                || !double.TryParse(first[i].AsSpan(x + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double m)
                || !double.TryParse(second[i].AsSpan(y + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double n)
                || Math.Abs(m - n) > 1e-4 * Math.Max(1, Math.Abs(m)))
                return false;
        }

        return true;
    }

    class Dto
    {
        public string? Preset { get; set; }
        public DateTime? PresetTime { get; set; }
        public bool HasChanges { get; set; }
        public string? Page { get; set; }
        public string Program { get; set; } = "";
        public string Saved { get; set; } = "";
    }
}
