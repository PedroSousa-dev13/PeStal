#pragma once

// Sample-rate conversion by polyphase windowed-sinc filtering.
//
//   A whole signal at once (a file being loaded):
//
//     std::vector<float> converted = AudioDsp::Resample<float>(input, 44100, 48000);
//
//   A stream, in real time:
//
//     AudioDsp::Resampler<float> resampler;
//
//     resampler.Init(44100, 48000, maxBlockSize);                 // allocates: not on the audio thread
//     size_t produced = resampler.Process(input, output);         // a varying number of samples
//
//   Running a processor at another rate (a model trained at 48 kHz, in a 44.1 kHz host), block for block:
//
//     AudioDsp::RateAdapter<float> adapter;
//
//     adapter.Init(44100, 48000, maxBlockSize);
//     adapter.Process(input, output, [&](std::span<const float> in, std::span<float> out) { model.Process(in, out); });
//
// The rate ratio is reduced to integers up / down (44100 to 48000 is 160 / 147) and output sample k is the input,
// band-limited, at time k * down / up input samples: exact, with no drift, however long the stream. Rates that aren't
// whole numbers are approximated by a fraction. The filter has one phase per output position between two input samples
// (up of them), up to 1024; past that it interpolates between neighbouring phases.
//
// The filter is linear phase (every frequency delayed alike, by half the filter's length) or minimum phase (the same
// magnitude response with a delay of a few samples, the phase shifted near the top of the band). Real-time use
// defaults to minimum phase (ResamplerOptions::RealTime()), Resample() to linear phase with its delay compensated.

#include <algorithm>
#include <cassert>
#include <cstddef>
#include <cstdint>
#include <memory>
#include <span>
#include <vector>

#include "Sample.h"
#include "AlignedVector.h"

namespace AudioDsp
{

struct ResamplerOptions
{
	// The width of the transition band, as a fraction of the lower of the two Nyquist frequencies: the passband runs
	// to (1 - TransitionBand) of it, the stopband starts at it, so nothing aliases. The default is flat to 20.9 kHz at
	// 44.1 kHz; the filter's length (its CPU cost, and for linear phase its delay) goes as 1 / TransitionBand.
	double TransitionBand = 0.05;

	// Stopband attenuation, in dB
	double AttenuationDb = 110;

	// Minimum phase: almost no delay, the phase shifted near the top of the band. Linear phase: every frequency
	// delayed by half the filter's length.
	bool MinimumPhase = false;

	// For real time: minimum phase, flat to 19.8 kHz at 44.1 kHz, 100 dB
	static ResamplerOptions RealTime()
	{
		return { 0.1, 100, true };
	}
};

// The length of Resample()'s output for an input of inputLength samples: the output samples that fall within it
size_t GetResampledLength(size_t inputLength, double inputRate, double outputRate);

// Converts a whole signal, as silence on either side of it, with the filter's delay compensated (exactly for linear
// phase; to the nearest sample at low frequencies for minimum phase). Throws std::invalid_argument for rates that
// aren't positive or options out of range.
template <Sample T>
std::vector<T> Resample(std::span<const T> input, double inputRate, double outputRate, const ResamplerOptions& options = {});

namespace Internal
{
	template <Sample T>
	class PolyphaseFilter;
}

// Streaming conversion: each Process() call gives the output samples its input completes
template <Sample T>
class Resampler
{
public:
	Resampler();
	~Resampler();

	Resampler(const Resampler&) = delete;
	Resampler& operator=(const Resampler&) = delete;

	// Allocates: not on the audio thread. maxInputBlock: the most input samples Process() takes in one pass (more are
	// taken in pieces). Throws std::invalid_argument for rates that aren't positive or options out of range.
	void Init(double inputRate, double outputRate, size_t maxInputBlock, const ResamplerOptions& options = ResamplerOptions::RealTime());

	// Back to silence, as after Init()
	void Reset();

