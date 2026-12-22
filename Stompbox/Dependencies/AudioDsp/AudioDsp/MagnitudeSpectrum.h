#pragma once

// Magnitude spectrum of a block: windowed, real FFT, |X[k]| for bins 0 (DC) through fftSize / 2 (Nyquist). Bin k is
// at k * sampleRate / fftSize Hz.
//
// The magnitudes are the FFT's own, unnormalised: a sine of amplitude A at a bin's centre gives about A * fftSize / 4
// with the Hann window (half the window's sum), A * fftSize / 2 with none. Compare them with each other (peaks, ratios)
// or with thresholds tuned at one FFT size.
//
// Init() allocates; Compute() doesn't.

#include <cstddef>
#include <complex>
#include <span>

#include "Sample.h"
#include "AlignedVector.h"
#include "RealFFT.h"

namespace AudioDsp
{

template <Sample T>
class MagnitudeSpectrum
{
public:
	enum class Window
	{
		Rectangular,	// None: the sharpest peaks, but strong leakage between them
		Hann			// Leakage falls off fast; a peak spreads over about 4 bins
	};

	// fftSize as RealFFT takes it (2^a * 3^b * 5^c, a >= 5); throws std::invalid_argument otherwise
	void Init(size_t fftSize, Window window = Window::Hann);

	size_t GetFftSize() const
	{
		return fft.GetSize();
	}

	// fftSize / 2 + 1
	size_t GetNumBins() const
	{
		return fft.GetNumBins();
	}

	// The magnitudes of the first GetFftSize() samples of input (oldest first), windowed, into the first GetNumBins()
	// entries of magnitudes. Input and magnitudes may be the same buffer.
	void Compute(std::span<const T> input, std::span<T> magnitudes);

private:
	RealFFT<T> fft;
	AlignedVector<T> window;
	AlignedVector<T> time;
	AlignedVector<std::complex<T>> spectrum;
};

extern template class MagnitudeSpectrum<float>;
extern template class MagnitudeSpectrum<double>;

}
