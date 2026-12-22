using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using PeStalUI.Services;
using Stompbox;

namespace Stage2PresetTests;

/// <summary>
/// Stage 2 preset-robustness harness (vault: "PeStal - Plano Grafo Móvel e Dual Amp" § Stage 2).
/// Tests the REAL PeStalUI EngineService headless (its source files compile into this project):
///   T0  start-up: the constructor's own preset load completes and syncs
///   T1  the presets on disk: DualTest (current model) and Init (legacy slots), file hashes kept honest
///   T2  legacy Stage-1 single amp (AmpS/Tone/Cab chains) migrates to one amp block
///   T3  legacy Stage-1 dual amp (SplitChain AmpA/AmpB) becomes two parallel amp blocks
///   T4  a multi-plugin FxLoop chain splits into one FX block per plugin, chains refilled
///   T5  a single-plugin chain named after something else (chain != plugin id) keeps the effect
///   T6  a garbage plugin id in a chain: the engine skips it, no crash, graph stays valid
///   T7  an empty preset file: no crash, no amp, AddAmp() recovers
///   T8  SetParam lines with spaces in enum values and a quoted missing file: load completes, values sane
///   T9  Save As name handling: spaces, invalid filename chars, reserved names, traversal, length, overwrite
///   T10 delete: file gone, list updated, a remaining preset gets selected, Init/DualTest never touched
///   T11 round-trip: rig -> save -> load another -> reload: identical blocks, graph and parameter values
///   T12 a ghost preset (file removed outside the app): loading it must not destroy the running graph
/// Preset loads need Process running (the ramps only advance there), so a background real-time audio
/// thread runs like the real app. Test presets all carry the "Stage2_" prefix and are removed at the end.
/// </summary>
internal static class Program
{
    const int SampleRate = 48000;
    const uint BufSize = 512;

