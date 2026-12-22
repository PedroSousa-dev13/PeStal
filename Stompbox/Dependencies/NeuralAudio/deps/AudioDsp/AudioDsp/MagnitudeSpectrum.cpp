#include <cassert>
#include <cmath>

#include "MagnitudeSpectrum.h"

namespace AudioDsp
{

template <Sample T>
void MagnitudeSpectrum<T>::Init(size_t fftSize, Window windowType)
{
	fft.Init(fftSize);

	window.assign(fftSize, T(1));

	// Periodic Hann (the DFT's own: its sum is exactly fftSize / 2)
	if (windowType == Window::Hann)
	{
		for (size_t n = 0; n < fftSize; n++)
			window[n] = (T)(0.5 * (1 - std::cos((2 * M_PI * (double)n) / (double)fftSize)));
	}

	time.assign(fftSize, T(0));
	spectrum.assign(fft.GetNumBins(), std::complex<T>(0));
}

template <Sample T>
void MagnitudeSpectrum<T>::Compute(std::span<const T> input, std::span<T> magnitudes)
{
	size_t fftSize = fft.GetSize();
	size_t numBins = fft.GetNumBins();

	assert(input.size() >= fftSize);
	assert(magnitudes.size() >= numBins);

	for (size_t n = 0; n < fftSize; n++)
		time[n] = input[n] * window[n];

	fft.Forward(time, spectrum);

	for (size_t k = 0; k < numBins; k++)
		magnitudes[k] = std::abs(spectrum[k]);
}

template class MagnitudeSpectrum<float>;
template class MagnitudeSpectrum<double>;

}
