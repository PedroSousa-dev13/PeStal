using System.Numerics;

namespace AudioDsp
{
    /// <summary>
    /// Time stretching and pitch shifting of a recording (AudioDsp/TimeStretcher.h): plays a source held in memory (a whole
    /// song) at a speed, with a pitch shift, in real time, mono or stereo. The pitch shifter's splicing engine, with the
    /// write head moving through the source at the speed. T is float or double. Process() doesn't allocate; Init() does.
    /// </summary>
    public unsafe class TimeStretcher<T> : IDisposable where T : unmanaged, IFloatingPointIeee754<T>
    {
        /// <summary>
        /// The most channels it plays
        /// </summary>
        public const int MaxChannels = 2;

        public const double MinSpeed = 0.25;
        public const double MaxSpeed = 4.0;

        public const double MinWindowMs = 20.0;
        public const double MaxWindowMs = 250.0;

        readonly NativeHandle handle;

        public TimeStretcher()
        {
            Native.CheckSampleType<T>();

            if (typeof(T) == typeof(float))
                handle = Native.Wrap(Native.audiodsp_timestretcher_create_f(), Native.audiodsp_timestretcher_destroy_f);
            else
                handle = Native.Wrap(Native.audiodsp_timestretcher_create_d(), Native.audiodsp_timestretcher_destroy_d);
        }

        /// <summary>
        /// Allocates the buffers and goes to the source's start
        /// </summary>
        public void Init(double sampleRate)
        {
            if (typeof(T) == typeof(float))
                Native.Check(Native.audiodsp_timestretcher_init_f(handle, sampleRate));
            else
                Native.Check(Native.audiodsp_timestretcher_init_d(handle, sampleRate));
        }

        /// <summary>
        /// The playback speed, MinSpeed to MaxSpeed (clamped). Unchanged values are ignored, so it can be set every block.
        /// </summary>
        public double Speed
        {
            get
            {
                if (typeof(T) == typeof(float))
                    return Native.audiodsp_timestretcher_get_speed_f(handle);

                return Native.audiodsp_timestretcher_get_speed_d(handle);
            }

            set
            {
                if (typeof(T) == typeof(float))
                    Native.audiodsp_timestretcher_set_speed_f(handle, value);
                else
                    Native.audiodsp_timestretcher_set_speed_d(handle, value);
            }
        }

        /// <summary>
        /// The pitch shift. Unchanged values are ignored, so it can be set every block.
        /// </summary>
        public void SetSemitones(float semitones)
        {
            if (typeof(T) == typeof(float))
                Native.audiodsp_timestretcher_set_semitones_f(handle, semitones);
            else
                Native.audiodsp_timestretcher_set_semitones_d(handle, semitones);
        }

        /// <summary>
        /// The window the splices work across, MinWindowMs to MaxWindowMs (clamped): longer splices less often, but each
        /// splice jumps further (the beat's timing wanders). 0, the default, follows the speed: 30 ms at speed 1.
        /// </summary>
        public void SetWindowMs(double windowMs)
        {
            if (typeof(T) == typeof(float))
                Native.audiodsp_timestretcher_set_window_ms_f(handle, windowMs);
            else
                Native.audiodsp_timestretcher_set_window_ms_d(handle, windowMs);
        }

        /// <summary>
        /// The source frame being heard, as attacks land: smooth (it doesn't jump at a splice), for following the music.
        /// Setting it goes there; the next Process() starts at that frame.
        /// </summary>
        public double Position
        {
            get
            {
                if (typeof(T) == typeof(float))
                    return Native.audiodsp_timestretcher_get_position_f(handle);

                return Native.audiodsp_timestretcher_get_position_d(handle);
            }

            set
            {
                if (typeof(T) == typeof(float))
                    Native.audiodsp_timestretcher_set_position_f(handle, value);
                else
                    Native.audiodsp_timestretcher_set_position_d(handle, value);
            }
        }

        /// <summary>
        /// Plays a mono source (the whole recording, the same every call) onward into output. Returns the frames played
        /// from inside the source: fewer than output's length at its end (the rest is silence).
        /// </summary>
        public int Process(ReadOnlySpan<T> source, Span<T> output)
        {
            fixed (T* sourceData = source)
            fixed (T* outputData = output)
            {
                T** sources = stackalloc T*[1] { sourceData };
                T** outputs = stackalloc T*[1] { outputData };

                return Process(sources, source.Length, outputs, 1, output.Length);
            }
        }

        /// <summary>
        /// Plays a stereo source (the whole recording, the same every call; both channels the same length) onward into
        /// the outputs (the same length). Returns the frames played from inside the source: fewer at its end.
        /// </summary>
        public int Process(ReadOnlySpan<T> sourceLeft, ReadOnlySpan<T> sourceRight, Span<T> outputLeft, Span<T> outputRight)
        {
            if (sourceRight.Length != sourceLeft.Length)
                throw new ArgumentException("The source channels must have the same length");

            if (outputRight.Length != outputLeft.Length)
                throw new ArgumentException("The outputs must have the same length");

            fixed (T* sourceLeftData = sourceLeft)
            fixed (T* sourceRightData = sourceRight)
            fixed (T* outputLeftData = outputLeft)
            fixed (T* outputRightData = outputRight)
            {
                T** sources = stackalloc T*[2] { sourceLeftData, sourceRightData };
                T** outputs = stackalloc T*[2] { outputLeftData, outputRightData };

                return Process(sources, sourceLeft.Length, outputs, 2, outputLeft.Length);
            }
        }

        int Process(T** sources, int sourceFrames, T** outputs, int numChannels, int numFrames)
        {
            if (numFrames == 0)
                return 0;

            // An empty source has no data pointer: silence
            if (sourceFrames == 0)
                sources = null;

            if (typeof(T) == typeof(float))
                return (int)Native.audiodsp_timestretcher_process_f(handle, (float**)sources, (nuint)sourceFrames, (float**)outputs,
                    (nuint)numChannels, (nuint)numFrames);

            return (int)Native.audiodsp_timestretcher_process_d(handle, (double**)sources, (nuint)sourceFrames, (double**)outputs,
                (nuint)numChannels, (nuint)numFrames);
        }

        public void Dispose()
        {
            handle.Dispose();

            GC.SuppressFinalize(this);
        }
    }
}
