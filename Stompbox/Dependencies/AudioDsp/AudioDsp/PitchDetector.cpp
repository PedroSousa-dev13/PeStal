#include <algorithm>
#include <bit>
#include <cassert>
#include <cmath>

#include "PitchDetector.h"

namespace AudioDsp
{

// Share of the highest autocorrelation peak the period's peak needs (McLeod's pitch method uses 0.93 too, on its
// normalised autocorrelation)
static constexpr double PEAK_SHARE = 0.93;

template <Sample T>
void PitchDetector<T>::Init(double newSampleRate, size_t newWindowSize)
{
	sampleRate = newSampleRate;
	windowSize = newWindowSize;

	// At least twice the window, so the circular autocorrelation doesn't wrap
	size_t fftSize = std::max((size_t)32, std::bit_ceil(2 * windowSize));

	fft.Init(fftSize);

	// The padding stays zero: DetectPitch() only rewrites the window part
	time.assign(fftSize, T(0));
	spectrum.assign(fft.GetNumBins(), std::complex<T>(0));
	autocorrelation.assign(fftSize, T(0));
}

template <Sample T>
bool PitchDetector<T>::Autocorrelate(std::span<const T> window)
{
	assert(window.size() >= windowSize);

	if ((windowSize < 4) || (sampleRate <= 0))
		return false;

	std::copy(window.begin(), window.begin() + windowSize, time.begin());

	fft.Forward(time, spectrum);

	// The power spectrum transforms back to the autocorrelation (unscaled)
	for (auto& bin : spectrum)
		bin = std::complex<T>(std::norm(bin), T(0));

	fft.Inverse(spectrum, autocorrelation);

	return true;
}

template <Sample T>
size_t PitchDetector<T>::GetFirstLag() const
{
	const T* r = autocorrelation.data();
	size_t firstLag = 1;
	size_t endLag = windowSize - 1;

	while ((firstLag < endLag) && (r[firstLag] >= T(0)))
		firstLag++;

	return firstLag;
}

template <Sample T>
void PitchDetector<T>::Interpolate(size_t lag, T& offset, T& value) const
{
	const T* r = autocorrelation.data();
	T a = r[lag - 1];
	T b = r[lag];
	T c = r[lag + 1];
	T denominator = a - (2 * b) + c;

	offset = (denominator < T(0)) ? std::clamp(T(0.5) * (a - c) / denominator, T(-1), T(1)) : T(0);

	// The parabola's value at the offset
	value = b - (T(0.25) * (a - c) * offset);
}

template <Sample T>
T PitchDetector<T>::DetectPitch(std::span<const T> window)
{
	if (!Autocorrelate(window))
		return T(0);

	// Search after the autocorrelation first goes negative, up to windowSize - 2 so a peak has a neighbor on each side
	// for the interpolation
	const T* r = autocorrelation.data();
	size_t firstLag = GetFirstLag();
	size_t endLag = windowSize - 1;

	T maxValue = T(0);

	for (size_t lag = firstLag; lag < endLag; lag++)
		maxValue = std::max(maxValue, r[lag]);

	if (maxValue <= T(0))
		return T(0);

	// The period is the first peak within PEAK_SHARE of the highest, not the highest itself: at whole-sample lags the
	// peak at twice the period can come out above the true one (an octave down)
	T threshold = (T)PEAK_SHARE * maxValue;
	size_t peakLag = 0;

	for (size_t lag = firstLag; lag < endLag; lag++)
	{
		if ((r[lag] >= threshold) && (r[lag] >= r[lag - 1]) && (r[lag] >= r[lag + 1]))
		{
			peakLag = lag;

			break;
		}
	}

	if (peakLag == 0)
		return T(0);

	T offset;
	T value;

	Interpolate(peakLag, offset, value);

	return (T)(sampleRate / ((double)peakLag + (double)offset));
}

template <Sample T>
size_t PitchDetector<T>::DetectPeaks(std::span<const T> window, std::span<Peak> peaks, T minCorrelation, double minFrequency)
{
	if (peaks.empty() || !Autocorrelate(window))
		return 0;

	const T* r = autocorrelation.data();

	// The inverse transform is unscaled: r[lag] * scale is the sum of x[n] * x[n + lag]
	T scale = fft.GetInverseScale();
	T energy = r[0] * scale;

	if (energy <= T(0))
		return 0;

	// Up to the lag of minFrequency, and windowSize - 2 so a peak has a neighbor on each side
	size_t endLag = windowSize - 1;

	if (minFrequency > 0)
		endLag = std::min(endLag, (size_t)(sampleRate / minFrequency) + 1);

	size_t count = 0;

	for (size_t lag = GetFirstLag(); (lag < endLag) && (count < peaks.size()); lag++)
	{
		if ((r[lag] <= T(0)) || (r[lag] < r[lag - 1]) || (r[lag] < r[lag + 1]))
			continue;

		// A plateau counts once, at its start
		if (r[lag] == r[lag - 1])
			continue;

		T offset;
		T value;

		Interpolate(lag, offset, value);

		T correlation = value * scale;

		if (correlation < minCorrelation)
			continue;

		peaks[count++] = { (T)(sampleRate / ((double)lag + (double)offset)), correlation, correlation / energy };
	}

	return count;
}

template class PitchDetector<float>;
template class PitchDetector<double>;

}
