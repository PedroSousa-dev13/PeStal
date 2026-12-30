using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AudioIOSharp;

namespace PeStalUI.Services;

/// <summary>
/// The audio client AudioIOSharp runs on the device: the device's first input (or the average of inputs 0/1 in
/// stereo mode) feeds the mono engine, trimmed by the calibration setting; the engine's output goes to the first
/// output and is mirrored to the second. Optional 2x/4x oversampling re-inits the engine at the higher rate.
/// No allocations on the audio thread: every buffer is sized once in Prepare / SetOversampling.
/// </summary>
public unsafe class PeStalAudioClient : IAudioClient
{
    readonly EngineService engine;

    float[] inputBuffer = Array.Empty<float>();
    float[] idleBuffer = Array.Empty<float>();
    GCHandle inputHandle;

    float[] upInput = Array.Empty<float>();
    float[] upOutput = Array.Empty<float>();
    GCHandle upInputHandle;
    GCHandle upOutputHandle;

    int maxFrames = 256;
    int sampleRate = 48000;
    int oversampling = 1;

    // ---- A2: lock-free sample tap for the spectrum/waveform (SPSC ring, preallocated, no locks) ----
    const int TapSize = 8192;
    const int TapMask = TapSize - 1;
    readonly float[] tapBuffer = new float[TapSize];
    long tapWrite; // audio thread only
    long tapRead;  // UI thread only

    public PeStalAudioClient(EngineService engine) => this.engine = engine;

    /// <summary>
    /// Copies the latest <paramref name="destination"/>.Length samples (or fewer) from the tap. UI thread only.
    /// Returns the number of samples written. No locks, no allocations.
    /// </summary>
    public int ReadLatest(float[] destination)
    {
        long write = Volatile.Read(ref tapWrite);
        long available = write - tapRead;

        if (available <= 0) return 0;

        int count = (int)Math.Min(destination.Length, Math.Min(available, TapSize));
        long start = write - count;

        for (int i = 0; i < count; i++)
            destination[i] = tapBuffer[(start + i) & TapMask];

        tapRead = write;
        return count;
    }

    // While the stream is stopped, and again when its format changes (not on the audio thread)
    readonly object configuration = new();
    readonly object processing = new();
    volatile bool fadingOut;
    volatile bool silent;
    float envelope = 1;
    volatile int inputChannels = -1;
    public int InputChannels => inputChannels;

    public void Prepare(AudioFormat format)
    {
        lock (configuration)
        lock (processing)
        {
            maxFrames = Math.Max(format.MaxFrames, 16);
            sampleRate = (int)format.SampleRate;
            Configure(UiSettings.Instance.Oversampling);
        }
    }

    void Configure(int factor)
    {
        if (factor is not (1 or 2 or 4)) factor = 1;
        Allocate(factor);
        engine.SetMaxAudioBufferSize((uint)(maxFrames * factor));
        engine.Init((float)(sampleRate * factor));
    }

    public void SetOversampling(int factor)
    {
        lock (configuration)
        {
            if (factor == oversampling) return;
            fadingOut = true;
            try
            {
                // A stopped device will never acknowledge a fade.
                if (inputChannels >= 0) SpinWait.SpinUntil(() => silent, 45);
                lock (processing)
                {
                    envelope = 0;
                    Configure(factor);
                    // Native Init defers rebuilding plugins to the next Process.
                    // Pay that cost here, with silence, before releasing the device.
                    int frames = Math.Min(256, maxFrames) * oversampling;
                    float* zeros = stackalloc float[frames];
                    float* discard = stackalloc float[frames];
                    new Span<float>(zeros, frames).Clear();
                    engine.Process(zeros, discard, (uint)frames);
                }
            }
            finally { fadingOut = false; }
        }
    }

    void Allocate(int factor)
    {
        if (inputHandle.IsAllocated) inputHandle.Free();
        if (upInputHandle.IsAllocated) upInputHandle.Free();
        if (upOutputHandle.IsAllocated) upOutputHandle.Free();

        inputBuffer = new float[maxFrames];
        idleBuffer = new float[maxFrames * factor];
        upInput = factor == 1 ? Array.Empty<float>() : new float[maxFrames * factor];
        upOutput = factor == 1 ? Array.Empty<float>() : new float[maxFrames * factor];

        inputHandle = GCHandle.Alloc(inputBuffer, GCHandleType.Pinned);
        upInputHandle = GCHandle.Alloc(upInput, GCHandleType.Pinned);
        upOutputHandle = GCHandle.Alloc(upOutput, GCHandleType.Pinned);
        oversampling = factor;
    }

