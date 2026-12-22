using AudioPlugSharp;
using AudioPlugSharpUILayout;

namespace SymDsp.AudioPlugSharp;

public abstract class SymDspPlugin<TEffect> : AudioPluginUILayout
    where TEffect : DspEffect, new()
{
    private readonly DspGraph graph;
    private readonly JitDspInstance jit;
    private FloatAudioIOPort monoInput = null!;
    private FloatAudioIOPort stereoOutput = null!;
    private float[] inScratch = Array.Empty<float>();
    private float[] outScratch = Array.Empty<float>();
    private (string Name, AudioPluginParameter Parameter)[] parameters = [];

    protected SymDspPlugin()
    {
        Company = "SymDsp";
        Website = "https://github.com";
        Contact = "";
        PluginName = typeof(TEffect).Name;
        PluginCategory = "Fx";
        PluginVersion = "1.0.0";

        // The effect's full type name, so renaming or moving the effect class changes the ID and DAW sessions
        // lose the plugin. To keep an ID across renames, set PluginID in the derived plugin's constructor.
        // AudioPlugSharp makes the VST3 ID from the FNV-1a hash of this string, the same hash SymDsp used for
        // its numeric IDs before AudioPlugSharp took string IDs: VST3 sessions saved before still find the plugin.
        PluginID = typeof(TEffect).FullName ?? typeof(TEffect).Name;
        //HasUserInterface = false; // Uses DAW host's generic parameter sliders

        // Build and JIT-compile the DSP graph once at plugin startup
        graph = DspCompiler.Build<TEffect>();
        jit = DspCompiler.CompileJit(graph);
    }

    /// <summary>
    /// The longest stretch processed with one set of parameter values while a parameter ramps (host automation,
    /// or a smoothed edit from the editor). Each stretch recomputes the effect's block-rate math, so shorter is
    /// smoother and costs more. 32 samples is 0.67 ms at 48 kHz.
    /// </summary>
    public int RampSubBlockSize { get; set; } = 32;

    public override void Initialize()
    {
        base.Initialize();

        InputPorts = new[] { monoInput = new FloatAudioIOPort("Mono Input", EAudioChannelConfiguration.Mono) };
        OutputPorts = new[] { stereoOutput = new FloatAudioIOPort("Stereo Output", EAudioChannelConfiguration.Stereo) };

        // Auto-register every Param(...) declared in DspEffect.Build()
        foreach (var p in graph.Parameters)
        {
            AddParameter(new AudioPluginParameter
            {
                ID = p.Name,
                Name = p.Name,
                MinValue = p.Min,
                MaxValue = p.Max,
                DefaultValue = p.DefaultValue
            });
        }

        parameters = graph.Parameters.Select(p => (p.Name, GetParameter(p.Name))).ToArray();

        AllocateScratchBuffers(Host.MaxAudioBufferSize);
    }

    /// <summary>
    /// Called when the device opens or its format changes, while nothing processes. Initialize runs before that,
    /// with no device rate known yet, so the effect is prepared here: coefficients, LFO rates and delay buffer sizes
    /// all depend on the rate.
    /// </summary>
    public override void InitializeProcessing()
    {
        base.InitializeProcessing();

        jit.Prepare(Host.SampleRate);
    }

    public override void SetMaxAudioBufferSize(uint maxSamples, EAudioBitsPerSample bitsPerSample)
    {
        AllocateScratchBuffers(maxSamples);

        base.SetMaxAudioBufferSize(maxSamples, bitsPerSample);
    }

    private void AllocateScratchBuffers(uint maxSamples)
    {
        if (inScratch.Length < maxSamples)
        {
            inScratch = new float[maxSamples];
            outScratch = new float[maxSamples];
        }
    }


    /// <summary>
    /// Processes the block in segments that end at the host's parameter change points, so changes land on their
    /// sample. While a parameter ramps toward a change point, each segment is split further into sub-blocks of
    /// RampSubBlockSize samples, each processed with the ramp's value at its middle. With nothing changing, the
    /// block is one segment and one Process call.
    /// </summary>
    public override void Process()
    {
        base.Process();

        ReadOnlySpan<float> inSamples = monoInput.GetAudioBuffer(0);
        Span<float> left = stereoOutput.GetAudioBuffer(0);
        Span<float> right = stereoOutput.GetAudioBuffer(1);
        int length = inSamples.Length;

        int currentSample = 0;

        // At least once, so a block's events are dispatched even when it has no samples.
        do
        {
            int nextSample = Host.ProcessEvents();

            // A host that can't say where the next change is gets the rest of the block in one segment.
            if (nextSample <= currentSample || nextSample > length)
                nextSample = length;

            int maxCount = AnyParameterRamping() ? Math.Max(1, RampSubBlockSize) : nextSample - currentSample;

            for (int start = currentSample; start < nextSample; start += maxCount)
            {
                int count = Math.Min(maxCount, nextSample - start);

                SetParameters(start + (count / 2));

                ProcessRange(inSamples, left, right, start, count);
            }

            currentSample = nextSample;
        }
        while (currentSample < length);
    }

    // A loop, not LINQ: this runs on the audio thread, which shouldn't allocate.
    private bool AnyParameterRamping()
    {
        foreach (var (_, parameter) in parameters)
        {
            if (parameter.NeedInterpolationUpdate)
                return true;
        }

        return false;
    }

    /// <summary>Sets every parameter to its value at a sample of the current block.</summary>
    private void SetParameters(int sampleOffset)
    {
        foreach (var (name, parameter) in parameters)
        {
            double value = parameter.NeedInterpolationUpdate
                ? parameter.GetInterpolatedProcessValue(sampleOffset)
                : parameter.ProcessValue;

            jit.SetParameter(name, value);
        }
    }

    private void ProcessRange(ReadOnlySpan<float> input, Span<float> left, Span<float> right, int start, int count)
    {
        input.Slice(start, count).CopyTo(inScratch);

        jit.Process(inScratch, outScratch, count);

        var output = outScratch.AsSpan(0, count);

        // Effects are mono for now: the output goes to both channels.
        output.CopyTo(left.Slice(start, count));
        output.CopyTo(right.Slice(start, count));
    }
}
