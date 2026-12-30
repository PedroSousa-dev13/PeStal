using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using Stompbox;
using StompboxAPI;

namespace PeStalUI.Services;

/// <summary>
/// The Stompbox engine in process: the movable rig graph, presets, chains and their plugins. Everything the
/// interface binds to goes through here.
///
/// The rig is an ordered list of <see cref="RigBlock"/>s — shared effects and amp lanes. Shared effects before
/// the first amp form the shared PRE chain (they feed every lane); shared effects after the last amp form the
/// shared POST chain (they process the summed output). Every amp block is one complete amp lane, a chain of
/// [PRE pedals…, NAM, AmpTone, Level, Cabinet, (MicSim), POST pedals…] — capture, tonestack, blend level,
/// cabinet/IR and the pedals that belong to that amp only. Amp blocks are always adjacent (fixed in the middle
/// of the chain) and form one parallel group ("SplitChain Split1 BranchChain Branch1 BranchChain Branch2…"):
/// the first lane is the split chain (it snapshots the group's input and runs on the main path), each following
/// lane is a branch that starts from the same snapshot and is summed onto it — up to four amps (A–D) in
/// parallel. A single amp uses the plain chain "Amp1".
///
/// Chain names have fixed roles (D-21): the engine's SetGlobalChain parser only sets a chain's IsSplit /
/// IsBranch flag when the element is first created, and reusing a name keeps the flag it was born with. So
/// "Split1" is only ever emitted as a SplitChain, "Branch1"…"Branch3" only as BranchChains and "Amp1"…"Amp4"
/// only as plain chains; an amp block's plugin instances are re-assigned with SetChain whenever its role chain
/// or its lane contents change (the lane signature catches both).
///
/// Presets store chain contents in graph order but never the topology (DumpProgram has no SetGlobalChain line
/// and no split marker), so a load reconstructs the graph from the file's line order first
/// (<see cref="PresetTopology"/>); without it a parallel preset loads silently into orphaned chains (Stage 0
/// spike). Legacy presets (Amp/Tonestack/Cabinet slots + FxLoop, or the earlier AmpS/Tone/Cab and AmpA/AmpB
/// graphs) are detected during the post-load sync and migrated to the amp-block model, reusing the same plugin
/// instances.
///
/// Plugin wrappers (IAudioPlugin) are views of the engine's live instances: the engine keeps instances by id and
/// reuses them across chain changes and preset loads, so a wrapper stays valid — but after anything that changes
/// the chains, refetch (the interface does, on ChainChanged).
/// </summary>
public class EngineService
{
    // Legacy names (old presets) — kept for detection/migration only
    public const string LegacyFxChainName = "FxLoop";
    public const string LegacyAmpSChainName = "AmpS";     // Stage 1 single amp
    public const string LegacyAmpAChainName = "AmpA";     // Stage 1 / old dual path A (the split chain)
    public const string LegacyAmpBChainName = "AmpB";     // Stage 1 / old dual path B (the branch chain)
    public const string LegacyToneChainName = "Tone";     // Stage 1 shared tonestack
    public const string LegacyCabChainName = "Cab";       // Stage 1 shared cabinet

    // The block model's chain names, one fixed role each (D-21).
    public const string SplitChainName = "Split1";   // always the SplitChain that opens a parallel group
    const string SecondSplitChainName = "Split2"; // A+B → effect → C+D needs two different input chains
    public const string BranchChainName = "Branch1"; // always a BranchChain (first branch of a parallel group)
    public const string Amp1ChainName = "Amp1";      // plain: an amp outside a parallel group (single or series)
    public const string Amp2ChainName = "Amp2";      // plain: second amp outside a parallel group (series)

    /// <summary>How many amps the rig can hold at once (AMP A … AMP D). Amps always run in parallel.</summary>
    public const int MaxAmps = 4;

    /// <summary>How many pedals one side of an amp lane can hold (PRE or POST), G1.</summary>
    public const int MaxLaneFx = 4;

    /// <summary>Branch chain of the Nth extra amp in a parallel group: Branch1 … Branch3.</summary>
    public static string BranchChainFor(int branchIndex) => "Branch" + branchIndex;

    /// <summary>Plain chain of an amp outside a parallel group: Amp1 … Amp4.</summary>
    public static string SoloAmpChain(int slot) => "Amp" + slot;

    /// <summary>True for the block model's branch chains (Branch1 … Branch3).</summary>
    public static bool IsBranchChainName(string name) =>
        name.StartsWith("Branch", StringComparison.Ordinal)
        && int.TryParse(name.AsSpan(6), out int n) && n >= 1 && n < MaxAmps;

    /// <summary>True for the block model's plain amp chains (Amp1 … Amp4).</summary>
    public static bool IsSoloAmpChainName(string name) =>
        name.StartsWith("Amp", StringComparison.Ordinal)
        && int.TryParse(name.AsSpan(3), out int n) && n >= 1 && n <= MaxAmps;

    const string MasterHead = "SetGlobalChain MasterChain MasterIn Chain Input";
    const string MasterTail = "Chain Output MasterChain MasterOut";

    // The amp unit's chain layout, in order (D-18): capture, tonestack, blend level, cabinet.
    static readonly string[] AmpRolePlugins = { "NAM", "AmpTone", "Level", "Cabinet" };

    /// <summary>
    /// splitBuffer safety net: the engine sizes its split buffer only in SetMaxAudioBufferSize, and Process
    /// over a SplitChain graph without it is an access violation (Stage 0 spike). The audio device resizes it
    /// to the real buffer in Prepare; this default covers paths that never get there (e.g. the clock fallback).
    /// </summary>
    const uint DefaultMaxBufferSize = 4096;

    public APIClient Client { get; }

    /// <summary>The preset names, for the interface's preset picker.</summary>
    public ObservableCollection<string> Presets { get; } = new();

    /// <summary>After the rig changed (effects or amps added/moved/removed, a preset synced): refetch.</summary>
    public event Action? ChainChanged;

    readonly List<RigBlock> blocks = new();

    /// <summary>The rig backbone, in signal order.</summary>
    public IReadOnlyList<RigBlock> Blocks => blocks;

    public EngineService()
    {
        Client = new APIClient();

        // Before any Process can see a SplitChain: size the engine's split buffer (see DefaultMaxBufferSize)
        Client.SetMaxAudioBufferSize(DefaultMaxBufferSize);

        // The default rig: one complete amp block (capture → tone stack → level → cabinet)
        RigBlock? amp = CreateAmpBlock(1);

        if (amp != null) blocks.Add(amp);

        ApplyBackbone();

        // The pinned master wiring, as the plugin builds it (StompboxPlugin.Initialize)
        Client.SendCommand("SetChain MasterIn Tuner Input");
        // MasterOut carries the file player and the master volume; no metronome or recorder in the chain.
        Client.SendCommand("SetChain MasterOut AudioFilePlayer Master");

        Client.UpdateProgram();

        RefreshPresets();
        Session = new SessionService(this);

        // Back to where the last run ended. The first time there is no such thing: pick the first preset (its load
        // runs once audio runs)
        if (!Session.Restore() && Client.CurrentPresetIndex < 0 && Presets.Count > 0)
            LoadPreset(Presets[0]);
    }

