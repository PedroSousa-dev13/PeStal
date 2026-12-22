using System.Numerics;
using System.Runtime.InteropServices;

namespace AudioDsp
{
    /// <summary>
    /// A candidate pitch from PitchDetector.DetectPeaks(): an autocorrelation peak
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PitchPeak<T> where T : unmanaged, IFloatingPointIeee754<T>
    {
        /// <summary>
        /// In Hz
        /// </summary>
        public T Frequency;

        /// <summary>
        /// The autocorrelation at the peak: the sum of x[n] * x[n + period] over the window. It grows with level, so a
        /// threshold on it is also a loudness gate.
        /// </summary>
        public T Correlation;

        /// <summary>
        /// Correlation over the window's energy (the sum of x[n] squared): 1 is a perfect repeat
        /// </summary>
        public T Clarity;
    }

    /// <summary>
    /// Monophonic pitch detector (AudioDsp/PitchDetector.h): autocorrelation by FFT. T is float or double. Init()
    /// allocates; DetectPitch() and DetectPeaks() don't. DetectPitch() always finds a pitch, noise included, so callers
    /// gate it; DetectPeaks() gives every candidate, for callers that choose among them.
    /// </summary>
    public unsafe class PitchDetector<T> : IDisposable where T : unmanaged, IFloatingPointIeee754<T>
    {
        readonly NativeHandle handle;

        public PitchDetector()
        {
            Native.CheckSampleType<T>();

            if (typeof(T) == typeof(float))
                handle = Native.Wrap(Native.audiodsp_pitchdetector_create_f(), Native.audiodsp_pitchdetector_destroy_f);
            else
                handle = Native.Wrap(Native.audiodsp_pitchdetector_create_d(), Native.audiodsp_pitchdetector_destroy_d);
        }

        /// <summary>
        /// windowSize: the samples each detection looks at, at least two periods of the lowest pitch (4096 at 48 kHz
        /// reaches about 25 Hz)
        /// </summary>
        public void Init(double sampleRate, int windowSize)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(windowSize);

            if (typeof(T) == typeof(float))
                Native.Check(Native.audiodsp_pitchdetector_init_f(handle, sampleRate, (nuint)windowSize));
            else
                Native.Check(Native.audiodsp_pitchdetector_init_d(handle, sampleRate, (nuint)windowSize));
        }

        public int WindowSize
        {
            get
            {
                if (typeof(T) == typeof(float))
                    return (int)Native.audiodsp_pitchdetector_get_window_size_f(handle);

                return (int)Native.audiodsp_pitchdetector_get_window_size_d(handle);
            }
        }

        /// <summary>
        /// The pitch in Hz of the first WindowSize samples of window (oldest first), or 0 if there is none
        /// </summary>
        public T DetectPitch(ReadOnlySpan<T> window)
        {
            if (window.Length < WindowSize)
                throw new ArgumentException($"The window has {window.Length} samples; it needs {WindowSize}");

            fixed (T* data = window)
            {
                if (typeof(T) == typeof(float))
                {
                    float pitch = Native.audiodsp_pitchdetector_detect_pitch_f(handle, (float*)data, (nuint)window.Length);

                    return *(T*)&pitch;
                }
                else
                {
                    double pitch = Native.audiodsp_pitchdetector_detect_pitch_d(handle, (double*)data, (nuint)window.Length);

                    return *(T*)&pitch;
                }
            }
        }

        /// <summary>
        /// The candidate pitches of the first WindowSize samples of window, highest first: every autocorrelation peak
        /// after it first goes negative, down to minFrequency, with a correlation of at least minCorrelation. Fills peaks
        /// from the start and returns how many.
        /// </summary>
        public int DetectPeaks(ReadOnlySpan<T> window, Span<PitchPeak<T>> peaks, T minCorrelation, double minFrequency)
        {
            if (window.Length < WindowSize)
                throw new ArgumentException($"The window has {window.Length} samples; it needs {WindowSize}");

            fixed (T* data = window)
            fixed (PitchPeak<T>* peakData = peaks)
            {
                if (typeof(T) == typeof(float))
                {
                    return (int)Native.audiodsp_pitchdetector_detect_peaks_f(handle, (float*)data, (nuint)window.Length,
                        (PitchPeak<float>*)peakData, (nuint)peaks.Length, *(float*)&minCorrelation, minFrequency);
                }
                else
                {
                    return (int)Native.audiodsp_pitchdetector_detect_peaks_d(handle, (double*)data, (nuint)window.Length,
                        (PitchPeak<double>*)peakData, (nuint)peaks.Length, *(double*)&minCorrelation, minFrequency);
                }
            }
        }

        public void Dispose()
        {
            handle.Dispose();

            GC.SuppressFinalize(this);
        }
    }
}
