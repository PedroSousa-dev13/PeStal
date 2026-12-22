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
    public void Prepare(AudioFormat format)
    {
        maxFrames = Math.Max(format.MaxFrames, 16);
        sampleRate = (int)format.SampleRate;
        int factor = Math.Clamp(UiSettings.Instance.Oversampling, 1, 4);
        if (factor is not (1 or 2 or 4)) factor = 1;

        Allocate(factor);

        engine.SetMaxAudioBufferSize((uint)(maxFrames * factor));
        engine.Init((float)(sampleRate * factor));
    }

    /// <summary>Changes the oversampling factor off the audio thread and re-inits the engine.</summary>
    public void SetOversampling(int factor)
    {
        if (factor is not (1 or 2 or 4)) factor = 1;
        if (factor == oversampling) return;

        Allocate(factor);

        engine.SetMaxAudioBufferSize((uint)(maxFrames * factor));
        engine.Init((float)(sampleRate * factor));
    }

    void Allocate(int factor)
    {
        if (inputHandle.IsAllocated) inputHandle.Free();
        if (upInputHandle.IsAllocated) upInputHandle.Free();
        if (upOutputHandle.IsAllocated) upOutputHandle.Free();

        inputBuffer = new float[maxFrames];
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
        if (buffers.OutputCount == 0)
        {
            // Nothing to play; still read the input so the engine's state (tuner's pitch, meters) keeps moving
            ReadInput(buffers);
            return;
        }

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