    /// <summary>Remembers the rig between runs, saved as a preset or not.</summary>
    public SessionService Session { get; }

    /// <summary>
    /// Replays a rig from the text a preset file would hold, at once: only while no audio runs. <paramref name="preset"/>
    /// is the preset it belongs to (null for none), which stays as it is on disk.
    /// </summary>
    internal void RestoreProgram(string program, string? preset)
    {
        string[] lines = program.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Client.SendCommand(Topology(lines));

        foreach (string line in lines)
            if (!line.StartsWith("SetPreset ", StringComparison.Ordinal) && line != "EndProgram")
                Client.SendCommand(line);

        Client.UpdateProgram();
        Client.SelectPreset(preset != null && Presets.Contains(preset) ? preset : null);
        SyncFromEngine();
    }

    public bool PresetExists(string name) => Presets.Contains(name) && File.Exists(PresetPath(name));

    string PresetPath(string name) => Path.Combine(Client.PluginPath, "Presets", name);

    // ---- presets ----

    public bool IsPresetLoading => Client.IsPresetLoading;

    public string? CurrentPreset => Client.CurrentPresetIndex >= 0 && Client.CurrentPresetIndex < Client.PresetNames.Count
            && Presets.Contains(Client.PresetNames[Client.CurrentPresetIndex])
        ? Client.PresetNames[Client.CurrentPresetIndex]
        : null;

