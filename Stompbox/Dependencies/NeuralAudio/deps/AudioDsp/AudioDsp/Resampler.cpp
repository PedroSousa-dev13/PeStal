#include <algorithm>
#include <bit>
#include <cmath>
#include <complex>
#include <cstdint>
#include <cstring>
#include <numeric>
#include <stdexcept>

#include "Resampler.h"
#include "RealFFT.h"
#include "Internal/Simd.h"

namespace AudioDsp
{

namespace Internal
{

// The output rate over the input rate, in lowest terms: up output samples for every down input samples
struct Ratio
{
	uint64_t up = 1;
	uint64_t down = 1;
};

}

namespace
{

using Internal::Ratio;

constexpr uint64_t MAX_PHASES = 1024;

// Rates that aren't whole numbers: the largest denominator of the fraction approximating their ratio
constexpr uint64_t MAX_DENOMINATOR = 1 << 20;

Ratio GetRatio(double inputRate, double outputRate)
{
	if (!(inputRate > 0) || !(outputRate > 0) || !std::isfinite(inputRate) || !std::isfinite(outputRate))
		throw std::invalid_argument("Sample rates must be positive");

	bool wholeRates = (inputRate == std::floor(inputRate)) && (outputRate == std::floor(outputRate)) &&
		(inputRate < (double)MAX_DENOMINATOR * 4096) && (outputRate < (double)MAX_DENOMINATOR * 4096);

	if (wholeRates)
	{
		uint64_t in = (uint64_t)inputRate;
		uint64_t out = (uint64_t)outputRate;
		uint64_t divisor = std::gcd(in, out);

		return { out / divisor, in / divisor };
	}

	// Continued fraction of output / input, stopping before the denominator gets too large
	double x = outputRate / inputRate;
	uint64_t num0 = 0, num1 = 1;
	uint64_t den0 = 1, den1 = 0;

	for (int term = 0; term < 64; term++)
	{
		double whole = std::floor(x);

		if (whole > (double)MAX_DENOMINATOR * 4096)
			break;

		uint64_t a = (uint64_t)whole;
		uint64_t num = (a * num1) + num0;
		uint64_t den = (a * den1) + den0;

		if (den > MAX_DENOMINATOR)
			break;

		num0 = num1;
		num1 = num;
		den0 = den1;
		den1 = den;

		double fraction = x - whole;

		if (fraction < 1e-12)
			break;

		x = 1 / fraction;
	}

	if ((num1 == 0) || (den1 == 0))
		throw std::invalid_argument("Sample rate ratio out of range");

	return { num1, den1 };
}

// Zeroth-order modified Bessel function of the first kind
double BesselI0(double x)
{
	double sum = 1;
	double term = 1;
	double halfX = x / 2;

	for (int k = 1; k < 200; k++)
	{
		term *= (halfX / k) * (halfX / k);
		sum += term;

		if (term < (sum * 1e-17))
			break;
	}

	return sum;
}


// Turns a filter into its minimum-phase version (the same magnitude response, the energy as early as it can be) by the
// real cepstrum: fold the cepstrum of the log magnitude onto positive times and exponentiate back
void MakeMinimumPhase(std::vector<double>& filter, size_t length)
{
	size_t fftSize = std::max<size_t>(1024, std::bit_ceil(length * 4));
	size_t half = fftSize / 2;
	double scale = 1.0 / (double)fftSize;

	RealFFT<double> fft(fftSize);
	AlignedVector<double> time(fftSize, 0.0);
	AlignedVector<std::complex<double>> spectrum(fft.GetNumBins());

	std::copy(filter.begin(), filter.begin() + length, time.begin());

	fft.Forward(time, spectrum);

	// The stopband's zeros have no logarithm: floor them far below the stopband
	double peak = 0;

	for (const auto& bin : spectrum)
		peak = std::max(peak, std::abs(bin));

	double floor = peak * 1e-12;

	for (auto& bin : spectrum)
		bin = std::log(std::max(std::abs(bin), floor));

	fft.Inverse(spectrum, time);

	time[0] *= scale;

	for (size_t i = 1; i < half; i++)
		time[i] *= 2 * scale;

	time[half] *= scale;

	std::fill(time.begin() + half + 1, time.end(), 0.0);

	fft.Forward(time, spectrum);

	for (auto& bin : spectrum)
		bin = std::exp(bin);

	fft.Inverse(spectrum, time);

	for (size_t i = 0; i < length; i++)
		filter[i] = time[i] * scale;

	std::fill(filter.begin() + length, filter.end(), 0.0);
}

}

namespace Internal
{

// The filter's phases, causal: row p (of numPhases + 1) holds the taps for an output p / numPhases of the way past an
// input sample, applied to the numTaps input samples ending with that one, oldest first
template <Sample T>
class PolyphaseFilter
{
public:
	PolyphaseFilter(Ratio ratio, const ResamplerOptions& options) :
		ratio(ratio)
	{
		if (!(options.TransitionBand > 0) || !(options.TransitionBand < 1))
			throw std::invalid_argument("ResamplerOptions::TransitionBand must be between 0 and 1");

		if (!(options.AttenuationDb >= 20) || !(options.AttenuationDb <= 250))
			throw std::invalid_argument("ResamplerOptions::AttenuationDb must be from 20 to 250");

		// In cycles per input sample. Downsampling, the lower Nyquist frequency is the output's.
		double lowerNyquist = 0.5 * std::min(1.0, (double)ratio.up / (double)ratio.down);
		double transition = options.TransitionBand * lowerNyquist;
		double cutoff = lowerNyquist - (transition / 2);
		double attenuation = options.AttenuationDb;

		// Kaiser's formulas for the window's shape and the filter's length
		double beta = (attenuation > 50) ? 0.1102 * (attenuation - 8.7) :
			(0.5842 * std::pow(attenuation - 21, 0.4)) + (0.07886 * (attenuation - 21));
		double length = (attenuation - 7.95) / (14.36 * transition);

		// Rows a multiple of DotProduct()'s block (the extra taps are zero)
		constexpr size_t HALF_BLOCK = Internal::DOT_PRODUCT_BLOCK / 2;

		size_t halfTaps = std::max<size_t>(HALF_BLOCK, (size_t)std::ceil(length / 2));

		halfTaps = ((halfTaps + HALF_BLOCK - 1) / HALF_BLOCK) * HALF_BLOCK;
		numTaps = 2 * halfTaps;
		numPhases = (size_t)std::min(ratio.up, MAX_PHASES);

		// The filter at numPhases points per input sample, from time 0 to numTaps, centred on halfTaps (one row's worth
		// more, zero, for the last row)
		size_t prototypeLength = numTaps * numPhases;
		std::vector<double> prototype(prototypeLength + numPhases, 0.0);
		double windowScale = 1 / BesselI0(beta);

		for (size_t m = 0; m <= prototypeLength; m++)
		{
			double t = ((double)m / (double)numPhases) - (double)halfTaps;
			double x = t / (double)halfTaps;

			if (std::abs(x) >= 1)
				continue;

			double arg = 2 * cutoff * t;
			double sinc = (arg == 0) ? 1 : std::sin(M_PI * arg) / (M_PI * arg);

			prototype[m] = 2 * cutoff * sinc * BesselI0(beta * std::sqrt(1 - (x * x))) * windowScale;
		}

		latency = (double)halfTaps;

		if (options.MinimumPhase)
		{
			MakeMinimumPhase(prototype, prototypeLength);

			// The delay at low frequencies: the filter's centre of mass
			double sum = 0;
			double moment = 0;

			for (size_t m = 0; m < prototypeLength; m++)
			{
				sum += prototype[m];
				moment += prototype[m] * (double)m;
			}

			latency = moment / sum / (double)numPhases;
		}

		table.assign((numPhases + 1) * numTaps, T(0));

		for (size_t phase = 0; phase <= numPhases; phase++)
		{
			T* row = table.data() + (phase * numTaps);

			// Tap k multiplies the input numTaps - 1 - k samples back: the filter at that time plus the phase's
			for (size_t tap = 0; tap < numTaps; tap++)
				row[tap] = (T)prototype[phase + ((numTaps - 1 - tap) * numPhases)];
		}
	}

