using System.Diagnostics;
using System.Runtime.InteropServices;
using Stompbox;
using StompboxAPI;

namespace Stage0Spike;

/// <summary>
/// Stage 0 spike for the movable rig graph + dual amp upgrade (vault: "PeStal - Plano Grafo Móvel e Dual Amp").
/// Headless harness over the engine API. Tests, in order:
///   T1  default topology + GetGlobalChain introspection (exact string format)
///   T2  arbitrary graph: pre-FX chains + SplitChain dual-amp block with full per-path contents + post-FX
///   T3  graph rebuild: chain reuse by name, orphaned chains (the engine never frees them), ReleasePlugin hygiene
///   T4  preset round-trip: save -> negative load (silent mismatch into orphans) -> topology reconstruction -> load
///   T5  signal + CPU: RMS through the dual graph, per-buffer cost vs the 512/48k period, dual vs single-path cost
/// Preset loads need Process to run (the 25 ms ramps only advance in Process and LoadPreset is refused while a
/// ramp is active), so T4 runs against a background real-time audio thread, like the real app.
/// </summary>
internal static class Program
{
    const string SingleTopology =
        "SetGlobalChain MasterChain MasterIn Chain Input Slot Amp Slot Tonestack Chain FxLoop Slot Cabinet Chain Output MasterChain MasterOut";

    const int SampleRate = 48000;
    const uint SpikeBufferSize = 512;

    static APIClient client = null!;
    static int failures;
    static volatile bool audioRunning;
    static Thread? audioThread;
    static double lastRms;

    // Plugin ids created during the tests (kept for the preset assertions)
    static string boostId = "", delayId = "", reverbId = "", toneId = "";
    static string namAId = "", eqAId = "", lvlAId = "", cabAId = "";
    static string namBId = "", eqBId = "", lvlBId = "", cabBId = "";
    static float impulseAIndex = -1;

    static void Main()
    {
        Console.WriteLine("=== PeStal Stage 0 spike — movable graph + dual amp ===");
        Console.WriteLine($"Engine data path: {Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "stompbox")}");

        try
        {
            WriteSpikeIRs();

            client = new APIClient();
            client.Init(SampleRate);
            // Mandatory before any Process on a graph with a SplitChain region: the engine only sizes its
            // split buffer here (PluginProcessor::SetMaxAudioBufferSize); an empty splitBuffer = access
            // violation on the first split memcpy (the first spike run crashed exactly there).
            client.SetMaxAudioBufferSize(SpikeBufferSize);

            T1_DefaultTopology_Introspection();
            T2_ArbitraryGraph_DualAmpBlock();
            T3_Rebuild_Reuse_Orphans();

            StartRealtimeAudio(); // preset loads need Process running (ramps)
            T4_PresetRoundTrip();
            StopRealtimeAudio();

            T5_Signal_And_Cpu();

            Console.WriteLine();
            Console.WriteLine(failures == 0
                ? "=== ALL CHECKS PASSED ==="
                : $"=== {failures} CHECK(S) FAILED ===");
        }
        catch (Exception e)
        {
            Console.WriteLine("SPIKE CRASHED: " + e);
            failures++;
        }

        Environment.Exit(failures == 0 ? 0 : 1);
    }

    // ---- T1 ----

    static void T1_DefaultTopology_Introspection()
    {
        Section("T1 — default topology + introspection");

        client.SendCommand(SingleTopology);
        client.SendCommand("SetChain MasterIn Tuner Input");
        client.SendCommand("SetChain MasterOut AudioFilePlayer Master");
        client.SetDefaultSlotPlugin("Amp", "NAM");
        client.SetDefaultSlotPlugin("Tonestack", "EQ-7");
        client.SetDefaultSlotPlugin("Cabinet", "Cabinet");
        client.UpdateProgram();

        string graph = client.GetGlobalChain();
        Console.WriteLine("GetGlobalChain: \"" + graph + "\"");

        Check(graph.Contains("Slot Amp"), "graph has Slot Amp");
        Check(graph.Contains("Slot Tonestack"), "graph has Slot Tonestack");
        Check(graph.Contains("Slot Cabinet"), "graph has Slot Cabinet");
        Check(graph.Contains("Chain FxLoop"), "graph has Chain FxLoop");
        Check(!graph.Contains("Split"), "no Split in the default graph");

        // GetGlobalChain mirrors the command syntax exactly: "Split" + "Chain " concatenate to "SplitChain ",
        // so a split element reads "SplitChain <name>" — EngineService.IsDualAmp's Contains("SplitChain") is correct.
        Note("GetGlobalChain format mirrors the command syntax (\"SplitChain <name>\", \"MasterChain <name>\", \"Slot <name>\") — IsDualAmp's \"SplitChain\" match confirmed correct");
    }

