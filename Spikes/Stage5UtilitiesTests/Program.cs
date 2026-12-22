using System.Diagnostics;
using System.Runtime.InteropServices;
using PeStalUI.Services;
using PeStalUI.ViewModels;
using Stompbox;

namespace Stage5UtilitiesTests;

/// <summary>
/// Stage 5 — v1 utilities harness (vault: "PeStal - Plano Tuner Metrónomo e Gates").
/// T0 start-up, T1 tuner pitch + mute, T2 metronome clicks/beat/stop, T3 gate positions + bypass,
/// T4 saved presets never enable the tuner, T5 gates survive a save/load round-trip,
/// T6 an IR recorded at 44.1 kHz is resampled into the 48 kHz session (log check).
/// </summary>
internal static class Program
{
    const int SampleRate = 48000;
    const uint BufSize = 512;

    static EngineService engine = null!;
    static int failures;
    static long samplePos;
    static string presetsFolder = "";
    static string cabinetsFolder = "";
    static string testIrPath = "";

    static void Main()
    {
        Console.WriteLine("=== PeStal Stage 5 — tuner / metronome / gates / IR SRC ===");

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        presetsFolder = Path.Combine(appData, "stompbox", "Presets");
        cabinetsFolder = Path.Combine(appData, "stompbox", "Cabinets");
        testIrPath = Path.Combine(cabinetsFolder, "Stage5_44100.wav");

        try
        {
            engine = new EngineService();
            engine.Init(SampleRate);
            engine.SetMaxAudioBufferSize(BufSize);

            ProcessFor(0.5); // let the constructor's preset ramp finish

            Run("T0 start-up", T0_Startup);
            Run("T1 tuner pitch and mute", T1_Tuner);
            Run("T2 metronome clicks / beat / stop", T2_Metronome);
            Run("T3 gate insertion positions", T3_Gates);
            Run("T4 preset save hygiene", T4_SaveHygiene);
            Run("T5 gates save/load round-trip", T5_GateRoundTrip);
            Run("T6 IR resampling", T6_Resample);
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
        Console.WriteLine(failures == 0 ? "=== ALL CHECKS PASSED ===" : $"=== {failures} CHECK(S) FAILED ===");
        Environment.Exit(failures == 0 ? 0 : 1);
    }

    // ---- checks ----

    static void T0_Startup()
    {
        Section("T0 — start-up");
        engine.SyncFromEngine();

        Check(engine.CurrentPreset != null, $"a preset is selected ({engine.CurrentPreset})");
        Check(engine.Blocks.Count > 0, $"the rig has blocks ({Describe(engine.Blocks)})");

        string graph = engine.Client.GetGlobalChain();
        Check(graph.Contains("MasterIn") && graph.Contains("MasterOut"), "master chains present");
        Console.WriteLine("  graph: " + graph);
    }

    static void T1_Tuner()
    {
        Section("T1 — tuner");

        IAudioPlugin? tuner = engine.Client.PluginFactory.GetPlugin("Tuner");

        if (tuner == null)
        {
            engine.GetChain("MasterIn");
            tuner = engine.Client.PluginFactory.GetPlugin("Tuner");
        }

        Check(tuner != null, "Tuner plugin exists");
        if (tuner == null) return;

        PluginParameter? pitch = tuner.GetParameter("Pitch");
        Check(pitch != null && pitch.IsOutput, "Pitch is an output parameter");

        TunerService tunerService = new(engine);

        tunerService.SetActive(true);
        Check(tunerService.IsActive, "the tuner enables");

        Func<int, float> tone = i => 0.2f * (float)Math.Sin(2 * Math.PI * 440 * (samplePos + i) / SampleRate);
        ProcessFor(0.6, tone);

        float detected = tunerService.ReadPitch();
        Check(Math.Abs(detected - 440) < 20, $"440 Hz detected as {detected:0.0} Hz");

        double muted = ProcessFor(0.15, tone, capture: true);
        tunerService.SetActive(false);

        double unmuted = ProcessFor(0.15, tone, capture: true);
        Check(muted < 0.01, $"rig muted while tuning (peak {muted:0.0000})");
        Check(unmuted > 0.01, $"rig restored after tuning (peak {unmuted:0.0000})");
    }

    static void T2_Metronome()
    {
        Section("T2 — metronome");

        List<IAudioPlugin> masterOut = engine.GetChain("MasterOut");
        IAudioPlugin? metronome = masterOut.FirstOrDefault(p => p.Name == "Metronome");

        Check(metronome != null, "Metronome plugin is in MasterOut");
        if (metronome == null) return;

        PluginParameter? run = metronome.GetParameter("Run");
        PluginParameter? bpm = metronome.GetParameter("BPM");
        PluginParameter? beat = metronome.GetParameter("Beat");

        Check(run != null && bpm != null && beat != null && beat.IsOutput, "Run/BPM/Beat parameters present");
        if (run == null || bpm == null || beat == null) return;

        // The rig itself has a small noise floor (NAM / master); measure it before the click.
        double baseline = ProcessFor(0.3, capture: true);

        bpm.Value = 240;
        run.Value = 1;

        double clicks = ProcessFor(0.6, capture: true);
        Check(clicks > baseline + 0.01, $"clicks audible over the rig's noise floor ({baseline:0.0000} → {clicks:0.000})");
        Check(beat.Value >= 0 && beat.Value <= 3, $"Beat output follows the bar ({beat.Value:0})");

        run.Value = 0;
        ProcessFor(0.2);
        double stopped = ProcessFor(0.3, capture: true);
        Check(stopped <= baseline + 0.005, $"stop returns to the noise floor ({baseline:0.0000} → {stopped:0.0000})");
    }

    static void T3_Gates()
    {
        Section("T3 — gates");

        int before = engine.Blocks.Count;

        engine.AddFxAt("SimpleGate", 0);
        engine.AddFxAt("NoiseGate", engine.Blocks.Count);

        Check(engine.Blocks.Count == before + 2, $"two gate blocks added ({before} → {engine.Blocks.Count})");
        Check(BlockName(engine.Blocks.FirstOrDefault()) == "SimpleGate", "input gate is first in the chain");
        Check(BlockName(engine.Blocks.LastOrDefault()) == "NoiseGate", "post gate is last in the chain");
        Console.WriteLine("  blocks: " + Describe(engine.Blocks));
    }

    static void T4_SaveHygiene()
    {
        Section("T4 — save hygiene");

        engine.Client.SendCommand("SetParam Tuner Enabled 0");
        engine.SavePresetAs("Stage5_Hygiene");

        string file = Path.Combine(presetsFolder, "Stage5_Hygiene");
        Check(File.Exists(file), "the test preset was written");

        if (!File.Exists(file)) return;

        string text = File.ReadAllText(file);

        // Master chains (MasterIn / MasterOut) are excluded from DumpProgram(false): the tuner and the
        // metronome are pinned utilities, so a preset cannot carry their enabled/running state at all.
        Check(!text.Contains("Tuner Enabled", StringComparison.OrdinalIgnoreCase)
              && !text.Contains("Metronome", StringComparison.OrdinalIgnoreCase),
            "preset excludes the master-chain utilities (no muted rig or auto-click on load)");
    }

    static void T5_GateRoundTrip()
    {
        Section("T5 — gates save/load round-trip");

        engine.SavePresetAs("Stage5_Gates");

        // SavePresetAs refreshes the list, and SetSelectedPreset kicks off a load as a side effect
        // (Stage 2 finding). Wait for it before issuing another load or it is refused.
        WaitForLoad();

        string? original = engine.CurrentPreset;
        engine.LoadPreset("Init");
        WaitForLoad();
        engine.SyncFromEngine();
        Check(BlockName(engine.Blocks.FirstOrDefault()) != "SimpleGate", "loading Init drops the gates");

        engine.LoadPreset("Stage5_Gates");
        WaitForLoad();
        engine.SyncFromEngine();
        Check(BlockName(engine.Blocks.FirstOrDefault()) == "SimpleGate", "input gate restored on load");
        Check(BlockName(engine.Blocks.LastOrDefault()) == "NoiseGate", "post gate restored on load");

        if (original != null && engine.Presets.Contains(original))
        {
            engine.LoadPreset(original);
            WaitForLoad();
            engine.SyncFromEngine();
        }
    }

    static void T6_Resample()
    {
        Section("T6 — IR resampling (44.1 kHz file in a 48 kHz session)");

        if (!File.Exists(testIrPath))
        {
            Console.WriteLine("  SKIP: run the harness with Stage5_44100.wav in the Cabinets folder");
            return;
        }

        engine.Client.RescanFiles(cabinetsFolder);

        RigBlock? amp = engine.AmpBlock(1);
        IAudioPlugin? cab = amp == null ? null : engine.Client.PluginFactory.GetPlugin(amp.AmpCabId);
        PluginParameter? impulse = cab?.GetParameter("Impulse");

        if (impulse == null)
        {
            Console.WriteLine("  SKIP: no Cabinet plugin in the rig");
            return;
        }

        impulse.UpdateEnumValues();
        string?[] values = impulse.EnumValues ?? Array.Empty<string>();
        int index = Array.FindIndex(values, v => v != null && v.Contains("Stage5_44100", StringComparison.OrdinalIgnoreCase));

        Check(index >= 0, "the 44.1 kHz IR is listed after RescanFiles");

        if (index < 0) return;

        impulse.Value = index;
        ProcessFor(0.1);

        Console.WriteLine("  See the engine log line 'IR size: 44100 trimmed to: N' — N must be ≈ 48000");
    }

    // ---- helpers ----

    static string? BlockName(RigBlock? block)
    {
        if (block == null || block.FxPluginId == null) return null;

        return engine.Client.PluginFactory.GetPlugin(block.FxPluginId)?.Name;
    }

    static string Describe(IEnumerable<RigBlock> blocks) =>
        string.Join(" → ", blocks.Select(b => b.Kind == RigBlockKind.Amp ? $"AMP {b.AmpSlot}" : BlockName(b) ?? "?"));

    /// <summary>Preset loads run on the engine's own thread; Process drives the ramp-out/in. Wait for both.</summary>
    static void WaitForLoad()
    {
        Stopwatch watch = Stopwatch.StartNew();

        while (engine.IsPresetLoading && watch.ElapsedMilliseconds < 5000)
        {
            ProcessFor(0.05);
            Thread.Sleep(10);
        }

        ProcessFor(0.2); // ramp margin before the app-side sync
    }

    /// <summary>Manual Process loop (Stage 0 pattern): advances ramps and runs the DSP without an audio device.</summary>
    static unsafe double ProcessFor(double seconds, Func<int, float>? signal = null, bool capture = false)
    {
        int buffers = (int)(seconds * SampleRate / BufSize);
        double peak = 0;
        float* input = (float*)Marshal.AllocHGlobal((int)BufSize * sizeof(float));
        float* output = (float*)Marshal.AllocHGlobal((int)BufSize * sizeof(float));

        try
        {
            for (int b = 0; b < buffers; b++)
            {
                for (int i = 0; i < BufSize; i++)
                    input[i] = signal == null ? 0 : signal(i + b * (int)BufSize);

                samplePos += BufSize;
                engine.Client.Process(input, output, BufSize);

                if (!capture) continue;

                for (int i = 0; i < BufSize; i++)
                    peak = Math.Max(peak, Math.Abs(output[i]));
            }
        }
        finally
        {
            Marshal.FreeHGlobal((nint)input);
            Marshal.FreeHGlobal((nint)output);
        }

        return peak;
    }

    static void Run(string name, Action test)
    {
        Console.WriteLine();
        try
        {
            test();
        }
        catch (Exception e)
        {
            Console.WriteLine($"  !! {name} threw: {e.Message}");
            failures++;
        }
    }

    static void Section(string text) => Console.WriteLine("-- " + text);

    static void Check(bool condition, string description)
    {
        Console.WriteLine((condition ? "  OK   " : "  FAIL ") + description);
        if (!condition) failures++;
    }

    static void Cleanup()
    {
        foreach (string file in Directory.GetFiles(presetsFolder, "Stage5_*"))
        {
            try { File.Delete(file); } catch { /* best effort */ }
        }

        if (File.Exists(testIrPath))
        {
            try { File.Delete(testIrPath); } catch { /* best effort */ }
        }

        Console.WriteLine("Cleanup: Stage5_ test presets/IR removed");
    }
}