    // Older versions automatically created an empty Init. Preserve edited copies.
    bool IsUserPreset(string name)
    {
        if (name.StartsWith("Factory_", StringComparison.OrdinalIgnoreCase)) return false;
        if (!name.Equals("Init", StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            using var file = File.OpenRead(Path.Combine(Client.PluginPath, "Presets", name));
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file))
                != "5253701BA7C4F1F0751841FD9F5BAAEBD1DB4946A2AB7051C7046268EFCFDEB5";
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public void RefreshPresets()
    {
        Client.UpdatePresets();
        Presets.Clear();
        foreach (string name in Client.PresetNames)
            if (IsUserPreset(name)) Presets.Add(name);
    }

    public void LoadPreset(string name)
    {
        if (!Presets.Contains(name)) return;
        int index = Client.PresetNames.IndexOf(name);

        // The engine ignores a load while a ramp is in progress; don't touch the graph for a load that won't run
        if (index < 0 || Client.IsPresetLoading) return;

        // The file may be gone (deleted outside the app since the last refresh): rebuilding the graph for a
        // preset that never loads would silently drop the running rig's chains. Skip it; the stale list entry
        // clears on the next engine rescan (its SavePreset/DeletePreset commands).
        if (!File.Exists(Path.Combine(Client.PluginPath, "Presets", name)))
        {
            RefreshPresets();
            return;
        }

        // Presets carry no topology: rebuild the graph the file expects before replaying it, or the load lands
        // in orphaned chains with no error (Stage 0 spike T4). The post-load SyncFromEngine migrates legacy files.
        Client.SendCommand(PresetTopology(name));

        Client.CurrentPresetIndex = index; // the setter loads it on the engine's own thread
    }

    /// <summary>
    /// The SetGlobalChain command a preset file's contents expect: its SetChain/SetPluginSlot lines in file
    /// order (which is the graph order), with the split-role chain names becoming the split region. With no file
    /// (or an unreadable one), the default single-amp rig.
    /// </summary>
    public string PresetTopology(string presetName)
    {
        try
        {
            string path = PresetPath(presetName);

            if (File.Exists(path))
                return Topology(File.ReadLines(path));
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Preset topology check: " + e.Message);
        }

        return DefaultTopology();
    }

    static string Topology(IEnumerable<string> lines)
    {
        StringBuilder command = new(MasterHead);

        foreach (string raw in lines)
        {
            string[] parts = raw.TrimEnd('\r').Split(' ', '\t', StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length < 2) continue;

            if (parts[0] == "SetChain")
            {
                // Input/Output come from the skeleton: emitting them again would put the same element
                // in the graph twice (and Process would run it twice). Their contents still replay.
                if (parts[1] == "Input" || parts[1] == "Output") continue;

                bool split = parts[1] is SplitChainName or SecondSplitChainName || parts[1] == LegacyAmpAChainName;
                bool branch = IsBranchChainName(parts[1]);
                command.Append(split ? " SplitChain " + parts[1] : branch ? " BranchChain " + parts[1] : " Chain " + parts[1]);
            }
            else if (parts[0] == "SetPluginSlot")
                command.Append(" Slot ").Append(parts[1]);
        }

        return command.Append(' ').Append(MasterTail).ToString();
    }

    /// <summary>
    /// The captures and impulse responses a loaded preset asks for that are not in the library (moved, renamed or
    /// deleted). The engine loads the preset without them and says nothing: a single amp with no capture just lets
    /// the clean guitar through.
    /// </summary>
    public IReadOnlyList<string> MissingFiles(string presetName)
    {
        try
        {
            return MissingFiles(File.ReadLines(PresetPath(presetName)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("Preset file check: " + e.Message);
            return Array.Empty<string>();
        }
    }

    internal IReadOnlyList<string> MissingFiles(IEnumerable<string> program)
    {
        List<string> missing = new();

        foreach (string line in program)
        {
            // SetParam NAM_2 Model "name"
            string[] parts = line.TrimEnd('\r').Split(' ', 4);
            if (parts.Length < 4 || parts[0] != "SetParam" || parts[2] is not ("Model" or "Impulse")) continue;

            string file = parts[3].Trim('"');
            PluginParameter? parameter = PluginById(parts[1])?.GetParameter(parts[2]);

            if (file.Length > 0 && parameter is { ParameterType: EParameterType.File, Value: < 0 } && !missing.Contains(file))
                missing.Add(file);
        }

        return missing;
    }

    string DefaultTopology() => MasterHead + " Chain " + Amp1ChainName + " " + MasterTail;

    public void SaveCurrentPreset()
    {
        if (HasCurrentPreset)
        {
            Client.SaveCurrentPreset();
            Session.MarkSaved();
        }
    }

    /// <summary>Whether a preset is selected and still on disk (the save/delete commands address it by index).</summary>
    bool HasCurrentPreset => CurrentPreset != null;

    public bool IsReservedPreset(string name) =>
        name.StartsWith("Factory_", StringComparison.OrdinalIgnoreCase) ||
        (name.Equals("Init", StringComparison.OrdinalIgnoreCase) && !IsUserPreset(name)
            && File.Exists(Path.Combine(Client.PluginPath, "Presets", name)));

    /// <summary>Saves the rig as a new preset. The name becomes a file in the engine's Presets folder and the
    /// engine never checks the write, so it is sanitised for Windows first (see <see cref="SanitizePresetName"/>).
    /// Returns the name it was saved under (empty when the name is empty after cleaning).</summary>
    public string SavePresetAs(string name)
    {
        string clean = SanitizePresetName(name);

        if (clean.Length == 0 || IsReservedPreset(clean)) return "";

        Client.SavePresetAs(clean);
        RefreshPresets();
        Session.MarkSaved();
        return clean;
    }

    /// <summary>
    /// Renames a preset at the file level (File.Move) — never a re-save of the live rig, so unsaved knob
    /// tweaks are not written into the renamed file and the original content is preserved byte-for-byte.
    /// Returns the new name on success; on failure returns null and sets <paramref name="error"/>.
    /// </summary>
    public string? RenamePreset(string oldName, string newName, out string? error)
    {
        error = null;
        string clean = SanitizePresetName(newName);

        if (clean.Length == 0)
        {
            error = "The name is empty after cleaning invalid characters.";
            return null;
        }

        if (IsReservedPreset(clean)) { error = "Reserved preset name. Choose another name."; return null; }
        if (clean == oldName)
            return oldName;

        string folder = Path.Combine(Client.PluginPath, "Presets");
        string oldPath = Path.Combine(folder, oldName);
        string newPath = Path.Combine(folder, clean);

        if (!File.Exists(oldPath))
        {
            error = "The original preset file is missing.";
            RefreshPresets();
            return null;
        }

        if (File.Exists(newPath))
        {
            error = $"A preset named “{clean}” already exists.";
            return null;
        }

        try
        {
            File.Move(oldPath, newPath);
        }
        catch (Exception e)
        {
            error = "Rename failed: " + e.Message;
            return null;
        }

        // Native preset names are cached until a save/delete. Keep the current index and
        // live edits intact instead of reloading the renamed file or waiting for a restart.
        int index = Client.PresetNames.IndexOf(oldName);
        if (index >= 0)
        {
            Client.PresetNames[index] = clean;
            Presets[Presets.IndexOf(oldName)] = clean;
        }
        return clean;
    }

    const int MaxPresetNameLength = 64;

    static readonly string[] ReservedDeviceNames =
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>
    /// Makes a preset name a safe Windows file name. The engine writes it straight to disk and never checks
    /// the write, so an invalid name would "save" a preset that was never created (or, worse, one that lands
    /// outside the folder). Whitespace and invalid filename characters become underscores, leading/trailing
    /// dots and spaces are trimmed, reserved device names (NUL, CON, COM1…) are suffixed so the save still
    /// works, and the length is capped.
    /// </summary>
    internal static string SanitizePresetName(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        string trimmed = name.Trim(' ', '\t', '\r', '\n', '.');
        StringBuilder cleaned = new(trimmed.Length);

        // Space included: the engine's command line splits on it, so a name with spaces would be cut short
        foreach (char c in trimmed)
            cleaned.Append(c <= ' ' || Array.IndexOf(invalid, c) >= 0 ? '_' : c);

        string result = cleaned.ToString();

        // Reserved names are invalid with any extension; suffix them so the save still works
        if (result.Length > 0 && ReservedDeviceNames.Contains(result.Split('.')[0], StringComparer.OrdinalIgnoreCase))
            result += "_";

        return result.Length > MaxPresetNameLength ? result[..MaxPresetNameLength].Trim(' ', '.') : result;
    }

    public void DeleteCurrentPreset()
    {
        if (!HasCurrentPreset) return;

        Client.DeleteCurrentPreset();
        RefreshPresets();

        // The engine deselects when the current preset goes away (its current name misses the new list): keep
        // the app in a loaded state by opening the first remaining preset. With an empty list nothing loads —
        // the rig itself stays as it is and Save As… still works.
        if (Presets.Count > 0 && !Client.IsPresetLoading)
            LoadPreset(Presets[0]);
    }

    // ---- the rig graph ----

    /// <summary>
    /// Rebuilds the engine's graph from the block list (chains are reused by name; their contents survive).
    /// Shared effects before the amps are plain chains feeding the group; shared effects after the amps are
    /// plain chains processing the summed output. The amp blocks are always one parallel group: with two or
    /// more amps the first is the SplitChain (it snapshots the group's input and runs on the main path) and
    /// each following amp is a BranchChain (same input, summed onto the main path); a single amp is the plain
    /// chain Amp1. Each lane's chain is [PRE…, NAM, AmpTone, Level, Cabinet, (MicSim), POST…] — the engine
    /// snapshots the split input before the split chain's own plugins, so every lane's PRE and POST pedals
    /// affect that lane only. A lane is re-emitted whenever its role chain or its contents change.
    /// </summary>
    void ApplyBackbone()
    {
        StringBuilder command = new(MasterHead);
        List<(RigBlock Amp, string Chain)> amps = new();
        int branchIndex = 0, groupIndex = 0;
        int ampCount = AmpCount;

        foreach (RigBlock block in blocks)
        {
            if (block.Kind == RigBlockKind.Fx)
            {
                command.Append(" Chain ").Append(block.FxPluginId);
                continue;
            }

            if (ampCount >= 2)
            {
                if (groupIndex++ == 0)
                {
                    command.Append(" SplitChain ").Append(SplitChainName);
                    amps.Add((block, SplitChainName));
                }
                else
                {
                    string branchChain = BranchChainFor(++branchIndex);
                    command.Append(" BranchChain ").Append(branchChain);
                    amps.Add((block, branchChain));
                }

                continue;
            }

            string solo = SoloAmpChain(block.AmpSlot);
            command.Append(" Chain ").Append(solo);
            amps.Add((block, solo));
        }

        command.Append(' ').Append(MasterTail);
        Client.SendCommand(command.ToString());

        foreach ((RigBlock amp, string chain) in amps)
        {
            string ids = LaneIds(amp);
            string signature = chain + "|" + ids;

            if (amp.AmpChainName == chain && amp.AmpLaneSignature == signature) continue; // already holding this lane

            Client.SendCommand($"SetChain {chain} {ids}");
            amp.AmpChainName = chain;
            amp.AmpLaneSignature = signature;
        }
    }

    /// <summary>The plugin ids of an amp lane in signal order: PRE pedals, the four unit instances, the
    /// optional lane mic and the POST pedals.</summary>
    static string LaneIds(RigBlock amp)
    {
        List<string> ids = new(amp.PreFx.Count + amp.PostFx.Count + 5);
        ids.AddRange(amp.PreFx);

        if (amp.AmpNamId != null) ids.Add(amp.AmpNamId);
        if (amp.AmpEqId != null) ids.Add(amp.AmpEqId);
        if (amp.AmpLevelId != null) ids.Add(amp.AmpLevelId);
        if (amp.AmpCabId != null) ids.Add(amp.AmpCabId);
        if (amp.AmpMicId != null) ids.Add(amp.AmpMicId);

        ids.AddRange(amp.PostFx);
        return string.Join(" ", ids);
    }

    /// <summary>The plugins of a chain, in order — the engine's live instances. Only call with names that are in
    /// the graph (the engine dereferences unknown chains without a check).</summary>
    public List<IAudioPlugin> GetChain(string chainName) => Client.GetChain(chainName);

    /// <summary>The first plugin of a chain, or null when the chain is empty.</summary>
    public IAudioPlugin? ChainFirstPlugin(string chainName) => Client.GetChain(chainName).FirstOrDefault();

    IAudioPlugin? PluginById(string? id) => id == null ? null : Client.PluginFactory.GetPlugin(id);

    IAudioPlugin? CreatePlugin(string pluginName)
    {
        IAudioPlugin? plugin = Client.PluginFactory.CreateNewPlugin(pluginName);

        if (plugin != null)
            plugin.Enabled = true;

        return plugin;
    }

    /// <summary>Releases a plugin instance (from the engine and from the client's wrapper map).</summary>
    void ReleasePlugin(string id)
    {
        Client.SendCommand("ReleasePlugin " + id);

        IAudioPlugin? plugin = Client.PluginFactory.GetPlugin(id);

        if (plugin != null)
            Client.PluginFactory.ReleasePlugin(plugin);
    }

    /// <summary>Creates the four plugin instances of a complete amp unit: [NAM, AmpTone, Level, Cabinet].</summary>
    RigBlock? CreateAmpBlock(int slot)
    {
        string?[] ids = new string?[AmpRolePlugins.Length];

        for (int i = 0; i < AmpRolePlugins.Length; i++)
        {
            IAudioPlugin? plugin = CreatePlugin(AmpRolePlugins[i]);

            if (plugin == null)
            {
                foreach (string? created in ids)
                    if (created != null) ReleasePlugin(created);

                return null;
            }

            ids[i] = plugin.ID;
        }

        return RigBlock.Amp(slot, ids[0]!, ids[1]!, ids[2]!, ids[3]!);
    }

    /// <summary>Copies an enum/file parameter (by index) between two instances — capture and IR choices.</summary>
    static void CopyEnumParam(IAudioPlugin? from, IAudioPlugin? to, string paramName)
    {
        if (from == null || to == null) return;

        PluginParameter? paramFrom = from.GetParameter(paramName);
        PluginParameter? paramTo = to.GetParameter(paramName);

        if (paramFrom == null || paramTo == null) return;

        paramFrom.UpdateEnumValues();
        paramTo.UpdateEnumValues();

        int index = (int)paramFrom.Value;

        if (index < 0 || index >= (paramTo.EnumValues?.Length ?? 0)) return;
        if (index >= (paramFrom.EnumValues?.Length ?? 0)) return;

        paramTo.Value = index;
    }

    // ---- amps (individual amp blocks) ----

    /// <summary>How many amp blocks the rig holds (0..MaxAmps).</summary>
    public int AmpCount => blocks.Count(b => b.Kind == RigBlockKind.Amp);

    /// <summary>The amp block in a slot (1 = AMP A, 2 = AMP B, 3 = AMP C, 4 = AMP D), or null when there is none.</summary>
    public RigBlock? AmpBlock(int slot) => blocks.FirstOrDefault(b => b.Kind == RigBlockKind.Amp && b.AmpSlot == slot);

    /// <summary>
    /// Adds an amp block right after the last amp, so it joins the parallel group (adjacent amps run in
    /// parallel, outputs summed). It starts on amp A's capture and IR (audible right away, blended with the
    /// Levels). With no amp at all it creates amp A at the end. The running preset is not saved here.
    /// </summary>
    public void AddAmp()
    {
        if (Client.IsPresetLoading || AmpCount >= MaxAmps) return;

        RigBlock? added = NewAmp(AmpCount + 1, AmpBlock(1));
        if (added == null) return;

        int lastAmp = blocks.FindLastIndex(b => b.Kind == RigBlockKind.Amp);
        blocks.Insert(lastAmp < 0 ? blocks.Count : lastAmp + 1, added);
        ApplyBackbone();
        ChainChanged?.Invoke();
    }

    RigBlock? NewAmp(int slot, RigBlock? source)
    {
        RigBlock? added = CreateAmpBlock(slot);
        if (added != null && source != null)
        {
            var from = PluginById(source.AmpNamId);
            var to = PluginById(added.AmpNamId);
            CopyEnumParam(from, to, "Model");
            // A unity-gain copy of a driven capture can sound like a second clean guitar.
            foreach (var name in new[] { "Gain", "Volume" })
                if (from?.GetParameter(name) is { } sourceParam && to?.GetParameter(name) is { } targetParam)
                    targetParam.Value = sourceParam.Value;
            CopyEnumParam(PluginById(source.AmpCabId), PluginById(added.AmpCabId), "Impulse");
        }
        return added;
    }

    /// <summary>Group the amps at the first head. Leave pre-effects in place, keep intervening FX
    /// in order after the merge. Prepare missing heads before publishing a single graph change.</summary>
    public void TripleAmp()
    {
        if (Client.IsPresetLoading || AmpCount > 3) return;
        var heads = blocks.Where(b => b.Kind == RigBlockKind.Amp).ToList();
        int existing = heads.Count;
        int start = existing == 0 ? blocks.Count : blocks.IndexOf(heads[0]);
        while (heads.Count < 3)
        {
            var next = NewAmp(heads.Count + 1, heads.FirstOrDefault(b => b.AmpSlot == 1));
            if (next == null)
            {
                foreach (var created in heads.Skip(existing)) ReleaseAmp(created);
                return;
            }
            // Branch outputs sum. Start new paths quietly and preserve the user's existing mix.
            if (PluginById(next.AmpLevelId)?.GetParameter("Volume") is { } level)
                level.Value = -10f;
            heads.Add(next);
        }
        blocks.RemoveAll(b => b.Kind == RigBlockKind.Amp);
        blocks.InsertRange(start, heads);
        ApplyBackbone();
        ChainChanged?.Invoke();
    }

    void ReleaseAmp(RigBlock amp)
    {
        foreach (string id in amp.OwnedPluginIds())
            ReleasePlugin(id);
    }

    /// <summary>
    /// Removes an amp block (only while at least two amps exist — the rig always keeps one) and releases its
    /// instances, including its lane pedals and mic. The remaining amps are renumbered A, B, C… in rig order,
    /// keeping their own lane pedals. The running preset is not saved here.
    /// </summary>
    public void RemoveAmp(RigBlock amp)
    {
        if (Client.IsPresetLoading || amp.Kind != RigBlockKind.Amp || AmpCount < 2) return;

        if (!blocks.Remove(amp)) return;

        int slot = 1;

        foreach (RigBlock remaining in blocks)
            if (remaining.Kind == RigBlockKind.Amp)
                remaining.AmpSlot = slot++;

        // Rebuild the graph first so no live chain still points at the released instances
        ApplyBackbone();

        ReleaseAmp(amp);
        ChainChanged?.Invoke();
    }

    /// <summary>The backbone index of the first amp block, or -1 when the rig has none.</summary>
    int FirstAmpIndex => blocks.FindIndex(b => b.Kind == RigBlockKind.Amp);

    /// <summary>The backbone index of the last amp block, or -1 when the rig has none.</summary>
    int LastAmpIndex => blocks.FindLastIndex(b => b.Kind == RigBlockKind.Amp);

    // ---- amp lanes: pedals that belong to one amp only ----

    public string? AddPedal(string pluginName, FxTarget target)
    {
        if (Client.IsPresetLoading) return null;
        if (target.IsLane) return AddLaneFx(target.Slot, pluginName, target.IsPost, target.Index);
        int start = target.IsPost ? LastAmpIndex + 1 : 0;
        int end = target.IsPost || FirstAmpIndex < 0 ? blocks.Count : FirstAmpIndex;
        return AddFxAt(pluginName, start + Math.Clamp(target.Index, 0, end - start));
    }

    /// <summary>True while that side of the lane has room for another pedal (MaxLaneFx per side).</summary>
    public bool CanAddLaneFx(int slot, bool post) => AmpBlock(slot) is { } amp && amp.Lane(post).Count < MaxLaneFx;

    /// <summary>
    /// Adds an effect to one side of an amp lane: PRE runs before the NAM capture, POST after the cabinet.
    /// The pedal is its own plugin instance emitted inside the lane's SetChain — the engine snapshots the
    /// split input before the split chain's plugins, so it affects this amp only. Returns the new instance id.
    /// </summary>
    public string? AddLaneFx(int slot, string pluginName, bool post, int index = int.MaxValue)
    {
        if (Client.IsPresetLoading) return null;
        if (AmpBlock(slot) is not { } amp) return null;

        List<string> lane = amp.Lane(post);
        if (lane.Count >= MaxLaneFx) return null;

        IAudioPlugin? plugin = Client.PluginFactory.CreateNewPlugin(pluginName);
        if (plugin == null) return null;

        plugin.Enabled = true;
        lane.Insert(Math.Clamp(index, 0, lane.Count), plugin.ID);
        ApplyBackbone();
        ChainChanged?.Invoke();
        return plugin.ID;
    }

    /// <summary>Removes one pedal from an amp lane and releases its instance.</summary>
    public void RemoveLaneFx(int slot, string pluginId, bool post)
    {
        if (Client.IsPresetLoading) return;
        if (AmpBlock(slot) is not { } amp) return;
        if (!amp.Lane(post).Remove(pluginId)) return;

        ApplyBackbone();
        ReleasePlugin(pluginId);
        ChainChanged?.Invoke();
    }

    /// <summary>Moves a lane pedal by <paramref name="delta"/> positions inside its own side of the lane.</summary>
    public void MoveLaneFx(int slot, bool post, int index, int delta)
    {
        if (Client.IsPresetLoading) return;
        if (AmpBlock(slot) is not { } amp) return;

        List<string> lane = amp.Lane(post);
        int to = index + delta;

        if (index < 0 || index >= lane.Count || to < 0 || to >= lane.Count) return;

        (lane[index], lane[to]) = (lane[to], lane[index]);
        ApplyBackbone();
        ChainChanged?.Invoke();
    }

    /// <summary>True while the amp lane has no microphone simulator yet (one MicSim per lane).</summary>
    public bool CanAddAmpMic(int slot) => AmpBlock(slot) is { AmpMicId: null };

    /// <summary>
    /// Adds a microphone simulator to one amp lane, between its cabinet and its POST pedals (G6). The instance
    /// is emitted inside the lane's SetChain, so it colours that amp only; other lanes are untouched. Returns
    /// the new instance id, or null when the lane is missing or already has a mic.
    /// </summary>
    public string? AddAmpMic(int slot)
    {
        if (Client.IsPresetLoading) return null;
        if (AmpBlock(slot) is not { AmpMicId: null } amp) return null;

        IAudioPlugin? plugin = CreatePlugin("MicSim");
        if (plugin == null) return null;

        amp.AmpMicId = plugin.ID;
        ApplyBackbone();
        ChainChanged?.Invoke();
        return plugin.ID;
    }

    /// <summary>Where an effect currently lives, or null when the instance is not in the rig.</summary>
    public FxTarget? TargetOf(string pluginId)
    {
        int firstAmp = FirstAmpIndex, lastAmp = LastAmpIndex;

        for (int i = 0; i < blocks.Count; i++)
        {
            RigBlock block = blocks[i];

            if (block.Kind == RigBlockKind.Fx && block.FxPluginId == pluginId)
                return firstAmp < 0 || i < firstAmp
                    ? FxTarget.SharedPre(i)
                    : FxTarget.SharedPost(i - (lastAmp + 1));
        }

        foreach (RigBlock amp in blocks)
        {
            if (amp.Kind != RigBlockKind.Amp) continue;

            int pre = amp.PreFx.IndexOf(pluginId);
            if (pre >= 0) return FxTarget.LanePre(amp.AmpSlot, pre);

            int post = amp.PostFx.IndexOf(pluginId);
            if (post >= 0) return FxTarget.LanePost(amp.AmpSlot, post);
        }

        return null;
    }

    /// <summary>
    /// Moves an effect — shared or lane — to any zone of the rig; the single commit path for drag-and-drop.
    /// <see cref="FxTarget.Index"/> is the insertion gap in the destination list as it is now (0 = before the
    /// first item, Count = after the last). Dropping an effect back into its own gap is a no-op; a full lane
    /// refuses the drop. Shared chains are re-filled after the move so the effect stays audible.
    /// </summary>
    public void MoveFxTo(string pluginId, FxTarget target)
    {
        if (Client.IsPresetLoading) return;
        if (TargetOf(pluginId) is not { } from) return;

        int firstAmp = FirstAmpIndex, lastAmp = LastAmpIndex;
        bool fromLane = from.IsLane;
        bool moved = false;
        bool toShared = false;

        if (target.IsLane)
        {
            if (AmpBlock(target.Slot) is not { } amp) return;

            bool post = target.Zone == FxZone.LanePost;
            List<string> dest = amp.Lane(post);
            bool same = fromLane && from.Slot == target.Slot && from.IsPost == post;

            if (!same && dest.Count >= MaxLaneFx) return;

            int gap = Math.Clamp(target.Index, 0, dest.Count);

            if (same)
            {
                int insert = gap > from.Index ? gap - 1 : gap;
                if (insert == from.Index) return;

                dest.RemoveAt(from.Index);
                dest.Insert(insert, pluginId);
            }
            else
            {
                DetachFx(pluginId, from, firstAmp, lastAmp);
                dest.Insert(Math.Min(gap, dest.Count), pluginId);
            }

            moved = true;
        }
        else
        {
            int gapIndex;

            if (target.Zone == FxZone.SharedPre)
            {
                int preCount = firstAmp < 0 ? blocks.Count : firstAmp;
                gapIndex = Math.Clamp(target.Index, 0, preCount);
            }
            else
            {
                int postStart = lastAmp < 0 ? blocks.Count : lastAmp + 1;
                gapIndex = postStart + Math.Clamp(target.Index, 0, blocks.Count - postStart);
            }

            bool same = !fromLane && (target.Zone == FxZone.SharedPre) == (from.Zone == FxZone.SharedPre);

            if (same)
            {
                int fromIndex = from.Zone == FxZone.SharedPre
                    ? from.Index
                    : (lastAmp < 0 ? 0 : lastAmp + 1) + from.Index;
                int insert = gapIndex > fromIndex ? gapIndex - 1 : gapIndex;
                if (insert == fromIndex) return;

                RigBlock block = blocks[fromIndex];
                blocks.RemoveAt(fromIndex);
                blocks.Insert(Math.Clamp(insert, 0, blocks.Count), block);
            }
            else
            {
                DetachFx(pluginId, from, firstAmp, lastAmp);
                // Removing a shared input shifts every output gap left by one.
                if (from.Zone == FxZone.SharedPre && target.Zone == FxZone.SharedPost) gapIndex--;
                blocks.Insert(Math.Clamp(gapIndex, 0, blocks.Count), RigBlock.Fx(pluginId));
                toShared = true;
            }

            moved = true;
        }

        if (!moved) return;

        ApplyBackbone();

        // An effect that just became a shared chain must hold its instance (the chain element may be new)
        if (toShared)
            Client.SendCommand($"SetChain {pluginId} {pluginId}");

        ChainChanged?.Invoke();
    }

    /// <summary>Removes an effect from wherever it lives (shared chain or amp lane) without releasing it yet.</summary>
    void DetachFx(string pluginId, FxTarget from, int firstAmp, int lastAmp)
    {
        if (!from.IsLane)
        {
            int index = from.Zone == FxZone.SharedPre
                ? from.Index
                : (lastAmp < 0 ? 0 : lastAmp + 1) + from.Index;

            if (index >= 0 && index < blocks.Count && blocks[index].Kind == RigBlockKind.Fx && blocks[index].FxPluginId == pluginId)
                blocks.RemoveAt(index);

            return;
        }

        if (AmpBlock(from.Slot) is { } amp)
            amp.Lane(from.IsPost).Remove(pluginId);
    }

    // ---- effects (FX blocks) ----

    /// <summary>Adds an effect as a shared block at the end of the chain (after the amps, or after any effects
    /// already there). Move it with the chip arrows or drag to place it anywhere, e.g. before the amp.</summary>
    public string? AddFx(string pluginName) => AddFxAt(pluginName, blocks.Count);

    /// <summary>
    /// Adds a shared effect at a chosen backbone position: 0 = before everything (an input gate), the first
    /// amp's index = end of the shared PRE segment, <see cref="Blocks"/>.Count = after everything (a post
    /// gate). A position inside the amp group snaps to the start of the shared POST segment. The block stays
    /// movable afterwards. Returns the new instance id.
    /// </summary>
    public string? AddFxAt(string pluginName, int index)
    {
        if (Client.IsPresetLoading) return null;

        int firstAmp = FirstAmpIndex, lastAmp = LastAmpIndex;

        if (firstAmp >= 0 && index > firstAmp && index <= lastAmp)
            index = lastAmp + 1;

        IAudioPlugin? plugin = Client.PluginFactory.CreateNewPlugin(pluginName);

        if (plugin == null) return null;

        plugin.Enabled = true;

        blocks.Insert(Math.Clamp(index, 0, blocks.Count), RigBlock.Fx(plugin.ID));

        ApplyBackbone(); // the chain element must exist before SetChain can fill it
        Client.SendCommand("SetChain " + plugin.ID + " " + plugin.ID);

        ChainChanged?.Invoke();
        return plugin.ID;
    }

    /// <summary>The backbone index of a block (for ‹ › moves of shared effects).</summary>
    public int IndexOfBlock(RigBlock block) => blocks.IndexOf(block);

    /// <summary>Moves a shared effect by <paramref name="delta"/> positions inside its own segment (PRE or
    /// POST). Amp blocks are fixed: they never move, and no shared effect crosses the amp group.</summary>
    public void MoveBlock(int index, int delta)
    {
        if (Client.IsPresetLoading) return;
        if (index < 0 || index >= blocks.Count) return;
        if (blocks[index].Kind != RigBlockKind.Fx) return;

        int firstAmp = FirstAmpIndex, lastAmp = LastAmpIndex;
        int to = index + delta;
        bool pre = firstAmp < 0 || index < firstAmp;

        if (pre)
        {
            int preCount = firstAmp < 0 ? blocks.Count : firstAmp;
            if (to < 0 || to >= preCount) return;
        }
        else
        {
            int postStart = lastAmp + 1;
            if (to < postStart || to >= blocks.Count) return;
        }

        (blocks[index], blocks[to]) = (blocks[to], blocks[index]);

        ApplyBackbone();
        ChainChanged?.Invoke();
    }

    /// <summary>
    /// Moves the shared block at <paramref name="fromIndex"/> to the gap at <paramref name="toIndex"/> — the
    /// insertion position in the current list, exactly what the drag's drop indicator shows. Amp blocks are
    /// fixed and the amp group is not a valid destination: gaps inside it snap to the shared POST start.
    /// Dropping a block back into its own gap (or the one right after it) is a no-op.
    /// </summary>
    public void MoveBlockTo(int fromIndex, int toIndex)
    {
        if (Client.IsPresetLoading) return;
        if (fromIndex < 0 || fromIndex >= blocks.Count) return;
        if (blocks[fromIndex].Kind != RigBlockKind.Fx) return;

        int firstAmp = FirstAmpIndex, lastAmp = LastAmpIndex;

        if (firstAmp >= 0 && toIndex > firstAmp && toIndex <= lastAmp)
            toIndex = lastAmp + 1;

        int insert = toIndex > fromIndex ? toIndex - 1 : toIndex;

        if (insert < 0 || insert >= blocks.Count || insert == fromIndex) return;

        bool pre = firstAmp < 0 || fromIndex < firstAmp;
        if (pre && insert >= firstAmp && firstAmp >= 0) return;
        if (!pre && insert <= lastAmp) return;

        RigBlock block = blocks[fromIndex];
        blocks.RemoveAt(fromIndex);
        blocks.Insert(insert, block);

        ApplyBackbone();
        ChainChanged?.Invoke();
    }

    /// <summary>Removes an effect from wherever it lives (shared chain, amp lane or the lane mic slot) and
    /// releases its instance (the engine never frees dropped chains itself).</summary>
    public void RemoveFx(string pluginId)
    {
        if (Client.IsPresetLoading) return;

        int firstAmp = FirstAmpIndex, lastAmp = LastAmpIndex;
        bool changed = false;

        RigBlock? shared = blocks.FirstOrDefault(b => b.Kind == RigBlockKind.Fx && b.FxPluginId == pluginId);
        if (shared != null)
        {
            blocks.Remove(shared);
            changed = true;
        }

        foreach (RigBlock amp in blocks)
        {
            if (amp.Kind != RigBlockKind.Amp) continue;

            if (amp.PreFx.Remove(pluginId) | amp.PostFx.Remove(pluginId))
                changed = true;

            if (amp.AmpMicId == pluginId)
            {
                amp.AmpMicId = null;
                changed = true;
            }
        }

        if (!changed) return;

        ApplyBackbone();
        ReleasePlugin(pluginId);

        ChainChanged?.Invoke();
    }

    /// <summary>The plugins a user can add to the chain (the definitions, not instances in a chain).</summary>
    public IReadOnlyList<IAudioPlugin> UserSelectablePlugins => Client.UserPluginDefinitions;

    // ---- syncing with the engine (after a preset load) ----

    /// <summary>What one engine chain holds, read as an amp lane: the unit's four instances, the optional lane
    /// mic, the lane pedals and whatever sits inside the unit that is not part of it (legacy strays).</summary>
    sealed class AmpLaneParts
    {
        public string? NamId, EqId, LevelId, CabId, MicId;
        public List<string> PreIds = new();
        public List<string> PostIds = new();
        public List<string> StrayIds = new();
        public bool Canonical;
    }

    /// <summary>
    /// Reads an amp chain as a lane. The anchor is the tonestack (<c>AmpTone</c>): the nearest capture (category
    /// <c>Amp</c>) before it is the amp's NAM, the next <c>Level</c> is the blend level and the next cabinet
    /// (category <c>Cab</c>) is the cabinet, with an optional <c>MicSim</c> right after it. Category-only
    /// lookup is not safe anymore: a lane PRE compressor is <c>Dynamics</c> just like <c>Level</c>, and a pedal
    /// capture is a <c>NAM</c> just like the amp's capture. Pedals before the capture are PRE, pedals after the
    /// unit are POST. Chains without an <c>AmpTone</c> (older presets) are read the legacy way: unit pieces by
    /// category, everything else a stray to migrate.
    /// </summary>
    static AmpLaneParts ParseAmpLane(List<IAudioPlugin> plugins)
    {
        AmpLaneParts parts = new();
        int tone = plugins.FindIndex(p => p.Name == "AmpTone");

        if (tone < 0)
        {
            parts.NamId = plugins.FirstOrDefault(p => p.Category == "Amp")?.ID;
            parts.LevelId = plugins.FirstOrDefault(p => p.Category == "Dynamics")?.ID;
            parts.CabId = plugins.FirstOrDefault(p => p.Category == "Cab")?.ID;

            foreach (IAudioPlugin plugin in plugins)
                if (plugin.ID != parts.NamId && plugin.ID != parts.LevelId && plugin.ID != parts.CabId)
                    parts.StrayIds.Add(plugin.ID);

            parts.Canonical = false;
            return parts;
        }

        int nam = -1;
        for (int i = tone - 1; i >= 0; i--)
            if (plugins[i].Category == "Amp") { nam = i; break; }

        int level = -1, cab = -1, mic = -1;

        for (int i = tone + 1; i < plugins.Count; i++)
            if (plugins[i].Name == "Level") { level = i; break; }

        for (int i = level >= 0 ? level + 1 : tone + 1; i < plugins.Count; i++)
            if (plugins[i].Category == "Cab") { cab = i; break; }

        if (cab >= 0 && cab + 1 < plugins.Count && plugins[cab + 1].Name == "MicSim")
            mic = cab + 1;

        int preEnd = nam >= 0 ? nam : tone;

        for (int i = 0; i < preEnd; i++)
            parts.PreIds.Add(plugins[i].ID);

        parts.NamId = nam >= 0 ? plugins[nam].ID : null;
        parts.EqId = plugins[tone].ID;
        parts.LevelId = level >= 0 ? plugins[level].ID : null;
        parts.CabId = cab >= 0 ? plugins[cab].ID : null;
        parts.MicId = mic >= 0 ? plugins[mic].ID : null;

        int unitEnd = Math.Max(Math.Max(tone, level), Math.Max(cab, mic));

        for (int i = unitEnd + 1; i < plugins.Count; i++)
            parts.PostIds.Add(plugins[i].ID);

        for (int i = preEnd; i <= unitEnd; i++)
            if (i != nam && i != tone && i != level && i != cab && i != mic)
                parts.StrayIds.Add(plugins[i].ID);

        parts.Canonical = nam >= 0 && level >= 0 && cab >= 0 && parts.StrayIds.Count == 0;
        return parts;
    }

    /// <summary>
    /// Derives the block list from the engine's graph and adopts it. Lane-model graphs (one complete amp lane
    /// per amp block, with its own PRE/POST pedals inside the lane chain) are adopted as they are; graphs
    /// written by the earlier models — legacy Amp/Tonestack/Cabinet slots + FxLoop, Stage 1 AmpS/Tone/Cab,
    /// Stage 1 AmpA/AmpB, the four-plugin unit with an EQ branch pedal — are migrated to amp blocks reusing the
    /// same plugin instances. Call after a preset load has finished.
    /// </summary>
    public void SyncFromEngine()
    {
        List<(bool IsSplit, string Name)> elements = ParseGlobalChain(Client.GetGlobalChain());
        List<RigBlock> derived = new();
        List<(RigBlock Block, bool Canonical)> ampEntries = new();
        Dictionary<RigBlock, List<string>> strayByAmp = new();
        List<IAudioPlugin> toRelease = new();
        IAudioPlugin? sharedTone = null;
        IAudioPlugin? sharedCab = null;
        bool legacy = false;

        void AddAmpElement(string chainName, int? preferredSlot)
        {
            if (ampEntries.Any(e => e.Block.AmpChainName == chainName)) return;

            List<IAudioPlugin> plugins = Client.GetChain(chainName);

            if (ampEntries.Count >= MaxAmps)
            {
                // More amps than the model can hold: drop the extra chain's instances
                toRelease.AddRange(plugins);
                legacy = true;
                return;
            }

            int slot = preferredSlot ?? 0;

            if (slot == 0 || slot > MaxAmps || ampEntries.Any(e => e.Block.AmpSlot == slot))
                slot = Enumerable.Range(1, MaxAmps).First(s => ampEntries.All(e => e.Block.AmpSlot != s));

            AmpLaneParts parts = ParseAmpLane(plugins);

            RigBlock block = RigBlock.Amp(slot, parts.NamId, parts.EqId, parts.LevelId, parts.CabId);
            block.AmpMicId = parts.MicId;
            block.PreFx.AddRange(parts.PreIds);
            block.PostFx.AddRange(parts.PostIds);
            block.AmpChainName = chainName;

            if (parts.StrayIds.Count > 0)
                strayByAmp[block] = parts.StrayIds;

            ampEntries.Add((block, parts.Canonical));
            derived.Add(block);

            if (!parts.Canonical)
                legacy = true;
        }

        foreach ((bool isSplit, string name) in elements)
        {
            switch (name)
            {
                case "Input" or "Output":
                    break; // the pinned skeleton

                case SplitChainName or SecondSplitChainName:
                case BranchChainName:
                case Amp1ChainName:
                case Amp2ChainName:
                    AddAmpElement(name, IsSoloAmpChainName(name) ? int.Parse(name.AsSpan(3)) : null);
                    break;

                case LegacyAmpAChainName:
                case LegacyAmpSChainName:
                case "Amp":
                    legacy = true;
                    AddAmpElement(name, 1);
                    break;

                case LegacyAmpBChainName:
                    legacy = true;
                    AddAmpElement(name, 2);
                    break;

                case LegacyToneChainName:
                case "Tonestack":
                    legacy = true;
                    sharedTone ??= ChainFirstPlugin(name);
                    break;

                case LegacyCabChainName:
                case "Cabinet":
                    legacy = true;
                    sharedCab ??= ChainFirstPlugin(name);
                    break;

                default:
                {
                    if (IsBranchChainName(name) || IsSoloAmpChainName(name))
                    {
                        AddAmpElement(name, IsSoloAmpChainName(name) ? int.Parse(name.AsSpan(3)) : null);
                        break;
                    }

                    // The name just came from the graph, so GetChain is safe here
                    List<IAudioPlugin> plugins = Client.GetChain(name);

                    // FxLoop, or a multi-plugin chain (the block model keeps one plugin per chain) — an older
                    // graph. A single-plugin chain named after something else migrates too: the block model names
                    // FX chains after the plugin id, so keeping the foreign name would drop the effect on the
                    // next rebuild (the "keep in step" pass emits Chain <pluginId>, orphaning the real chain).
                    if (name == LegacyFxChainName || plugins.Count != 1 || plugins.Any(p => p.ID != name))
                        legacy = true;

                    foreach (IAudioPlugin plugin in plugins)
                        derived.Add(RigBlock.Fx(plugin.ID));

                    break;
                }
            }
        }

        // Slots follow rig order: amp A, B, C, D from left to right
        for (int i = 0; i < ampEntries.Count; i++)
            ampEntries[i].Block.AmpSlot = i + 1;

        bool migrated = legacy;

        // Every amp block must hold a complete lane. Older graphs have bare amps and shared tonestack/cabinet
        // slots or chains: amp A adopts the shared tonestack/cabinet when it lacks its own, missing pieces get
        // fresh instances, and amp B starts on amp A's capture and IR when its own were missing.
        RigBlock? ampA = ampEntries.FirstOrDefault(e => e.Block.AmpSlot == 1).Block;

        // Lane pedals a single-amp rig moves out into shared POST blocks: they stay alive as effects
        List<string> movedPedals = new();

        foreach ((RigBlock amp, bool canonical) in ampEntries)
        {
            if (canonical) continue;

            migrated = true;

            IAudioPlugin? nam = PluginById(amp.AmpNamId);
            IAudioPlugin? eq = PluginById(amp.AmpEqId);
            IAudioPlugin? level = PluginById(amp.AmpLevelId);
            IAudioPlugin? cab = PluginById(amp.AmpCabId);

            bool newNam = nam == null;
            bool newCab = cab == null;

            if (amp == ampA)
            {
                if (sharedTone != null)
                {
                    // A legacy shared tonestack EQ keeps working as a pedal of amp A (G4)
                    if (!amp.PostFx.Contains(sharedTone.ID)) amp.PostFx.Insert(0, sharedTone.ID);
                    sharedTone = null;
                }
                if (cab == null && sharedCab != null) { cab = sharedCab; sharedCab = null; newCab = false; }
            }

            nam ??= CreatePlugin("NAM");
            eq ??= CreatePlugin("AmpTone");
            level ??= CreatePlugin("Level");
            cab ??= CreatePlugin("Cabinet");

            if (nam == null || eq == null || level == null || cab == null)
            {
                foreach (IAudioPlugin? failed in new[] { nam, eq, level, cab })
                    if (failed != null) toRelease.Add(failed);

                continue;
            }

            // Legacy strays inside the unit (an old branch EQ-7) stay in the signal as lane POST pedals (G4)
            if (strayByAmp.TryGetValue(amp, out List<string>? strays))
            {
                foreach (string strayId in strays)
                {
                    IAudioPlugin? stray = PluginById(strayId);

                    if (stray != null && stray.Category == "EQ" && stray.Name != "AmpTone" && !amp.PostFx.Contains(strayId))
                        amp.PostFx.Add(strayId);
                }
            }

            // A single amp has no second lane to blend with: its migrated pedals become shared POST blocks —
            // visible in the chain and movable — instead of sitting inside the lane (G4)
            if (ampEntries.Count == 1 && amp.PostFx.Count > 0)
            {
                int insertAt = derived.IndexOf(amp) + 1;

                foreach (string pedalId in amp.PostFx)
                {
                    derived.Insert(insertAt++, RigBlock.Fx(pedalId));
                    movedPedals.Add(pedalId);
                }

                amp.PostFx.Clear();

                // The graph changes even when the chain itself looked canonical (a 2-amp preset whose second
                // amp was removed): the amps and the moved effects must be re-emitted under their new roles
                migrated = true;
                legacy = true;
            }

            // Instances the old chain held that don't fit the lane go away
            List<IAudioPlugin> old = Client.GetChain(amp.AmpChainName!);
            HashSet<string> keep = new() { nam.ID, eq.ID, level.ID, cab.ID };

            foreach (string id in amp.OwnedPluginIds())
                keep.Add(id);

            // Pedals moved out to shared blocks are no longer owned by the lane but are still in use
            foreach (string id in movedPedals)
                keep.Add(id);

            foreach (IAudioPlugin leftover in old.Where(p => !keep.Contains(p.ID)))
                toRelease.Add(leftover);

            amp.AmpNamId = nam.ID;
            amp.AmpEqId = eq.ID;
            amp.AmpLevelId = level.ID;
            amp.AmpCabId = cab.ID;
            amp.AmpChainName = null; // force SetChain onto the role chain

            if (amp != ampA)
            {
                // Any extra amp without its own capture / IR starts on amp A's so it is audible right away
                if (newNam) CopyEnumParam(PluginById(ampA?.AmpNamId), nam, "Model");
                if (newCab) CopyEnumParam(PluginById(ampA?.AmpCabId), cab, "Impulse");
            }
        }

        // Whatever the legacy shared slots/chains held and no amp consumed goes away
        if (sharedTone != null) toRelease.Add(sharedTone);
        if (sharedCab != null) toRelease.Add(sharedCab);

        // G6: a global MicSim block from older presets moves into the first amp lane's mic slot. It then
        // colours that amp only, like every lane mic; the other lanes can add their own on the CAB page.
        RigBlock? sharedMic = derived.FirstOrDefault(b =>
            b.Kind == RigBlockKind.Fx && PluginById(b.FxPluginId)?.Name == "MicSim");
        RigBlock? micLane = ampEntries
            .Select(e => e.Block)
            .FirstOrDefault(b => b.AmpMicId == null && b.AmpEqId != null);

        if (sharedMic?.FxPluginId is { } micId && micLane != null)
        {
            derived.Remove(sharedMic);
            micLane.AmpMicId = micId;
            migrated = true;
        }

        blocks.Clear();
        blocks.AddRange(derived);

        if (migrated)
        {
            // Every amp gets (re)assigned to its role chain, and the FX chains are refilled under their new names
            foreach (RigBlock amp in blocks.Where(b => b.Kind == RigBlockKind.Amp))
                amp.AmpChainName = null;

            ApplyBackbone();

            foreach (RigBlock block in blocks)
                if (block.Kind == RigBlockKind.Fx && block.FxPluginId != null)
                    Client.SendCommand($"SetChain {block.FxPluginId} {block.FxPluginId}");

            foreach (IAudioPlugin plugin in toRelease)
                ReleasePlugin(plugin.ID);
        }
        else
        {
            ApplyBackbone(); // same graph — keeps the engine in step with the adopted model
        }
    }

    /// <summary>Parses GetGlobalChain's output ("MasterChain X Chain X Slot X SplitChain X ...") into the
    /// non-master elements, in graph order, with their split flag.</summary>
    static List<(bool IsSplit, string Name)> ParseGlobalChain(string graph)
    {
        List<(bool, string)> elements = new();
        string[] words = graph.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        for (int i = 0; i < words.Length; i++)
        {
            if (words[i] == "MasterChain")
            {
                i++; // skip the master chain's name
            }
            else if (words[i] is "Chain" or "Slot" or "SplitChain" or "BranchChain")
            {
                if (i + 1 < words.Length)
                    elements.Add((words[i] == "SplitChain", words[i + 1]));
                i++;
            }
        }

        return elements;
    }

    // ---- files (NAM models, IRs) ----

    /// <summary>After files were added to a folder, the engine rescans it and the file parameters update.</summary>
    public void RescanFiles(string folder) => Client.RescanFiles(folder);

    // ---- audio ----

    public void Init(float sampleRate) => Client.Init(sampleRate);

    public void SetMaxAudioBufferSize(uint numSamples) => Client.SetMaxAudioBufferSize(numSamples);

    public unsafe void Process(float* input, float* output, uint bufferSize) => Client.Process(input, output, bufferSize);
}