    // ---- T2 ----

    static void T2_ArbitraryGraph_DualAmpBlock()
    {
        Section("T2 — arbitrary graph: pre-FX + dual-amp block (full paths) + post-FX");

        // Instances (unique ids come from the factory: NAM_2, EQ-7_2, Level, Cabinet_2, ...)
        IAudioPlugin boost = Create("Boost"); boostId = boost.ID;
        IAudioPlugin delay = Create("Delay"); delayId = delay.ID;
        IAudioPlugin reverb = Create("Reverb"); reverbId = reverb.ID;

        IAudioPlugin namA = Create("NAM"); namAId = namA.ID;
        IAudioPlugin eqA = Create("EQ-7"); eqAId = eqA.ID;
        IAudioPlugin lvlA = Create("Level"); lvlAId = lvlA.ID;
        IAudioPlugin cabA = Create("Cabinet"); cabAId = cabA.ID;

        IAudioPlugin namB = Create("NAM"); namBId = namB.ID;
        IAudioPlugin eqB = Create("EQ-7"); eqBId = eqB.ID;
        IAudioPlugin lvlB = Create("Level"); lvlBId = lvlB.ID;
        IAudioPlugin cabB = Create("Cabinet"); cabBId = cabB.ID;

        Console.WriteLine($"ids: boost={boostId} delay={delayId} reverb={reverbId} | " +
                          $"A: {namAId} {eqAId} {lvlAId} {cabAId} | B: {namBId} {eqBId} {lvlBId} {cabBId}");

        // Pre-FX, then the split region (AmpA main / AmpB parallel), then post-FX. No slots at all:
        // everything lives in chains, which is what the movable-graph model needs.
        client.SendCommand(
            "SetGlobalChain MasterChain MasterIn Chain Input Chain Boost Chain Delay " +
            "SplitChain AmpA Chain AmpB Chain FxLoop Chain Output MasterChain MasterOut");

        client.SendCommand($"SetChain Boost {boostId}");
        client.SendCommand($"SetChain Delay {delayId}");
        client.SendCommand($"SetChain AmpA {namAId} {eqAId} {lvlAId} {cabAId}");
        client.SendCommand($"SetChain AmpB {namBId} {eqBId} {lvlBId} {cabBId}");
        client.SendCommand($"SetChain FxLoop {reverbId}");

        string graph = client.GetGlobalChain();
        Console.WriteLine("GetGlobalChain: \"" + graph + "\"");

        Check(graph.Contains("SplitChain AmpA"), "graph shows the split region at AmpA's position");
        Check(graph.Contains("Chain AmpB"), "graph shows Chain AmpB");
        Check(graph.IndexOf("Chain Boost") < graph.IndexOf("SplitChain AmpA"), "pre-FX sits before the split");
        Check(graph.IndexOf("SplitChain AmpA") < graph.IndexOf("Chain FxLoop"), "post-FX sits after the split");

        Check(client.GetChain("AmpA").Count == 4, "AmpA chain has 4 plugins [NAM, EQ-7, Level, Cabinet]");
        Check(client.GetChain("AmpB").Count == 4, "AmpB chain has 4 plugins");
        Check(client.GetChain("FxLoop").Count == 1, "FxLoop chain has the reverb");

        // Parameters: captures, IRs, blend levels
        SetModel(namA, 0, "A");
        SetModel(namB, 0, "B");

        impulseAIndex = SelectImpulse(cabA, "Spike_IR_A", "A");
        SelectImpulse(cabB, "Spike_IR_Long", "B (long IR — watch the engine's \"trimmed to\" line: Cabinet caps at 2048 samples)");

        SetParam(lvlA, "Volume", 3.0f);
        SetParam(lvlB, "Volume", -9.0f);

        foreach (IAudioPlugin p in client.PluginFactory.Plugins)
            p.Enabled = true;
    }

