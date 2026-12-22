using System.Numerics;

namespace AudioDsp
{
    /// <summary>
    /// The delay buffer the pitch shifter's read tap drifts across: the lowest note it holds a full period of, against
    /// how often it splices. 20 ms suits guitar, 30 ms (the default) bass.
    /// </summary>
    public enum PitchShifterWindow
    {
        Ms20 = 0,
        Ms30 = 1,
        Ms40 = 2,
        Ms60 = 3
    }

    /// <summary>
    /// Polyphonic pitch shifter (AudioDsp/PitchShifter.h): a correlation-spliced delay line, for mono or stereo. T is
    /// float or double. Process() doesn't allocate; all calls are for the audio thread, Init() included.
    /// </summary>
    public unsafe class PitchShifter<T> : IDisposable where T : unmanaged, IFloatingPointIeee754<T>
    {
        /// <summary>
        /// The most channels it shifts
        /// </summary>
        public const int MaxChannels = 2;

        readonly NativeHandle handle;

        public PitchShifter()
        {
            Native.CheckSampleType<T>();

            if (typeof(T) == typeof(float))
                handle = Native.Wrap(Native.audiodsp_pitchshifter_create_f(), Native.audiodsp_pitchshifter_destroy_f);
            else
                handle = Native.Wrap(Native.audiodsp_pitchshifter_create_d(), Native.audiodsp_pitchshifter_destroy_d);
        }

        /// <summary>
        /// Sizes the buffers for the largest window at this rate and restarts the engine
        /// </summary>
        public void Init(double sampleRate)
        {
            if (typeof(T) == typeof(float))
                Native.Check(Native.audiodsp_pitchshifter_init_f(handle, sampleRate));
            else
                Native.Check(Native.audiodsp_pitchshifter_init_d(handle, sampleRate));
        }

        /// <summary>
        /// Clears the buffers and fades the shift back in once the tap has audio under it
        /// </summary>
        public void Reset()
        {
            if (typeof(T) == typeof(float))
                Native.audiodsp_pitchshifter_reset_f(handle);
            else
                Native.audiodsp_pitchshifter_reset_d(handle);
        }

        /// <summary>
        /// The shift. Unchanged values are ignored, so it can be set every block.
        /// </summary>
        public void SetSemitones(float semitones)
        {
            if (typeof(T) == typeof(float))
                Native.audiodsp_pitchshifter_set_semitones_f(handle, semitones);
            else
                Native.audiodsp_pitchshifter_set_semitones_d(handle, semitones);
        }

        public void SetWindow(PitchShifterWindow window)
        {
            if (typeof(T) == typeof(float))
                Native.Check(Native.audiodsp_pitchshifter_set_window_f(handle, (int)window));
            else
                Native.Check(Native.audiodsp_pitchshifter_set_window_d(handle, (int)window));
        }

        /// <summary>
        /// The shifted signal's share of the output: 0 is dry (held by the shifter's minimum delay), 1 pure shift
        /// </summary>
        public void SetMix(float mix)
        {
            if (typeof(T) == typeof(float))
                Native.audiodsp_pitchshifter_set_mix_f(handle, mix);
            else
                Native.audiodsp_pitchshifter_set_mix_d(handle, mix);
        }

        /// <summary>
        /// The read tap's mean delay for the current window, in samples
        /// </summary>
        public int GetLatencySamples()
        {
            if (typeof(T) == typeof(float))
                return (int)Native.audiodsp_pitchshifter_get_latency_samples_f(handle);

            return (int)Native.audiodsp_pitchshifter_get_latency_samples_d(handle);
        }

        /// <summary>
        /// Shifts one channel. input and output have the same length and may be the same memory.
        /// </summary>
        public void Process(ReadOnlySpan<T> input, Span<T> output)
        {
            if (input.Length != output.Length)
                throw new ArgumentException("The input and output must have the same length");

            fixed (T* inputData = input)
            fixed (T* outputData = output)
            {
                T** inputs = stackalloc T*[1] { inputData };
                T** outputs = stackalloc T*[1] { outputData };

                Process(inputs, outputs, 1, input.Length);
            }
        }

        /// <summary>
        /// Shifts a stereo pair together (one tap position, so the image doesn't smear). All four have the same
        /// length; each output may be the same memory as its input.
        /// </summary>
        public void Process(ReadOnlySpan<T> inputLeft, ReadOnlySpan<T> inputRight, Span<T> outputLeft, Span<T> outputRight)
        {
            int length = inputLeft.Length;

            if ((inputRight.Length != length) || (outputLeft.Length != length) || (outputRight.Length != length))
                throw new ArgumentException("The inputs and outputs must have the same length");

            fixed (T* inputLeftData = inputLeft)
            fixed (T* inputRightData = inputRight)
            fixed (T* outputLeftData = outputLeft)
            fixed (T* outputRightData = outputRight)
            {
                T** inputs = stackalloc T*[2] { inputLeftData, inputRightData };
                T** outputs = stackalloc T*[2] { outputLeftData, outputRightData };

                Process(inputs, outputs, 2, length);
            }
        }

        void Process(T** inputs, T** outputs, int numChannels, int numFrames)
        {
            if (numFrames == 0)
                return;

            if (typeof(T) == typeof(float))
                Native.audiodsp_pitchshifter_process_f(handle, (float**)inputs, (float**)outputs, (nuint)numChannels, (nuint)numFrames);
            else
                Native.audiodsp_pitchshifter_process_d(handle, (double**)inputs, (double**)outputs, (nuint)numChannels, (nuint)numFrames);
        }

        public void Dispose()
        {
            handle.Dispose();

            GC.SuppressFinalize(this);
        }
    }
}