    static EngineService engine = null!;
    static int failures;
    static volatile bool audioRunning;
    static Thread? audioThread;
    static string presetsFolder = "";
    static (string Name, string Hash)[] protectedPresets = Array.Empty<(string, string)>();
    static HashSet<string> presetsSnapshot = new(StringComparer.OrdinalIgnoreCase);
    static readonly string EvilFilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "evil");
    static bool evilFileExistedBefore;
    static bool evilFileCreated;

    static void Main()
    {
        Console.WriteLine("=== PeStal Stage 2 — preset robustness harness ===");

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        presetsFolder = Path.Combine(appData, "stompbox", "Presets");
        Console.WriteLine($"Presets folder: {presetsFolder}");

        try
        {
            evilFileExistedBefore = File.Exists(EvilFilePath);

            // The two presets that belong to the owner: their files must survive the run untouched
            protectedPresets = new[] { "Init", "DualTest" }
                .Where(File.Exists)
                .Select(n => (n, HashFile(Path.Combine(presetsFolder, n))))
                .ToArray();

            engine = new EngineService();
            engine.Init(SampleRate);
            engine.SetMaxAudioBufferSize(BufSize);

            // Everything in the folder now belongs to the owner; anything the tests add is removed at the end
            presetsSnapshot = new HashSet<string>(
                Directory.GetFiles(presetsFolder).Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);

            StartRealtimeAudio();

            T0_Startup();
            Run("T1  presets on disk", T1_PresetsOnDisk);
            Run("T2  legacy single amp (AmpS/Tone/Cab)", T2_LegacySingle);
            Run("T3  legacy dual amp (AmpA/AmpB)", T3_LegacyDual);
            Run("T4  multi-plugin FxLoop chain", T4_MultiFx);
            Run("T5  chain named after something else", T5_UnknownChainName);
            Run("T6  garbage plugin id", T6_GarbagePlugin);
            Run("T7  empty preset file", T7_EmptyFile);
            Run("T8  spaced enums / quoted file params", T8_SpacedParams);
            Run("T9  Save As name handling", T9_SaveAsNames);
            Run("T10 delete current preset", T10_Delete);
            Run("T11 round-trip", T11_RoundTrip);
            Run("T12 ghost preset", T12_GhostPreset);

            StopRealtimeAudio();
        }
        catch (Exception e)
        {
            Console.WriteLine("HARNESS CRASHED: " + e);
            failures++;
        }
        finally
        {
            Cleanup();
        }

        Console.WriteLine();
        Console.WriteLine(failures == 0
            ? "=== ALL CHECKS PASSED ==="
            : $"=== {failures} CHECK(S) FAILED ===");

        Environment.Exit(failures == 0 ? 0 : 1);
    }

    // ---- T0 ----

    static void T0_Startup()
    {
        Section("T0 — start-up");

        // The constructor picks the first preset and starts loading it; the ramp needs Process (running)
        WaitForPresetLoad();
        engine.SyncFromEngine();

        Check(engine.CurrentPreset != null, $"a preset is selected at start ({engine.CurrentPreset})");
        Note($"blocks after start-up sync: {Describe(engine.Blocks)}");
    }

    // ---- T1 ----

    static void T1_PresetsOnDisk()
    {
        Section("T1 — the presets on disk");

        // DualTest: current model — Delay + Split1/Branch1 amp pair
        if (File.Exists(Path.Combine(presetsFolder, "DualTest")))
        {
            Load("DualTest");

            Check(BlocksAre("Fx:Delay", "Amp:1", "Amp:2"), $"DualTest blocks = [Fx Delay, Amp A, Amp B] ({Describe(engine.Blocks)})");
            Check(engine.Client.GetGlobalChain().Contains("SplitChain Split1 Chain Branch1"), "DualTest graph has the parallel region");
            CheckChainIds("Split1", "NAM_2", "EQ-7_2", "Level_2", "Cabinet_2");
            CheckChainIds("Branch1", "NAM", "EQ-7", "Level", "Cabinet");

            IAudioPlugin? delay = engine.ChainFirstPlugin("Delay");
            Check(delay != null && Math.Abs(ParamOf(delay, "Delay") - 250f) < 0.01f,
                $"DualTest Delay parameter restored ({(delay == null ? float.NaN : ParamOf(delay, "Delay")):0.#} == 250)");
        }
        else Note("DualTest not on disk — skipped");

        // Init: legacy slot topology (Amp/Tonestack/Cabinet + FxLoop) — migrates to one amp block
        if (File.Exists(Path.Combine(presetsFolder, "Init")))
        {
            Load("Init");

            Check(BlocksAre("Amp:1"), $"Init migrates to a single amp block ({Describe(engine.Blocks)})");
            Check(engine.Client.GetGlobalChain().Contains("Chain Amp1"), "Init's graph is the single-amp chain");
            Check(!engine.Client.GetGlobalChain().Contains("Split"), "Init has no split region");

            RigBlock? amp = engine.AmpBlock(1);
            Check(amp != null && amp.AmpNamId == "NAM" && amp.AmpEqId == "EQ-7" && amp.AmpCabId == "Cabinet",
                $"Init reuses its own instances (NAM={amp?.AmpNamId}, EQ={amp?.AmpEqId}, Cab={amp?.AmpCabId})");
            Check(amp != null && amp.AmpLevelId != null, $"Init's amp gained a Level ({amp?.AmpLevelId})");
        }
        else Note("Init not on disk — skipped");
    }

    // ---- T2 ----

    static void T2_LegacySingle()
    {
        Section("T2 — legacy Stage-1 single amp (AmpS/Tone/Cab chains)");

        WriteExternalPreset("Stage2_LegacySingle",
            "SetPreset Stage2_LegacySingle",
            "SetChain Input ",
            "SetChain AmpS NAM ",
            "SetChain Tone EQ-7 ",
            "SetChain Cab Cabinet ",
            "SetChain Output ",
            "EndProgram");

        Load("Stage2_LegacySingle");

        Check(BlocksAre("Amp:1"), $"migrated to one amp block ({Describe(engine.Blocks)})");

        RigBlock? amp = engine.AmpBlock(1);
        Check(amp != null && Canonical(amp), "the amp block is canonical [NAM, EQ-7, Level, Cabinet]");
        Check(amp != null && amp.AmpEqId == "EQ-7" && amp.AmpCabId == "Cabinet", "shared Tone/Cab were consumed into amp A");

        string graph = engine.Client.GetGlobalChain();
        Check(graph.Contains("Chain Amp1") && !graph.Contains("AmpS") && !graph.Contains("Tone") && !graph.Contains("Cab "),
            $"old chain names left the graph ({graph})");
    }

    // ---- T3 ----

    static void T3_LegacyDual()
    {
        Section("T3 — legacy Stage-1 dual amp (SplitChain AmpA/AmpB)");

        WriteExternalPreset("Stage2_LegacyDual",
            "SetPreset Stage2_LegacyDual",
            "SetChain Input ",
            "SetChain AmpA NAM_2 EQ-7_2 Level_2 Cabinet_2 ",
            "SetChain AmpB NAM_3 EQ-7_3 Level_3 Cabinet_3 ",
            "SetChain Output ",
            "EndProgram");

        Load("Stage2_LegacyDual");

        Check(BlocksAre("Amp:1", "Amp:2"), $"two individual amp blocks ({Describe(engine.Blocks)})");
        Check(engine.Client.GetGlobalChain().Contains("SplitChain Split1 Chain Branch1"), "the pair runs in parallel (Split1/Branch1)");

        CheckChainIds("Split1", "NAM_2", "EQ-7_2", "Level_2", "Cabinet_2");
        CheckChainIds("Branch1", "NAM_3", "EQ-7_3", "Level_3", "Cabinet_3");
    }

    // ---- T4 ----

    static void T4_MultiFx()
    {
        Section("T4 — multi-plugin FxLoop chain");

        WriteExternalPreset("Stage2_MultiFx",
            "SetPreset Stage2_MultiFx",
            "SetChain Input ",
            "SetChain FxLoop Delay Reverb ",
            "SetChain Amp1 NAM EQ-7 Level Cabinet ",
            "SetChain Output ",
            "EndProgram");

        Load("Stage2_MultiFx");

        Check(BlocksAre("Fx:Delay", "Fx:Reverb", "Amp:1"), $"each plugin became its own FX block ({Describe(engine.Blocks)})");

        string graph = engine.Client.GetGlobalChain();
        Check(graph.Contains("Chain Delay") && graph.Contains("Chain Reverb") && !graph.Contains("FxLoop"),
            $"chains refilled under the plugin ids ({graph})");

        CheckChainIds("Delay", "Delay");
        CheckChainIds("Reverb", "Reverb");
    }

    // ---- T5 ----

    static void T5_UnknownChainName()
    {
        Section("T5 — single-plugin chain named after something else");

        // A chain whose name is not the plugin id: the block model names FX chains after the plugin id,
        // so the effect must survive the sync (it used to be dropped by the "keep in step" rebuild).
        WriteExternalPreset("Stage2_UnknownChain",
            "SetPreset Stage2_UnknownChain",
            "SetChain Input ",
            "SetChain MyBoost Boost ",
            "SetChain Amp1 NAM EQ-7 Level Cabinet ",
            "SetChain Output ",
            "EndProgram");

        Load("Stage2_UnknownChain");

        Check(BlocksAre("Fx:Boost", "Amp:1"), $"the effect is kept as an FX block ({Describe(engine.Blocks)})");

        string graph = engine.Client.GetGlobalChain();
        Check(graph.Contains("Chain Boost"), $"the chain was renamed to the plugin id ({graph})");
        CheckChainIds("Boost", "Boost");
    }

    // ---- T6 ----

    static void T6_GarbagePlugin()
    {
        Section("T6 — garbage plugin id in a chain");

        WriteExternalPreset("Stage2_Garbage",
            "SetPreset Stage2_Garbage",
            "SetChain Input ",
            "SetChain BadChain NotAPlugin123 ",
            "SetChain Amp1 NAM EQ-7 Level Cabinet ",
            "SetChain Output ",
            "EndProgram");

        Load("Stage2_Garbage");

        Check(BlocksAre("Amp:1"), $"the empty chain produced no block ({Describe(engine.Blocks)})");
        Check(!engine.Client.GetGlobalChain().Contains("BadChain"), "the garbage chain left the graph");
    }

    // ---- T7 ----

    static void T7_EmptyFile()
    {
        Section("T7 — empty preset file");

        WriteExternalPreset("Stage2_Empty"); // no lines at all

        Load("Stage2_Empty");

        Check(engine.AmpCount == 0 && engine.Blocks.Count == 0, $"no blocks, no crash ({Describe(engine.Blocks)})");

        engine.AddAmp();

        Check(engine.AmpCount == 1 && engine.Client.GetGlobalChain().Contains("Chain Amp1"),
            "AddAmp() recovers the rig");
    }

    // ---- T8 ----

    static void T8_SpacedParams()
    {
        Section("T8 — SetParam with spaces in enums / quoted missing file");

        WriteExternalPreset("Stage2_Quoted",
            "SetPreset Stage2_Quoted",
            "SetChain Input ",
            "SetChain Amp1 NAM EQ-7 Level Cabinet ",
            "SetParam NAM Model Helga B 5150 BlockLetter - NoBoost",
            "SetParam Cabinet Impulse \"Nonexistent File.wav\"",
            "SetChain Output ",
            "EndProgram");

        Load("Stage2_Quoted");

        IAudioPlugin? nam = engine.Client.PluginFactory.GetPlugin("NAM");
        PluginParameter? model = nam?.GetParameter("Model");

        if (model != null)
        {
            model.UpdateEnumValues();
            int wanted = Array.FindIndex(model.EnumValues ?? Array.Empty<string>(),
                v => v == "Helga B 5150 BlockLetter - NoBoost");
            Check(wanted >= 0 && Math.Abs(model.Value - wanted) < 0.5f,
                $"the spaced capture name restored (value {model.Value:0} == {wanted})");
        }
        else Note("no NAM Model parameter — skipped");

        IAudioPlugin? cab = engine.Client.PluginFactory.GetPlugin("Cabinet");
        PluginParameter? impulse = cab?.GetParameter("Impulse");
        Check(impulse != null && impulse.Value < 0, $"the missing file param went to -1 ({impulse?.Value})");
    }

    // ---- T9 ----

    static void T9_SaveAsNames()
    {
        Section("T9 — Save As name handling");

        Load("Init"); // a known rig to save from

        (string Input, string Expect)[] cases =
        {
            ("Meu Preset Teste", "Meu_Preset_Teste"),
            ("Bad:Name*With?Chars", "Bad_Name_With_Chars"),
            ("NUL", "NUL_"),
            (@"..\..\evil", "_.._evil"),
        };

        foreach ((string input, string expect) in cases)
        {
            string saved = SaveAs(input);

            Check(saved == expect, $"\"{input}\" -> \"{saved}\" (expected \"{expect}\")");

            if (saved.Length > 0)
            {
                string file = Path.Combine(presetsFolder, saved);
                Check(File.Exists(file), $"the file exists on disk under the returned name");

                if (saved.Contains(".."))
                {
                    // traversal guard: nothing may land outside the Presets folder
                    Check(evilFileExistedBefore || !File.Exists(EvilFilePath), "no file escaped the Presets folder");
                    if (!evilFileExistedBefore && File.Exists(EvilFilePath)) evilFileCreated = true;
                }
            }
        }

        string blank = SaveAs("   ");
        Check(blank.Length == 0, $"a blank name is rejected (\"{blank}\")");

        string longSaved = SaveAs(new string('x', 100));
        Check(longSaved.Length > 0 && longSaved.Length <= 64 && File.Exists(Path.Combine(presetsFolder, longSaved)),
            $"a 100-char name is capped to {longSaved.Length} chars and saved");

        // Overwrite: saving the same name twice keeps one preset (the engine overwrites silently)
        SaveAs("Stage2_Overwrite");
        SaveAs("Stage2_Overwrite");
        Check(engine.Presets.Count(n => n == "Stage2_Overwrite") == 1, "saving the same name twice leaves one preset");

        Note("overwrite of an existing name is silent (engine behaviour) — confirm-vs-rename is an owner decision");
    }

    // ---- T10 ----

    static void T10_Delete()
    {
        Section("T10 — delete the current preset");

        SaveAs("Stage2_Del");
        Load("Stage2_Del");

        Check(engine.CurrentPreset == "Stage2_Del", "Stage2_Del is current");

        engine.DeleteCurrentPreset();
        Settle();

        Check(!File.Exists(Path.Combine(presetsFolder, "Stage2_Del")), "the file is gone");
        Check(!engine.Presets.Contains("Stage2_Del"), "the list no longer holds it");
        Check(engine.CurrentPreset != null, $"a remaining preset is selected after the delete ({engine.CurrentPreset})");
        Check(engine.Blocks.Count > 0, $"the rig survived ({Describe(engine.Blocks)})");

        // A second delete, then confirm the protected files were never touched
        SaveAs("Stage2_Del2");
        Load("Stage2_Del2");
        engine.DeleteCurrentPreset();
        Settle();

        Check(!File.Exists(Path.Combine(presetsFolder, "Stage2_Del2")), "the second test preset is gone too");
        Check(File.Exists(Path.Combine(presetsFolder, "Init")) || protectedPresets.Length == 0, "Init survived");
        Check(File.Exists(Path.Combine(presetsFolder, "DualTest")) || protectedPresets.Length == 0, "DualTest survived");
    }

    // ---- T11 ----

    static void T11_RoundTrip()
    {
        Section("T11 — round-trip: save, load another, reload");

        Load("Init");
        engine.AddAmp();                       // a second amp: parallel pair
        engine.AddFx("Delay");
        engine.MoveBlock(engine.Blocks.Count - 1, -(engine.Blocks.Count - 1)); // Delay to the front

        IAudioPlugin? delay = engine.ChainFirstPlugin("Delay");
        if (delay != null) SetParamValue(delay, "Delay", 375f);

        // The FX instance may carry a numbered id (Delay_2…) when the name was taken earlier in the run
        string fxId = engine.Blocks.First(b => b.Kind == RigBlockKind.Fx).FxPluginId!;

        string saved = SaveAs("Stage2_RoundTrip");
        Check(saved == "Stage2_RoundTrip" && File.Exists(Path.Combine(presetsFolder, saved)), "rig saved");

        Load("Init");
        Check(BlocksAre("Amp:1"), "a different preset loads in between");

        Load("Stage2_RoundTrip");

        Check(BlocksAre("Fx:" + fxId, "Amp:1", "Amp:2"), $"blocks restored ({Describe(engine.Blocks)})");

        string graph = engine.Client.GetGlobalChain();
        Check(graph.Contains("Chain Delay") && graph.Contains("SplitChain Split1 Chain Branch1"), $"graph restored ({graph})");

        delay = engine.ChainFirstPlugin("Delay");
        Check(delay != null && Math.Abs(ParamOf(delay, "Delay") - 375f) < 0.01f,
            $"the Delay parameter survived ({(delay == null ? float.NaN : ParamOf(delay, "Delay")):0.#} == 375)");

        RigBlock? a = engine.AmpBlock(1), b = engine.AmpBlock(2);
        Check(a != null && b != null && Canonical(a) && Canonical(b), "both amps are canonical units");
    }

    // ---- T12 ----

    static void T12_GhostPreset()
    {
        Section("T12 — ghost preset (file removed outside the app)");

        SaveAs("Stage2_Ghost");
        Load("Stage2_Ghost");

        File.Delete(Path.Combine(presetsFolder, "Stage2_Ghost")); // no rescan: the list still holds it

        string graphBefore = engine.Client.GetGlobalChain();
        int blocksBefore = engine.Blocks.Count;

        engine.LoadPreset("Stage2_Ghost"); // stale list entry, file gone
        Settle();

        Check(engine.Client.GetGlobalChain() == graphBefore, "the running graph was not touched");
        Check(engine.Blocks.Count == blocksBefore, "the block list was not touched");
        Note("the stale list entry clears on the next engine rescan (its SavePreset/DeletePreset commands)");
    }

    // ---- harness plumbing ----

    static void Run(string title, Action test)
    {
        try { test(); }
        catch (Exception e) { Check(false, $"{title} threw: {e.GetType().Name}: {e.Message}"); }
    }

    /// <summary>Saves and waits for the load the save may have started (the engine's selection follows the
    /// saved name), so the next step starts from a settled state — rapid saves otherwise pile up refused
    /// loads and leave the engine's current preset behind the client's index.</summary>
    static string SaveAs(string name)
    {
        string saved = engine.SavePresetAs(name);
        WaitForIdle();
        return saved;
    }

    /// <summary>Waits until no ramp runs, loads, waits for the load, syncs the block list (as the app's Refresh does).</summary>
    static void Load(string name)
    {
        WaitForIdle();
        engine.LoadPreset(name);
        if (engine.IsPresetLoading) WaitForPresetLoad();
        engine.SyncFromEngine();
    }

    static void Settle()
    {
        WaitForPresetLoad();
        engine.SyncFromEngine();
    }

    static void WaitForIdle()
    {
        var sw = Stopwatch.StartNew();
        while (engine.IsPresetLoading && sw.ElapsedMilliseconds < 5000)
            Thread.Sleep(25);
    }

    static void WaitForPresetLoad()
    {
        var sw = Stopwatch.StartNew();
        while (engine.IsPresetLoading && sw.ElapsedMilliseconds < 5000)
            Thread.Sleep(25);
        Thread.Sleep(150); // ramp-out/in margin (25 ms each way)
    }

    /// <summary>Writes a preset file from outside the engine, then makes the engine rescan its list.</summary>
    static void WriteExternalPreset(string name, params string[] lines)
    {
        string path = Path.Combine(presetsFolder, name);
        File.WriteAllText(path, string.Join("\r\n", lines) + "\r\n");
        RescanEngine();
    }

    /// <summary>
    /// The engine rescans its Presets folder only in its constructor and in SavePreset/DeletePreset.
    /// Deleting a name that does not exist is a no-op that still triggers the rescan.
    /// </summary>
    static void RescanEngine()
    {
        engine.Client.SendCommand("DeletePreset __Stage2_Rescan__");
        engine.RefreshPresets();
    }

    static void Cleanup()
    {
        audioRunning = false;
        audioThread?.Join(2000);

        try
        {
            // Remove everything the run added (test presets, T9 outputs, engine junk from invalid names)
            foreach (string file in Directory.GetFiles(presetsFolder))
            {
                string name = Path.GetFileName(file);
                if (!presetsSnapshot.Contains(name))
                    File.Delete(file);
            }

            // The traversal test's escapee, if this run created one
            if (evilFileCreated && File.Exists(EvilFilePath)) File.Delete(EvilFilePath);

            RescanEngine();

            foreach ((string name, string hash) in protectedPresets)
            {
                string path = Path.Combine(presetsFolder, name);
                Check(!File.Exists(path) || HashFile(path) == hash, $"the protected preset {name} is untouched");
            }
        }
        catch (Exception e)
        {
            Console.WriteLine("cleanup problem: " + e.Message);
        }
    }

    // ---- assertions and helpers ----

    static bool BlocksAre(params string[] expected)
    {
        string[] actual = engine.Blocks.Select(b =>
            b.Kind == RigBlockKind.Fx ? "Fx:" + b.FxPluginId : "Amp:" + b.AmpSlot).ToArray();
        return actual.SequenceEqual(expected);
    }

    static string Describe(IReadOnlyList<RigBlock> blocks) =>
        blocks.Count == 0 ? "(empty)" : string.Join(" → ", blocks.Select(b =>
            b.Kind == RigBlockKind.Fx ? "Fx:" + b.FxPluginId : "Amp:" + (b.AmpSlot == 2 ? "B" : "A")));

    static bool Canonical(RigBlock amp) =>
        amp.AmpNamId != null && amp.AmpEqId != null && amp.AmpLevelId != null && amp.AmpCabId != null
        && engine.Client.GetChain(amp.AmpChainName ?? "").Select(p => p.Category).SequenceEqual(new[] { "Amp", "EQ", "Dynamics", "Cab" });

    static void CheckChainIds(string chain, params string[] expectedIds)
    {
        List<IAudioPlugin> plugins = engine.GetChain(chain);
        string[] actual = plugins.Select(p => p.ID).ToArray();
        Check(actual.SequenceEqual(expectedIds), $"chain {chain} = [{string.Join(", ", actual)}] (expected [{string.Join(", ", expectedIds)}])");
    }

    static float ParamOf(IAudioPlugin plugin, string name) =>
        plugin.GetParameter(name)?.Value ?? float.NaN;

    static void SetParamValue(IAudioPlugin plugin, string name, float value)
    {
        PluginParameter? param = plugin.GetParameter(name);
        if (param != null) param.Value = value;
    }

    static string HashFile(string path)
    {
        using SHA256 sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(File.ReadAllBytes(path)));
    }

    static void Section(string title)
    {
        Console.WriteLine();
        Console.WriteLine($"--- {title} ---");
    }

    static void Check(bool condition, string label)
    {
        Console.WriteLine((condition ? "[PASS] " : "[FAIL] ") + label);
        if (!condition) failures++;
    }

    static void Note(string label) => Console.WriteLine("[OBS] " + label);

    // ---- real-time audio (needed for preset-load ramps) ----

    static void StartRealtimeAudio()
    {
        audioRunning = true;
        audioThread = new Thread(AudioLoop) { IsBackground = true };
        audioThread.Start();
    }

    static void StopRealtimeAudio()
    {
        audioRunning = false;
        audioThread?.Join(2000);
    }

    static unsafe void AudioLoop()
    {
        float* inBuf = (float*)Marshal.AllocHGlobal((int)BufSize * sizeof(float));
        float* outBuf = (float*)Marshal.AllocHGlobal((int)BufSize * sizeof(float));

        try
        {
            long samplePos = 0;
            var start = Stopwatch.StartNew();

            while (audioRunning)
            {
                for (int s = 0; s < BufSize; s++)
                {
                    inBuf[s] = (float)(Math.Sin(2 * Math.PI * 440.0 * samplePos / SampleRate) * 0.25);
                    samplePos++;
                }

                engine.Process(inBuf, outBuf, BufSize);

                double remainMs = samplePos * 1000.0 / SampleRate - start.Elapsed.TotalMilliseconds;
                if (remainMs > 1) Thread.Sleep((int)(remainMs - 1));
            }
        }
        finally
        {
            Marshal.FreeHGlobal((IntPtr)inBuf);
            Marshal.FreeHGlobal((IntPtr)outBuf);
        }
    }
}