    // The audio thread, every block: fill every output, don't allocate, lock or block
    public void Process(in AudioBuffers buffers)
    {
        inputChannels = buffers.InputCount;
        // Never block the device while the control thread reinitializes native DSP.
        if (!Monitor.TryEnter(processing))
        {
            ClearOutputs(buffers);
            return;
        }
        try
        {
            if (buffers.Frames > maxFrames || buffers.Frames > inputBuffer.Length || buffers.Frames <= 0)
                ClearOutputs(buffers);
            else if (buffers.OutputCount == 0)
                Idle(buffers.Frames);
            else
                Render(buffers);
        }
        finally { Monitor.Exit(processing); }
    }

    static void ClearOutputs(in AudioBuffers buffers)
    {
        for (int i = 0; i < buffers.OutputCount; i++) buffers.Output(i).Clear();
    }

    // No device: the internal clock has no channels. The engine still has to turn, or presets would never finish loading
    void Idle(int frames)
    {
        Array.Clear(idleBuffer, 0, frames * oversampling);
        fixed (float* silence = idleBuffer)
            engine.Process(silence, silence, (uint)(frames * oversampling));
    }

    void Render(in AudioBuffers buffers)
    {
        ReadInput(buffers);
        fixed (float* input = inputBuffer)
        {
            float* output = (float*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(buffers.Output(0)));
            int frames = buffers.Frames;

            if (oversampling == 1)
            {
                engine.Process(input, output, (uint)frames);
            }
            else
            {
                fixed (float* upIn = upInput, upOut = upOutput)
                {
                    for (int i = 0; i < frames; i++)
                    {
                        float sample = input[i];

                        for (int j = 0; j < oversampling; j++)
                            upIn[i * oversampling + j] = sample;
                    }

                    engine.Process(upIn, upOut, (uint)(frames * oversampling));

                    for (int i = 0; i < frames; i++)
                    {
                        float sum = 0;

                        for (int j = 0; j < oversampling; j++)
                            sum += upOut[i * oversampling + j];

                        output[i] = sum / oversampling;
                    }
                }
            }

            // The spectrum tap: one memcpy into the preallocated ring, nothing else (A2).
            bool down = fadingOut;
            if (down || envelope < 1)
            {
                float step = 1f / Math.Max(1, sampleRate / 200);
                for (int i = 0; i < frames; i++)
                {
                    envelope = Math.Clamp(envelope + (down ? -step : step), 0f, 1f);
                    output[i] *= envelope;
                }
            }
            silent = envelope == 0;
            long w = tapWrite;
            for (int i = 0; i < frames; i++)
                tapBuffer[(w + i) & TapMask] = output[i];
            Volatile.Write(ref tapWrite, w + frames);
        }

        if (buffers.OutputCount > 1)
            buffers.Output(0).CopyTo(buffers.Output(1));
    }

    void ReadInput(in AudioBuffers buffers)
    {
        UiSettings settings = UiSettings.Instance;
        float trim = (float)Math.Clamp(settings.InputTrim, 0.1, 4.0);
        bool stereo = settings.InputMode == "stereo" && buffers.InputCount > 1;
        int frames = Math.Min(buffers.Frames, inputBuffer.Length);

        if (buffers.InputCount == 0)
        {
            Array.Clear(inputBuffer, 0, frames);
            return;
        }

        if (stereo)
        {
            var left = buffers.Input(0);
            var right = buffers.Input(1);

            for (int i = 0; i < frames; i++)
                inputBuffer[i] = (left[i] + right[i]) * 0.5f * trim;
        }
        else
        {
            var input = buffers.Input(0);

            for (int i = 0; i < frames; i++)
                inputBuffer[i] = input[i] * trim;
        }

        if (frames < inputBuffer.Length)
            Array.Clear(inputBuffer, frames, inputBuffer.Length - frames);
    }
}
