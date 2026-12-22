using System.Diagnostics;
using System.Runtime.InteropServices;
using Stompbox;
using StompboxAPI;

namespace Stage3VstSpike;

/// <summary>
/// Stage 3 spike for the VST3 host: creates the engine's VstHost plugin, points its "Plugin" file parameter at
/// the DuFFuL .vst3 bundle in the VST3 folder, puts it in a chain, re-reads the parameter list (the hosted
/// plugin's parameters should appear) and pushes a sine through the rig to prove the audio flows.
/// </summary>
internal static class Program
{
    const int SampleRate = 48000;
    const uint BufSize = 512;

    static unsafe void Main(string[] args)
    {
        Console.WriteLine("=== PeStal Stage 3 spike — VST3 host ===");
        Console.WriteLine($"Data path: {Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "stompbox")}");

        try
        {
            APIClient client = new();
            client.Init(SampleRate);
            client.SetMaxAudioBufferSize(BufSize);

            if (args.Contains("micsim"))
            {
                IAudioPlugin? mic = client.PluginFactory.CreateNewPlugin("MicSim");

                if (mic == null)
                {
                    Console.WriteLine("FAIL: no MicSim");
                    Environment.Exit(1);
                    return;
                }

                Console.WriteLine($"MicSim params: {string.Join(", ", mic.Parameters.Select(p => p.Name))}");

                client.SendCommand("SetGlobalChain MasterChain MasterIn Chain Input Chain Mic Chain Output MasterChain MasterOut");
                client.SendCommand($"SetChain Mic {mic.ID}");
                client.UpdateProgram();

                float* micInBuf = (float*)Marshal.AllocHGlobal((int)BufSize * sizeof(float));
                float* micOutBuf = (float*)Marshal.AllocHGlobal((int)BufSize * sizeof(float));

                double MeasureRms(Action setup)
                {
                    setup();
                    long pos = 0;
                    double sum = 0;
                    const int iterations = 240;
                    var rng = new Random(42);

                    for (int i = 0; i < iterations; i++)
                    {
                        for (int s = 0; s < BufSize; s++)
                        {
                            micInBuf[s] = (float)(rng.NextDouble() * 2 - 1) * 0.3f; // broadband: the tone tilt shows in RMS
                            pos++;
                        }

                        client.Process(micInBuf, micOutBuf, BufSize);

                        for (int s = 0; s < BufSize; s++)
                            sum += (double)micOutBuf[s] * micOutBuf[s];
                    }

                    return Math.Sqrt(sum / (iterations * (double)BufSize));
                }

                double bright = MeasureRms(() =>
                {
                    mic.GetParameter("Mic A Angle")!.Value = 0;
                    mic.GetParameter("Mic A Distance")!.Value = 0;
                    mic.GetParameter("Mic A Position")!.Value = 0; // centre: bright
                    mic.GetParameter("Mic Blend")!.Value = 0; // only mic A varies
                });

                double dark = MeasureRms(() =>
                {
                    mic.GetParameter("Mic A Angle")!.Value = 1;
                    mic.GetParameter("Mic A Distance")!.Value = 1;
                    mic.GetParameter("Mic A Position")!.Value = 1; // edge: dark + proximity
                });

                Console.WriteLine($"bright (centre, on-axis) RMS {bright:0.####}; dark (edge, off-axis) RMS {dark:0.####}");
                Console.WriteLine(dark < bright
                    ? "=== MicSim responds to placement ==="
                    : "=== FAIL: placement does not change the tone ===");

                Marshal.FreeHGlobal((IntPtr)micInBuf);
                Marshal.FreeHGlobal((IntPtr)micOutBuf);
                return;
            }

            IAudioPlugin? vst = client.PluginFactory.CreateNewPlugin("VstHost");

            if (vst == null)
            {
                Console.WriteLine("FAIL: could not create VstHost");
                Environment.Exit(1);
                return;
            }

            Console.WriteLine($"created {vst.ID}, params: {string.Join(", ", vst.Parameters.Select(p => p.Name))}");

            PluginParameter? pluginParam = vst.GetParameter("Plugin");

            if (pluginParam == null)
            {
                Console.WriteLine("FAIL: no Plugin parameter");
                Environment.Exit(1);
                return;
            }

            pluginParam.UpdateEnumValues();

            string[] files = pluginParam.EnumValues ?? Array.Empty<string>();
            Console.WriteLine($"VST3 folder: {string.Join(" | ", files)}");

            if (files.Length == 0)
            {
                Console.WriteLine("FAIL: no .vst3 in the folder");
                Environment.Exit(1);
                return;
            }

            pluginParam.Value = 0; // the engine loads the plugin on this (control) thread

            client.SendCommand("SetGlobalChain MasterChain MasterIn Chain Input Chain Vst Chain Output MasterChain MasterOut");
            client.SendCommand($"SetChain Vst {vst.ID}");
            client.UpdateProgram();

            // Re-fetch the chain: the wrapper re-reads the parameter list, now including the hosted plugin's
            List<IAudioPlugin> chain = client.GetChain("Vst");
            IAudioPlugin hosted = chain.Count > 0 ? chain[0] : vst;

            Console.WriteLine($"after load: {hosted.Parameters.Count} parameters");

            if (args.Contains("dump"))
            {
                string dumpPath = Path.Combine(AppContext.BaseDirectory, "vst3_params.txt");
                File.WriteAllLines(dumpPath, hosted.Parameters.Select(p =>
                    $"{p.Name}\t[{p.MinValue}..{p.MaxValue}]\t{p.ParameterType}"));
                Console.WriteLine($"dumped all parameters to {dumpPath}");
                return;
            }

            foreach (PluginParameter p in hosted.Parameters.Take(20))
                Console.WriteLine($"  - {p.Name} [{p.MinValue}..{p.MaxValue}]");

            if (hosted.Parameters.Count <= 1)
            {
                Console.WriteLine("FAIL: the hosted plugin exposed no parameters (check the engine log above)");
                Environment.Exit(1);
                return;
            }

            // A sine through the rig
            float* inBuf = (float*)Marshal.AllocHGlobal((int)BufSize * sizeof(float));
            float* outBuf = (float*)Marshal.AllocHGlobal((int)BufSize * sizeof(float));

            long pos = 0;
            double sum = 0;
            const int iterations = 480;
            var sw = Stopwatch.StartNew();

            for (int i = 0; i < iterations; i++)
            {
                for (int s = 0; s < BufSize; s++)
                {
                    inBuf[s] = (float)(Math.Sin(2 * Math.PI * 220.0 * pos / SampleRate) * 0.3);
                    pos++;
                }

                client.Process(inBuf, outBuf, BufSize);

                for (int s = 0; s < BufSize; s++)
                    sum += (double)outBuf[s] * outBuf[s];
            }

            sw.Stop();

            double rms = Math.Sqrt(sum / (iterations * (double)BufSize));

            Console.WriteLine($"RMS {rms:0.#######}, {sw.Elapsed.TotalMilliseconds / iterations:0.###} ms per {BufSize}-sample buffer");
            Console.WriteLine(rms > 1e-4
                ? "=== SIGNAL OK — the DuFFuL amp is inside the PeStal rig ==="
                : "=== SILENT — check the engine log above ===");

            Marshal.FreeHGlobal((IntPtr)inBuf);
            Marshal.FreeHGlobal((IntPtr)outBuf);
        }
        catch (Exception e)
        {
            Console.WriteLine("SPIKE CRASHED: " + e);
            Environment.Exit(1);
        }
    }
}