    // ---- T3 ----

    static void T3_Rebuild_Reuse_Orphans()
    {
        Section("T3 — rebuild: chain reuse, orphans, release hygiene");

        // Rebuild without the pre-FX chains
        client.SendCommand(
            "SetGlobalChain MasterChain MasterIn Chain Input SplitChain AmpA Chain AmpB Chain FxLoop Chain Output MasterChain MasterOut");

        Check(client.GetChain("AmpA").Count == 4, "AmpA contents survived the rebuild (chains are reused by name)");
        Check(client.GetChain("AmpB").Count == 4, "AmpB contents survived the rebuild");

        // The dropped chains are NOT freed (PluginProcessor.cpp SetGlobalChain: "Fixme: not freeing chain
        // elements"): they stay in the lookup, keep their plugins, and silently accept SetChain — but they
        // are out of the graph, so they never process.
        List<IAudioPlugin> orphanBoost = client.GetChain("Boost");
        Note($"orphaned chain \"Boost\" still reachable with {orphanBoost.Count} plugin(s) — not processed, not freed; " +
             "the app must ReleasePlugin what it drops (and never trust a chain's existence as \"in the graph\")");

        // A brand-new chain name is created by the parser on the next rebuild
        IAudioPlugin tone = Create("EQ-7"); toneId = tone.ID;
        client.SendCommand(
            "SetGlobalChain MasterChain MasterIn Chain Input SplitChain AmpA Chain AmpB Chain Tone Chain FxLoop Chain Output MasterChain MasterOut");
        client.SendCommand($"SetChain Tone {toneId}");
        Check(client.GetChain("Tone").Count == 1, "a new chain name (Tone) is created and fillable");

        // Release hygiene for the dropped instances (native + factory), then the graph must stay consistent
        client.SendCommand("ReleasePlugin " + boostId);
        client.PluginFactory.ReleasePlugin(client.PluginFactory.GetPlugin(boostId)!);
        client.SendCommand("ReleasePlugin " + delayId);
        client.PluginFactory.ReleasePlugin(client.PluginFactory.GetPlugin(delayId)!);
        Note("released the orphaned Boost/Delay instances (native ReleasePlugin + factory) — audio continues in T4/T5");

        string graph = client.GetGlobalChain();
        Check(graph.Contains("SplitChain AmpA") && graph.Contains("Chain Tone"), "graph after second rebuild is as sent");
    }

    // ---- T4 ----

