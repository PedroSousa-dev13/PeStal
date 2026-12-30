#pragma once

#include <algorithm>
#include <cstring>

// Runs a distorting process at 4x the sample rate (2x if the engine already runs near 96 kHz), so the harmonics it
// adds above the audible range are filtered out instead of folding back as notes nobody played.
//
// Each doubling is a pair of allpass chains (a polyphase half-band IIR): flat to 0.46 of the base rate, more than
// 90 dB down where the folding would come from, and about 0.1 ms of delay at 48 kHz for the round trip.
class Oversampler
{
public:
	static constexpr int MAX_FACTOR = 4;

	// How many times faster the process should run on an engine at this rate.
	static int FactorFor(int sampleRate)
	{
		return sampleRate > 100000 ? 1 : sampleRate > 50000 ? 2 : MAX_FACTOR;
	}

	void Init(int newFactor)
	{
		factor = newFactor;

		Reset();
	}

	void Reset()
	{
		up1.Reset();
		up2.Reset();
		down1.Reset();
		down2.Reset();
	}

	// process(samples, count) works in place at the higher rate. input and output may be the same buffer.
	template <typename TProcess>
	void Process(const float* input, float* output, int count, TProcess process)
	{
		for (int start = 0; start < count; start += CHUNK)
		{
			const int size = std::min(CHUNK, count - start);

			if (factor == 1)
			{
				std::memcpy(fast, input + start, size * sizeof(float));
				process(fast, size);
				std::memcpy(output + start, fast, size * sizeof(float));
			}
			else if (factor == 2)
			{
				up1.Up(input + start, fast, size);
				process(fast, size * 2);
				down1.Down(fast, output + start, size);
			}
			else
			{
				up1.Up(input + start, half, size);
				up2.Up(half, fast, size * 2);
				process(fast, size * 4);
				down2.Down(fast, half, size * 2);
				down1.Down(half, output + start, size);
			}
		}
	}

private:
	static constexpr int CHUNK = 64;

	// The steep filter, next to the audible range, and the easy one an octave above it
	struct Steep
	{
		static constexpr int SIZE = 8;
		static constexpr double VALUES[SIZE] = { 0.0406334609242, 0.150505129023, 0.300757055992, 0.460774504961,
			0.609524314896, 0.738503841119, 0.849223810392, 0.949742783705 };
	};

	struct Gentle
	{
		static constexpr int SIZE = 3;
		static constexpr double VALUES[SIZE] = { 0.0684807157814, 0.28018491079, 0.680328152459 };
	};

	template <typename TFilter>
	class HalfBand
	{
	public:
		void Reset()
		{
			std::fill(std::begin(x), std::end(x), 0.0);
			std::fill(std::begin(y), std::end(y), 0.0);
		}

		void Up(const float* input, float* output, int count)
		{
			for (int i = 0; i < count; i++)
			{
				double even = input[i], odd = input[i];

				Step(even, odd);

				output[i * 2] = (float)even;
				output[(i * 2) + 1] = (float)odd;
			}
		}

		void Down(const float* input, float* output, int count)
		{
			for (int i = 0; i < count; i++)
			{
				double even = input[(i * 2) + 1], odd = input[i * 2];

				Step(even, odd);

				output[i] = (float)(0.5 * (even + odd));
			}
		}

	private:
		double x[TFilter::SIZE] = {};
		double y[TFilter::SIZE] = {};

		// One sample through both chains: the even coefficients filter one, the odd ones the other
		void Step(double& even, double& odd)
		{
			for (int i = 0; i < TFilter::SIZE; i++)
			{
				double& sample = (i & 1) ? odd : even;
				const double filtered = x[i] + (TFilter::VALUES[i] * (sample - y[i]));

				x[i] = sample;
				y[i] = filtered;
				sample = filtered;
			}
		}
	};

	int factor = 1;
	HalfBand<Steep> up1, down1;
	HalfBand<Gentle> up2, down2;
	float half[CHUNK * 2];
	float fast[CHUNK * MAX_FACTOR];
};
