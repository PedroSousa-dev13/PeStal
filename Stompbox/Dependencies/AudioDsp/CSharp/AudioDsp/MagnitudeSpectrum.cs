using System.Numerics;

namespace AudioDsp
{
    public enum SpectrumWindow
    {
        /// <summary>
        /// None: the sharpest peaks, but strong leakage between them
        /// </summary>
        Rectangular = 0,

        /// <summary>
        /// Leakage falls off fast; a peak spreads over about 4 bins
        /// </summary>
        Hann = 1
    }

    /// <summary>
    /// Magnitude spectrum of a block (AudioDsp/MagnitudeSpectrum.h): windowed, real FFT, |X[k]| for bins 0 (DC) through
    /// FftSize / 2 (Nyquist); bin k is at k * sampleRate / FftSize Hz. Unnormalised: a sine of amplitude A at a bin's
    /// centre gives about A * FftSize / 4 with the Hann window. T is float or double. Init() allocates; Compute()
    /// doesn't.
    /// </summary>
    public unsafe class MagnitudeSpectrum<T> : IDisposable where T : unmanaged, IFloatingPointIeee754<T>
    {
        readonly NativeHandle handle;

        public MagnitudeSpectrum()
        {
            Native.CheckSampleType<T>();

            if (typeof(T) == typeof(float))
                handle = Native.Wrap(Native.audiodsp_magnitudespectrum_create_f(), Native.audiodsp_magnitudespectrum_destroy_f);
            else
                handle = Native.Wrap(Native.audiodsp_magnitudespectrum_create_d(), Native.audiodsp_magnitudespectrum_destroy_d);
        }

        /// <summary>
        /// fftSize: 2^a * 3^b * 5^c with a >= 5 (any power of two from 32)
        /// </summary>
        public void Init(int fftSize, SpectrumWindow window = SpectrumWindow.Hann)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(fftSize);

            if (typeof(T) == typeof(float))
                Native.Check(Native.audiodsp_magnitudespectrum_init_f(handle, (nuint)fftSize, (int)window));
            else
                Native.Check(Native.audiodsp_magnitudespectrum_init_d(handle, (nuint)fftSize, (int)window));
        }

        public int FftSize
        {
            get
            {
                if (typeof(T) == typeof(float))
                    return (int)Native.audiodsp_magnitudespectrum_get_fft_size_f(handle);

                return (int)Native.audiodsp_magnitudespectrum_get_fft_size_d(handle);
            }
        }

        /// <summary>
        /// FftSize / 2 + 1
        /// </summary>
        public int NumBins
        {
            get
            {
                if (typeof(T) == typeof(float))
                    return (int)Native.audiodsp_magnitudespectrum_get_num_bins_f(handle);

                return (int)Native.audiodsp_magnitudespectrum_get_num_bins_d(handle);
            }
        }

        /// <summary>
        /// The magnitudes of the first FftSize samples of input (oldest first) into the first NumBins entries of
        /// magnitudes
        /// </summary>
        public void Compute(ReadOnlySpan<T> input, Span<T> magnitudes)
        {
            fixed (T* inputData = input)
            fixed (T* magnitudeData = magnitudes)
            {
                if (typeof(T) == typeof(float))
                {
                    Native.Check(Native.audiodsp_magnitudespectrum_compute_f(handle, (float*)inputData, (nuint)input.Length,
                        (float*)magnitudeData, (nuint)magnitudes.Length));
                }
                else
                {
                    Native.Check(Native.audiodsp_magnitudespectrum_compute_d(handle, (double*)inputData, (nuint)input.Length,
                        (double*)magnitudeData, (nuint)magnitudes.Length));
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