    static void T4_PresetRoundTrip()
    {
        Section("T4 — preset round-trip: save, negative load, reconstruction, load");

        string presetName = "SpikeDualStage0";
        client.SendCommand("SavePreset " + presetName);
        client.UpdatePresets();

        string presetFile = Path.Combine(client.PluginPath, "Presets", presetName);
        Check(File.Exists(presetFile), $"preset file written: {presetFile}");

        string[] lines = File.ReadAllLines(presetFile);
        Console.WriteLine("--- preset file ---");
        foreach (string line in lines) Console.WriteLine("| " + line);
        Console.WriteLine("-------------------");

        int Idx(string prefix) => Array.FindIndex(lines, l => l.StartsWith(prefix, StringComparison.Ordinal));

        Check(lines.Any(l => l.StartsWith("SetParam", StringComparison.Ordinal)), "file carries SetParam lines");
        Check(Idx("SetChain Input") >= 0 && Idx("SetChain AmpA") >= 0 && Idx("SetChain AmpB") >= 0 &&
              Idx("SetChain Tone") >= 0 && Idx("SetChain FxLoop") >= 0 && Idx("SetChain Output") >= 0,
              "file has SetChain lines for every non-master element");
        Check(Idx("SetChain Input") < Idx("SetChain AmpA") && Idx("SetChain AmpA") < Idx("SetChain AmpB") &&
              Idx("SetChain AmpB") < Idx("SetChain Tone") && Idx("SetChain Tone") < Idx("SetChain FxLoop"),
              "chain line order encodes the graph order");
        Check(!lines.Any(l => l.StartsWith("SetGlobalChain", StringComparison.Ordinal)),
              "file has NO topology line (confirmed: reconstruction must come from the chain order)");

        // Negative test: single topology, then load anyway. The orphaned AmpA/AmpB chains still exist in the
        // lookup, so SetChain succeeds into them — the load "works" but the graph never routes through it.
        client.SendCommand(SingleTopology);
        client.SendCommand("LoadPreset " + presetName);
        WaitForPresetLoad();

        string graphAfterNegative = client.GetGlobalChain();
        Check(!graphAfterNegative.Contains("Split"), "negative test: graph is single (no split)");
        Check(client.GetChain("AmpA").Count == 4,
              "negative test: AmpA/AmpB were filled as ORPHANS — silent mismatch, no error (why reconstruction is mandatory)");

        // Reconstruct the topology from the file, then load again
        string rebuild = RebuildTopologyFromFile(presetFile);
        Console.WriteLine("reconstructed: " + rebuild);
        client.SendCommand(rebuild);
        client.SendCommand("LoadPreset " + presetName);
        WaitForPresetLoad();

        string graph = client.GetGlobalChain();
        Check(graph.Contains("SplitChain AmpA") && graph.Contains("Chain Tone"), "reconstructed graph is live");
        Check(client.GetChain("AmpA").Count == 4 && client.GetChain("AmpB").Count == 4, "both amp paths refilled");

        float lvlAValue = ParamOf(client.GetChain("AmpA"), lvlAId, "Volume");
        float lvlBValue = ParamOf(client.GetChain("AmpB"), lvlBId, "Volume");
        Check(Math.Abs(lvlAValue - 3.0f) < 0.01f, $"Level A volume restored from preset ({lvlAValue:0.##} == 3)");
        Check(Math.Abs(lvlBValue - (-9.0f)) < 0.01f, $"Level B volume restored from preset ({lvlBValue:0.##} == -9)");

        float impulse = ParamOf(client.GetChain("AmpA"), cabAId, "Impulse");
        Check(Math.Abs(impulse - impulseAIndex) < 0.5f, $"Cabinet A impulse restored ({impulse:0} == {impulseAIndex:0})");
    }

    // ---- T5 ----

    static unsafe void T5_Signal_And_Cpu()
    {
        Section("T5 — signal + CPU");

        Check(lastRms > 0, $"audio ran through the graph during T4 (last RMS {lastRms:0.#######})");
        if (lastRms < 1e-4)
            Note("RMS is very low — a capture/IR may not have loaded; check the engine's stdout above");

        // Raw cost: run buffers as fast as possible (no pacing) and compare against the buffer period
        (double ms, double rms) = Measure(600);
        double periodMs = SpikeBufferSize * 1000.0 / SampleRate;
        Console.WriteLine($"dual graph: {ms:0.###} ms per {SpikeBufferSize}-sample buffer @ {SampleRate} Hz " +
                          $"(period {periodMs:0.##} ms → ~{ms / periodMs * 100:0.#}% of one core's budget per buffer)");
        Check(ms < periodMs, $"one buffer processes inside its period ({ms:0.###} ms < {periodMs:0.##} ms)");

        // Bypass path B for a rough single-vs-dual comparison
        foreach (string id in new[] { namBId, eqBId, lvlBId, cabBId })
        {
            IAudioPlugin? p = client.PluginFactory.GetPlugin(id);
            if (p != null) p.Enabled = false;
        }

        (double msSingle, _) = Measure(300);
        Console.WriteLine($"path B bypassed: {msSingle:0.###} ms per buffer (delta ≈ {(ms - msSingle):0.###} ms for NAM+EQ+Level+Cabinet)");
        Note($"MaxDSPLoad={client.MaxDSPLoad}, MinDSPLoad={client.MinDSPLoad} — the engine only reports DSP load in remote mode " +
             "(ReportDSPLoad is called by ProtocolClient), so PeStalUI cannot show it in-process; measure like this spike does");
    }