	// The most output samples Process() gives for inputCount input samples
	size_t GetMaxOutputSamples(size_t inputCount) const;

	// The delay from input to output, in output samples (for minimum phase, at low frequencies)
	double GetLatencySamples() const;

	// Converts input, writing the output samples it completes (about input.size() * outputRate / inputRate; the count
	// varies by one) to the start of output, and returns how many. output needs room for
	// GetMaxOutputSamples(input.size()). They may be the same buffer if input.size() is at most maxInputBlock.
	// Doesn't allocate.
	size_t Process(std::span<const T> input, std::span<T> output);

private:
	std::unique_ptr<Internal::PolyphaseFilter<T>> filter;
	size_t maxInputBlock = 0;
	size_t numTaps = 0;

	AlignedVector<T> buffer;	// The last numTaps - 1 input samples before the next output's, then new input
	size_t fill = 0;
	size_t position = 0;		// The buffer index of the next output's position (rounded down)
	uint64_t remainder = 0;		// and how far past it, in 1 / up of an input sample
};

// Runs a processor at another sample rate (the inner rate), converting each block there and back, with a fixed
// latency, so the output has as many samples as the input
template <Sample T>
class RateAdapter
{
public:
	RateAdapter();
	~RateAdapter();

	// Allocates: not on the audio thread. maxBlock: the most samples Process() takes in one pass (more are taken in
	// pieces). Equal rates pass blocks straight through.
	void Init(double outerRate, double innerRate, size_t maxBlock, const ResamplerOptions& options = ResamplerOptions::RealTime());

	// Back to silence, as after Init()
	void Reset();

	// The most samples the inner processor gets in one call
	size_t GetMaxInnerBlock() const
	{
		return maxInnerBlock;
	}

	// The delay from input to output, in outer samples (round it for a host's latency compensation)
	double GetLatencySamples() const
	{
		return latency;
	}

	// Converts input to the inner rate, calls processInner(std::span<const T> in, std::span<T> out) with in and out
	// the same buffer (the samples may vary by one from call to call, and may be none), and converts back into output
	// (the same size as input; may be the same buffer). Doesn't allocate.
	template <typename Inner>
	void Process(std::span<const T> input, std::span<T> output, Inner&& processInner)
	{
		assert(input.size() == output.size());

		size_t count = std::min(input.size(), output.size());

		for (size_t pos = 0; pos < count; pos += maxBlock)
		{
			size_t chunk = std::min(maxBlock, count - pos);
			std::span<const T> in = input.subspan(pos, chunk);
			std::span<T> out = output.subspan(pos, chunk);

			if (passThrough)
			{
				processInner(in, out);

				continue;
			}

			std::span<T> inner = ToInner(in);

			if (!inner.empty())
				processInner(std::span<const T>(inner), inner);

			FromInner(inner, out);
		}
	}

	// Process() in two halves, for callers that can't pass a function: ToInner() converts a block (at most maxBlock)
	// and returns it at the inner rate, to be processed in place; FromInner() converts it back into output, which has
	// the block's size
	std::span<T> ToInner(std::span<const T> input);
	void FromInner(std::span<const T> inner, std::span<T> output);

private:
	Resampler<T> toInner;
	Resampler<T> fromInner;
	bool passThrough = true;
	size_t maxBlock = 1;
	size_t maxInnerBlock = 1;
	double latency = 0;

	AlignedVector<T> innerBuffer;
	AlignedVector<T> queue;		// Output waiting, starting with prefill samples of silence
	size_t queued = 0;
	size_t prefill = 0;
};

extern template std::vector<float> Resample<float>(std::span<const float>, double, double, const ResamplerOptions&);
extern template std::vector<double> Resample<double>(std::span<const double>, double, double, const ResamplerOptions&);
extern template class Resampler<float>;
extern template class Resampler<double>;
extern template class RateAdapter<float>;
extern template class RateAdapter<double>;

}
