using System.Numerics;

namespace AudioDsp
{
    /// <summary>
    /// The resampler's filter (AudioDsp/Resampler.h's ResamplerOptions)
    /// </summary>
    public readonly record struct ResamplerOptions(double TransitionBand, double AttenuationDb, bool MinimumPhase)
    {
        /// <summary>
        /// For files: linear phase (every frequency delayed alike: trim GetLatencySamples() off the start), flat to
        /// 20.9 kHz at 44.1 kHz, 110 dB
        /// </summary>
        public static ResamplerOptions Default => new(0.05, 110, false);

        /// <summary>
        /// For real time: minimum phase (a few samples' delay), flat to 19.8 kHz at 44.1 kHz, 100 dB
        /// </summary>
        public static ResamplerOptions RealTime => new(0.1, 100, true);
    }

    /// <summary>
    /// Streaming sample-rate conversion of one channel by polyphase windowed-sinc filtering (AudioDsp/Resampler.h): each
    /// Process() gives the output samples its input completes. T is float or double. Process() doesn't allocate; Init()
    /// does.
    /// </summary>
    public unsafe class Resampler<T> : IDisposable where T : unmanaged, IFloatingPointIeee754<T>
    {
        readonly NativeHandle handle;

        public Resampler()
        {
            Native.CheckSampleType<T>();

            if (typeof(T) == typeof(float))
                handle = Native.Wrap(Native.audiodsp_resampler_create_f(), Native.audiodsp_resampler_destroy_f);
            else
                handle = Native.Wrap(Native.audiodsp_resampler_create_d(), Native.audiodsp_resampler_destroy_d);
        }

        /// <summary>
        /// Allocates. maxInputBlock: the most input samples Process() takes in one pass (more are taken in pieces).
        /// </summary>
        public void Init(double inputRate, double outputRate, int maxInputBlock, ResamplerOptions options)
        {
            if (maxInputBlock <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxInputBlock));

            int minimumPhase = options.MinimumPhase ? 1 : 0;

            if (typeof(T) == typeof(float))
                Native.Check(Native.audiodsp_resampler_init_f(handle, inputRate, outputRate, (nuint)maxInputBlock, options.TransitionBand,
                    options.AttenuationDb, minimumPhase));
            else
                Native.Check(Native.audiodsp_resampler_init_d(handle, inputRate, outputRate, (nuint)maxInputBlock, options.TransitionBand,
                    options.AttenuationDb, minimumPhase));
        }

        /// <summary>
        /// Back to silence, as after Init()
        /// </summary>
        public void Reset()
        {
            if (typeof(T) == typeof(float))
                Native.audiodsp_resampler_reset_f(handle);
            else
                Native.audiodsp_resampler_reset_d(handle);
        }

        /// <summary>
        /// The most output samples Process() gives for inputCount input samples
        /// </summary>
        public int GetMaxOutputSamples(int inputCount)
        {
            if (typeof(T) == typeof(float))
                return (int)Native.audiodsp_resampler_get_max_output_samples_f(handle, (nuint)inputCount);

            return (int)Native.audiodsp_resampler_get_max_output_samples_d(handle, (nuint)inputCount);
        }

        /// <summary>
        /// The delay from input to output, in output samples (for minimum phase, at low frequencies)
        /// </summary>
        public double GetLatencySamples()
        {
            if (typeof(T) == typeof(float))
                return Native.audiodsp_resampler_get_latency_samples_f(handle);

            return Native.audiodsp_resampler_get_latency_samples_d(handle);
        }

        /// <summary>
        /// Converts input, writing the output samples it completes to the start of output (room for
        /// GetMaxOutputSamples(input.Length)), and returns how many
        /// </summary>
        public int Process(ReadOnlySpan<T> input, Span<T> output)
        {
            if (input.Length == 0)
                return 0;

            nuint produced = 0;

            fixed (T* inputData = input)
            fixed (T* outputData = output)
            {
                if (typeof(T) == typeof(float))
                    Native.Check(Native.audiodsp_resampler_process_f(handle, (float*)inputData, (nuint)input.Length, (float*)outputData,
                        (nuint)output.Length, &produced));
                else
                    Native.Check(Native.audiodsp_resampler_process_d(handle, (double*)inputData, (nuint)input.Length, (double*)outputData,
                        (nuint)output.Length, &produced));
            }

            return (int)produced;
        }

        public void Dispose()
        {
            handle.Dispose();

            GC.SuppressFinalize(this);
        }
    }
}