    static unsafe (double ms, double rms) Measure(int iterations)
    {
        float* inBuf = (float*)Marshal.AllocHGlobal((int)SpikeBufferSize * sizeof(float));
        float* outBuf = (float*)Marshal.AllocHGlobal((int)SpikeBufferSize * sizeof(float));

        try
        {
            long samplePos = 0;
            double sumSq = 0;
            var sw = Stopwatch.StartNew();

            for (int i = 0; i < iterations; i++)
            {
                for (int s = 0; s < SpikeBufferSize; s++)
                {
                    inBuf[s] = (float)(Math.Sin(2 * Math.PI * 440.0 * samplePos / SampleRate) * 0.25);
                    samplePos++;
                }

                client.Process(inBuf, outBuf, SpikeBufferSize);

                for (int s = 0; s < SpikeBufferSize; s++)
                    sumSq += (double)outBuf[s] * outBuf[s];
            }

            sw.Stop();
            return (sw.Elapsed.TotalMilliseconds / iterations, Math.Sqrt(sumSq / (iterations * (double)SpikeBufferSize)));
        }
        finally
        {
            Marshal.FreeHGlobal((IntPtr)inBuf);
            Marshal.FreeHGlobal((IntPtr)outBuf);
        }
    }

    // ---- real-time audio (needed for preset-load ramps) ----

    static void StartRealtimeAudio()
    {
        audioRunning = true;
        audioThread = new Thread(AudioLoop) { IsBackground = true };
        audioThread.Start();
        Note("real-time audio thread running (sine 440 Hz, 512/48k) — preset loads need Process for their ramps");
    }

    static void StopRealtimeAudio()
    {
        audioRunning = false;
        audioThread?.Join(2000);
    }

