using System.Numerics;

namespace AudioDsp
{
    /// <summary>
    /// What a sample's level is, for EnvelopeFollower
    /// </summary>
    public enum EnvelopeDetection
    {
        /// <summary>
        /// |x|: a peak envelope
        /// </summary>
        Absolute = 0,

        /// <summary>
        /// x * x: a power envelope (its square root is an RMS level)
        /// </summary>
        Squared = 1,

        /// <summary>
        /// x as it is, for a level already computed
        /// </summary>
        AsIs = 2
    }

    /// <summary>
    /// Envelope follower (AudioDsp/EnvelopeFollower.h): a one-pole smoother of the input's level, with separate attack
    /// (rising) and release (falling) times, each the time to move 63% of the way to a steady level (0: at once). Takes
    /// blocks: per-sample calls would cost a native call each. T is float or double. Nothing allocates.
    /// </summary>
    public unsafe class EnvelopeFollower<T> : IDisposable where T : unmanaged, IFloatingPointIeee754<T>
    {
        readonly NativeHandle handle;

        public EnvelopeFollower()
        {
            Native.CheckSampleType<T>();

            if (typeof(T) == typeof(float))
                handle = Native.Wrap(Native.audiodsp_envelopefollower_create_f(), Native.audiodsp_envelopefollower_destroy_f);
            else
                handle = Native.Wrap(Native.audiodsp_envelopefollower_create_d(), Native.audiodsp_envelopefollower_destroy_d);
        }

        /// <summary>
        /// Times in milliseconds, at least 0. Keeps the current envelope.
        /// </summary>
        public void Init(double sampleRate, double attackMs, double releaseMs, EnvelopeDetection detection = EnvelopeDetection.Absolute)
        {
            if (typeof(T) == typeof(float))
                Native.Check(Native.audiodsp_envelopefollower_init_f(handle, sampleRate, attackMs, releaseMs, (int)detection));
            else
                Native.Check(Native.audiodsp_envelopefollower_init_d(handle, sampleRate, attackMs, releaseMs, (int)detection));
        }

        /// <summary>
        /// Sets the envelope (0: silence)
        /// </summary>
        public void Reset(T value = default)
        {
            if (typeof(T) == typeof(float))
                Native.audiodsp_envelopefollower_reset_f(handle, *(float*)&value);
            else
                Native.audiodsp_envelopefollower_reset_d(handle, *(double*)&value);
        }

        /// <summary>
        /// The current envelope
        /// </summary>
        public T Value
        {
            get
            {
                if (typeof(T) == typeof(float))
                {
                    float value = Native.audiodsp_envelopefollower_get_value_f(handle);

                    return *(T*)&value;
                }
                else
                {
                    double value = Native.audiodsp_envelopefollower_get_value_d(handle);

                    return *(T*)&value;
                }
            }
        }

        /// <summary>
        /// Follows the block; returns the envelope after its last sample
        /// </summary>
        public T Process(ReadOnlySpan<T> input)
        {
            fixed (T* data = input)
            {
                if (typeof(T) == typeof(float))
                {
                    float value = Native.audiodsp_envelopefollower_process_f(handle, (float*)data, (nuint)input.Length);

                    return *(T*)&value;
                }
                else
                {
                    double value = Native.audiodsp_envelopefollower_process_d(handle, (double*)data, (nuint)input.Length);

                    return *(T*)&value;
                }
            }
        }

        /// <summary>
        /// The envelope after each sample of input, into envelope (the same length; may be the same memory)
        /// </summary>
        public void Process(ReadOnlySpan<T> input, Span<T> envelope)
        {
            if (input.Length != envelope.Length)
                throw new ArgumentException("The input and envelope must have the same length");

            fixed (T* inputData = input)
            fixed (T* envelopeData = envelope)
            {
                if (typeof(T) == typeof(float))
                    Native.audiodsp_envelopefollower_process_envelope_f(handle, (float*)inputData, (float*)envelopeData, (nuint)input.Length);
                else
                    Native.audiodsp_envelopefollower_process_envelope_d(handle, (double*)inputData, (double*)envelopeData, (nuint)input.Length);
            }
        }

        public void Dispose()
        {
            handle.Dispose();

            GC.SuppressFinalize(this);
        }
    }
}
