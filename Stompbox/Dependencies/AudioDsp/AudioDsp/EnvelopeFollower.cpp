#include <algorithm>
#include <cassert>
#include <cmath>

#include "EnvelopeFollower.h"

namespace AudioDsp
{

// The one-pole coefficient for a time constant (0: follow at once)
static double GetCoefficient(double sampleRate, double ms)
{
	double samples = ms * 0.001 * sampleRate;

	if (samples <= 0)
		return 0;

	return std::exp(-1.0 / samples);
}

template <Sample T>
void EnvelopeFollower<T>::Init(double sampleRate, double attackMs, double releaseMs, Detection newDetection)
{
	attack = (T)GetCoefficient(sampleRate, attackMs);
	release = (T)GetCoefficient(sampleRate, releaseMs);
	detection = newDetection;
}

template <Sample T>
T EnvelopeFollower<T>::Process(std::span<const T> input)
{
	for (T sample : input)
		Advance(Detect(sample));

	return envelope;
}

template <Sample T>
void EnvelopeFollower<T>::ProcessEnvelope(std::span<const T> input, std::span<T> envelopeOut)
{
	assert(input.size() == envelopeOut.size());

	size_t count = std::min(input.size(), envelopeOut.size());

	for (size_t i = 0; i < count; i++)
		envelopeOut[i] = Advance(Detect(input[i]));
}

template class EnvelopeFollower<float>;
template class EnvelopeFollower<double>;

}