    static unsafe void AudioLoop()
    {
        float* inBuf = (float*)Marshal.AllocHGlobal((int)SpikeBufferSize * sizeof(float));
        float* outBuf = (float*)Marshal.AllocHGlobal((int)SpikeBufferSize * sizeof(float));

        try
        {
            long samplePos = 0;
            double sumSq = 0;
            long count = 0;
            var start = Stopwatch.StartNew();

            while (audioRunning)
            {
                for (int s = 0; s < SpikeBufferSize; s++)
                {
                    inBuf[s] = (float)(Math.Sin(2 * Math.PI * 440.0 * samplePos / SampleRate) * 0.25);
                    samplePos++;
                }

                client.Process(inBuf, outBuf, SpikeBufferSize);

                for (int s = 0; s < SpikeBufferSize; s++)
                    sumSq += (double)outBuf[s] * outBuf[s];
                count += SpikeBufferSize;
                lastRms = Math.Sqrt(sumSq / count);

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

    static void WaitForPresetLoad()
    {
        var sw = Stopwatch.StartNew();
        while (client.IsPresetLoading && sw.ElapsedMilliseconds < 5000)
            Thread.Sleep(25);
        Thread.Sleep(150); // ramp-out/in margin (25 ms each way)
    }

    // ---- helpers ----

    static IAudioPlugin Create(string name)
    {
        IAudioPlugin? plugin = client.PluginFactory.CreateNewPlugin(name);
        if (plugin == null) throw new Exception($"could not create a \"{name}\" instance");
        plugin.Enabled = true;
        return plugin;
    }

    static void SetModel(IAudioPlugin nam, int index, string label)
    {
        PluginParameter? model = nam.GetParameter("Model");

        if (model == null)
        {
            Note($"NAM {label}: no \"Model\" parameter");
            return;
        }

        model.UpdateEnumValues();

        if (model.EnumValues == null || model.EnumValues.Length == 0)
        {
            Note($"NAM {label}: no captures in the NAM folder — model left unset");
            return;
        }

        if (index >= model.EnumValues.Length) index = model.EnumValues.Length - 1;
        model.Value = index;
        Console.WriteLine($"NAM {label}: model {index} = \"{model.EnumValues[index]}\" ({model.EnumValues.Length} captures)");
    }

    static float SelectImpulse(IAudioPlugin cab, string fileNamePart, string label)
    {
        PluginParameter? impulse = cab.GetParameter("Impulse");

        if (impulse == null)
        {
            Note($"Cabinet {label}: no \"Impulse\" parameter");
            return -1;
        }

        impulse.UpdateEnumValues();

        string[] values = impulse.EnumValues ?? Array.Empty<string>();
        int index = Array.FindIndex(values, v => v.Contains(fileNamePart, StringComparison.OrdinalIgnoreCase));

        if (index < 0)
        {
            Note($"Cabinet {label}: \"{fileNamePart}\" not in the Cabinets folder ({values.Length} files: {string.Join(", ", values.Take(5))}...)");
            return -1;
        }

        impulse.Value = index;
        Console.WriteLine($"Cabinet {label}: impulse {index} = \"{values[index]}\"");
        return index;
    }

    static void SetParam(IAudioPlugin plugin, string paramName, float value)
    {
        PluginParameter? param = plugin.GetParameter(paramName);

        if (param == null)
        {
            Note($"plugin {plugin.ID}: no \"{paramName}\" parameter (has: {string.Join(", ", plugin.Parameters.Select(p => p.Name))})");
            return;
        }

        param.Value = value;
        Console.WriteLine($"{plugin.ID}.{paramName} = {param.Value} ({param.MinValue}..{param.MaxValue})");
    }

    static float ParamOf(List<IAudioPlugin> chain, string pluginId, string paramName)
    {
        IAudioPlugin? plugin = chain.FirstOrDefault(p => p.ID == pluginId);
        PluginParameter? param = plugin?.GetParameter(paramName);
        return param?.Value ?? float.NaN;
    }

    /// <summary>
    /// Rebuilds the SetGlobalChain command from a preset file's chain/slot lines (their order is the graph
    /// order). AmpA followed by AmpB becomes the split region; everything else is a plain chain/slot.
    /// The spike hardcodes the AmpA/AmpB convention; Stage 1 generalises it.
    /// </summary>
    static string RebuildTopologyFromFile(string presetFile)
    {
        List<string> elements = new();

        foreach (string raw in File.ReadLines(presetFile))
        {
            string line = raw.TrimEnd('\r');
            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length > 1 && parts[0] == "SetChain")
                elements.Add(parts[1] == "AmpA" ? "SplitChain AmpA" : "Chain " + parts[1]);
            else if (parts.Length > 1 && parts[0] == "SetPluginSlot")
                elements.Add("Slot " + parts[1]);
        }

        return "SetGlobalChain MasterChain MasterIn " + string.Join(" ", elements) + " MasterChain MasterOut";
    }

    static void WriteSpikeIRs()
    {
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "stompbox", "Cabinets");
        Directory.CreateDirectory(folder);

        WriteWav(Path.Combine(folder, "Spike_IR_A.wav"), 512);   // short: loads fully
        WriteWav(Path.Combine(folder, "Spike_IR_Long.wav"), 8192); // long: shows the 2048-sample Cabinet cap

        Console.WriteLine($"spike IRs written to {folder} (Spike_IR_A 512 smpl, Spike_IR_Long 8192 smpl)");
    }

    static void WriteWav(string path, int numSamples)
    {
        // 16-bit PCM mono, 48 kHz: a short decaying-noise impulse (good enough to prove the convolver runs)
        var rng = new Random(42);
        short[] data = new short[numSamples];

        for (int i = 0; i < numSamples; i++)
        {
            double decay = Math.Exp(-3.0 * i / numSamples);
            data[i] = (short)(decay * (rng.NextDouble() * 2 - 1) * short.MaxValue * 0.5);
        }

        using var w = new BinaryWriter(File.Create(path));
        w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
        w.Write(36 + data.Length * 2);
        w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
        w.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
        w.Write(16);
        w.Write((short)1);              // PCM
        w.Write((short)1);              // mono
        w.Write(SampleRate);
        w.Write(SampleRate * 2);        // byte rate
        w.Write((short)2);              // block align
        w.Write((short)16);             // bits
        w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
        w.Write(data.Length * 2);

        foreach (short sample in data)
            w.Write(sample);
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
}