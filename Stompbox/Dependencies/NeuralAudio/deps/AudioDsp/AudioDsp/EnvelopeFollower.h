#pragma once

// Envelope follower: a one-pole smoother of the input's level, with separate attack (rising) and release (falling)
// times. Each moves the envelope 1 - 1/e (63%) of the way to a steady level in its time; a time of 0 follows at once.
//
// The level of a sample is |x| (Detection::Absolute, a peak envelope), x * x (Squared, a power envelope: its square
// root is an RMS level) or x as it is (AsIs, for a level the caller has already computed). Process() takes a block
// and returns the envelope at its end; ProcessEnvelope() writes the envelope for every sample; Advance() takes one
// level at a time.
//
// Nothing allocates.

#include <cstddef>
#include <span>

#include "Sample.h"

namespace AudioDsp
{

template <Sample T>
class EnvelopeFollower
{
public:
	enum class Detection
	{
		Absolute,
		Squared,
		AsIs
	};

	// Times in milliseconds, at least 0. Keeps the current envelope.
	void Init(double sampleRate, double attackMs, double releaseMs, Detection detection = Detection::Absolute);

	// Sets the envelope (0: silence)
	void Reset(T value = T(0))
	{
		envelope = value;
	}

	T GetValue() const
	{
		return envelope;
	}

	// One sample's level (already detected), returning the new envelope
	T Advance(T level)
	{
		T coefficient = (level > envelope) ? attack : release;

		envelope = (coefficient * (envelope - level)) + level;

		return envelope;
	}

	// The block's samples, detected and followed; returns the envelope after the last
	T Process(std::span<const T> input);

	// The envelope after each sample of input, into envelopeOut (the same size; may be the same buffer)
	void ProcessEnvelope(std::span<const T> input, std::span<T> envelopeOut);

private:
	T Detect(T sample) const
	{
		switch (detection)
		{
			case Detection::Absolute:
				return (sample < T(0)) ? -sample : sample;

			case Detection::Squared:
				return sample * sample;

			default:
				return sample;
		}
	}

	T attack = T(0);
	T release = T(0);
	T envelope = T(0);
	Detection detection = Detection::Absolute;
};

extern template class EnvelopeFollower<float>;
extern template class EnvelopeFollower<double>;

}