	size_t GetNumTaps() const
	{
		return numTaps;
	}

	// The delay from input to output, in input samples (for minimum phase, at low frequencies)
	double GetLatency() const
	{
		return latency;
	}

	Ratio GetRatio() const
	{
		return ratio;
	}

	// The output remainder / up of an input sample past input[numTaps - 1], from input[0 .. numTaps - 1]
	T Compute(uint64_t remainder, const T* input) const
	{
		if (numPhases == ratio.up)
			return Dot(GetRow((size_t)remainder), input);

		// More positions than phases: between the two nearest
		uint64_t scaled = remainder * numPhases;
		size_t phase = (size_t)(scaled / ratio.up);
		T fraction = (T)(scaled % ratio.up) / (T)ratio.up;
		T a = Dot(GetRow(phase), input);
		T b = Dot(GetRow(phase + 1), input);

		return a + ((b - a) * fraction);
	}

private:
	const T* GetRow(size_t phase) const
	{
		return table.data() + (phase * numTaps);
	}

	T Dot(const T* taps, const T* input) const
	{
		return Internal::DotProduct(taps, input, numTaps);
	}

	Ratio ratio;
	size_t numTaps = 0;
	size_t numPhases = 0;
	double latency = 0;
	AlignedVector<T> table;
};

}

size_t GetResampledLength(size_t inputLength, double inputRate, double outputRate)
{
	Ratio ratio = GetRatio(inputRate, outputRate);

	// Output k is at input time k * down / up: those before inputLength
	return (size_t)((((uint64_t)inputLength * ratio.up) + ratio.down - 1) / ratio.down);
}

template <Sample T>
std::vector<T> Resample(std::span<const T> input, double inputRate, double outputRate, const ResamplerOptions& options)
{
	Ratio ratio = GetRatio(inputRate, outputRate);
	Internal::PolyphaseFilter<T> filter(ratio, options);

	size_t outputLength = GetResampledLength(input.size(), inputRate, outputRate);
	std::vector<T> output(outputLength);

	// Each output is computed delay input samples late, from the row's worth before
	size_t numTaps = filter.GetNumTaps();
	size_t delay = (size_t)std::lround(filter.GetLatency());

	// Silence before (a row's worth) and after (the delay's worth): input[i] is padded[numTaps + i]
	AlignedVector<T> padded(numTaps + input.size() + delay + 1, T(0));

	std::copy(input.begin(), input.end(), padded.begin() + numTaps);

	for (size_t index = 0; index < outputLength; index++)
	{
		uint64_t scaled = index * ratio.down;
		uint64_t position = scaled / ratio.up;

		// The row ends at input[position + delay]
		output[index] = filter.Compute(scaled % ratio.up, padded.data() + position + delay + 1);
	}

	return output;
}

template <Sample T>
Resampler<T>::Resampler()
{
}

template <Sample T>
Resampler<T>::~Resampler()
{
}

template <Sample T>
void Resampler<T>::Init(double inputRate, double outputRate, size_t maxInputBlock, const ResamplerOptions& options)
{
	if (maxInputBlock == 0)
		throw std::invalid_argument("Resampler: maxInputBlock must be at least 1");

	filter = std::make_unique<Internal::PolyphaseFilter<T>>(GetRatio(inputRate, outputRate), options);

	this->maxInputBlock = maxInputBlock;
	numTaps = filter->GetNumTaps();

	// The history, a block, and the next output's position running past the end by up to a step
	Ratio ratio = filter->GetRatio();

	buffer.assign(numTaps + maxInputBlock + (size_t)(ratio.down / ratio.up) + 2, T(0));

	Reset();
}

template <Sample T>
void Resampler<T>::Reset()
{
	std::fill(buffer.begin(), buffer.end(), T(0));

	// Silence before the first input, which goes at numTaps - 1, the first output's position
	fill = numTaps - 1;
	position = numTaps - 1;
	remainder = 0;
}

template <Sample T>
size_t Resampler<T>::GetMaxOutputSamples(size_t inputCount) const
{
	Ratio ratio = filter->GetRatio();

	return (size_t)((((uint64_t)inputCount * ratio.up) + ratio.down - 1) / ratio.down) + 1;
}

template <Sample T>
double Resampler<T>::GetLatencySamples() const
{
	Ratio ratio = filter->GetRatio();

	return filter->GetLatency() * (double)ratio.up / (double)ratio.down;
}

template <Sample T>
size_t Resampler<T>::Process(std::span<const T> input, std::span<T> output)
{
	assert(output.size() >= GetMaxOutputSamples(input.size()));

	Ratio ratio = filter->GetRatio();
	size_t produced = 0;

	for (size_t offset = 0; offset < input.size(); )
	{
		size_t chunk = std::min(maxInputBlock, input.size() - offset);

		std::copy(input.begin() + offset, input.begin() + offset + chunk, buffer.begin() + fill);

		fill += chunk;
		offset += chunk;

		// Every output whose position has arrived
		while ((position < fill) && (produced < output.size()))
		{
			output[produced++] = filter->Compute(remainder, buffer.data() + position + 1 - numTaps);

			remainder += ratio.down;
			position += (size_t)(remainder / ratio.up);
			remainder %= ratio.up;
		}

		// Keep the numTaps - 1 samples before the next output's position
		size_t keepFrom = std::min(position + 1 - numTaps, fill);

		if (keepFrom > 0)
		{
			std::copy(buffer.begin() + keepFrom, buffer.begin() + fill, buffer.begin());

			fill -= keepFrom;
			position -= keepFrom;
		}
	}

	return produced;
}

template <Sample T>
RateAdapter<T>::RateAdapter()
{
}

template <Sample T>
RateAdapter<T>::~RateAdapter()
{
}

template <Sample T>
void RateAdapter<T>::Init(double outerRate, double innerRate, size_t maxBlock, const ResamplerOptions& options)
{
	if (maxBlock == 0)
		throw std::invalid_argument("RateAdapter: maxBlock must be at least 1");

	this->maxBlock = maxBlock;
	passThrough = (outerRate == innerRate);

	if (passThrough)
	{
		maxInnerBlock = maxBlock;
		latency = 0;

		return;
	}

	toInner.Init(outerRate, innerRate, maxBlock, options);
	maxInnerBlock = toInner.GetMaxOutputSamples(maxBlock);

	fromInner.Init(innerRate, outerRate, maxInnerBlock, options);

	innerBuffer.assign(maxInnerBlock, T(0));

	// Silence ahead in the queue, so a block that converts back a little short (its own rounding, and the inner
	// block's) still has its samples
	prefill = 2 + (size_t)std::ceil(outerRate / innerRate);

	queue.assign(prefill + maxBlock + fromInner.GetMaxOutputSamples(maxInnerBlock), T(0));

	latency = (toInner.GetLatencySamples() * outerRate / innerRate) + fromInner.GetLatencySamples() + (double)prefill;

	Reset();
}

template <Sample T>
void RateAdapter<T>::Reset()
{
	if (passThrough)
		return;

	toInner.Reset();
	fromInner.Reset();

	std::fill(queue.begin(), queue.end(), T(0));

	queued = prefill;
}

template <Sample T>
std::span<T> RateAdapter<T>::ToInner(std::span<const T> input)
{
	assert(input.size() <= maxBlock);

	size_t count = toInner.Process(input, innerBuffer);

	return std::span<T>(innerBuffer.data(), count);
}

template <Sample T>
void RateAdapter<T>::FromInner(std::span<const T> inner, std::span<T> output)
{
	queued += fromInner.Process(inner, std::span<T>(queue.data() + queued, queue.size() - queued));

	size_t count = std::min(output.size(), queued);

	std::copy(queue.begin(), queue.begin() + count, output.begin());

	// Short (it shouldn't be: that's what the prefill is for): silence
	assert(count == output.size());

	std::fill(output.begin() + count, output.end(), T(0));

	std::copy(queue.begin() + count, queue.begin() + queued, queue.begin());

	queued -= count;
}

template std::vector<float> Resample<float>(std::span<const float>, double, double, const ResamplerOptions&);
template std::vector<double> Resample<double>(std::span<const double>, double, double, const ResamplerOptions&);
template class Resampler<float>;
template class Resampler<double>;
template class RateAdapter<float>;
template class RateAdapter<double>;

}
