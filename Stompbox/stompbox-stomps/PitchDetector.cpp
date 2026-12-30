#include <math.h>
#include <algorithm>
#include "PitchDetector.h"

static constexpr int DETECTIONS_PER_SECOND = 50;
static constexpr double LOWEST_PITCH = 25;	// Hz, below B0
static constexpr float MIN_LEVEL = 0.0003f;	// RMS (-70 dBFS): quieter than this is hum, not a string
static constexpr float MIN_CLARITY = 0.75f;	// How well the wave must repeat (1 = perfectly). Hiss stays far below
static constexpr float PEAK_SHARE = 0.93f;	// The period is the first peak this close to the clearest one

PitchDetector::PitchDetector(int bufferSize)
{
	this->bufferSize = bufferSize;
	this->bufferSizeTimesTwo = bufferSize * 2;

	Name = "PitchDetector";

	auto& muteParam = AddParameter();
	muteParam.Name = "Mute";
	muteParam.SourceVariable = &muteOutput;
	muteParam.IsAdvanced = true;
	muteParam.ParameterType = PARAMETER_TYPE_BOOL;
	muteParam.MinValue = 0;
	muteParam.MaxValue = 1;
	muteParam.DefaultValue = 1;

	auto& pitchParam = AddParameter();
	pitchParam.Name = "Pitch";
	pitchParam.SourceVariable = &currentPitch;
	pitchParam.IsOutput = true;
	pitchParam.MinValue = 0;
	pitchParam.MaxValue = 10000;
	pitchParam.DefaultValue = currentPitch;

	buffer = new float[bufferSizeTimesTwo]();
}

float PitchDetector::GetCurrentPitch()
{
	return (float)currentPitch;
}

void PitchDetector::init(int newSamplingFreq)
{
	StompBox::init(newSamplingFreq);

	decimation = std::max(1, (int)lround(newSamplingFreq / 48000.0));
	detectorRate = (float)newSamplingFreq / decimation;

	detector.Init(detectorRate, (size_t)bufferSize);
	peaks.resize((size_t)bufferSize / 2);	// Peaks cannot be closer than two samples

	instanceClear();
}

// Forget the last note, so the tuner never opens showing an old one
void PitchDetector::instanceClear()
{
	std::fill_n(buffer, bufferSizeTimesTwo, 0.0f);

	bufIndex = 0;
	samplesSinceDetect = 0;
	decimationCount = 0;
	decimationSum = 0;
	numRecent = 0;
	currentPitch = 0;
}

void PitchDetector::compute(int count, float* input0, float* output0)
{
	for (int i = 0; i < count; i++)
	{
		float val = input0[i];

		output0[i] = (muteOutput == 1) ? 0 : val;

		decimationSum += val;

		if (++decimationCount < decimation)
			continue;

		val = decimationSum / decimation;
		decimationSum = 0;
		decimationCount = 0;

		buffer[(bufIndex + bufferSize) % bufferSizeTimesTwo] = val;
		buffer[bufIndex++] = val;

		if (bufIndex == bufferSize)
			bufIndex = 0;

		samplesSinceDetect++;
	}

	if (samplesSinceDetect >= detectorRate / DETECTIONS_PER_SECOND)
	{
		samplesSinceDetect = 0;

		Publish(Detect(buffer + bufIndex));
	}
}

// The pitch of the window (oldest sample first), or 0 when it is too quiet or not a note
float PitchDetector::Detect(const float* window)
{
	double energy = 0;

	for (int i = 0; i < bufferSize; i++)
		energy += window[i] * window[i];

	if (!(energy > (double)MIN_LEVEL * MIN_LEVEL * bufferSize))
		return 0;

	size_t count = detector.DetectPeaks(std::span<const float>(window, (size_t)bufferSize), peaks, 0, LOWEST_PITCH);
	float clearest = 0;

	for (size_t i = 0; i < count; i++)
	{
		// Longer periods overlap less of the window. Compensate, or low notes look less clear than they are
		float period = detectorRate / peaks[i].Frequency;

		peaks[i].Clarity *= bufferSize / (bufferSize - period);
		clearest = std::max(clearest, peaks[i].Clarity);
	}

	if (clearest < MIN_CLARITY)
		return 0;

	for (size_t i = 0; i < count; i++)
	{
		if (peaks[i].Clarity >= PEAK_SHARE * clearest)
			return detectorRate / Refine(window, detectorRate / peaks[i].Frequency);
	}

	return 0;
}

// The autocorrelation overlaps less of the window the longer the lag, which pulls its peaks early: a low string read
// up to 10 cents sharp. Compare the newest half of the window with itself one period earlier instead, always over the
// same number of samples, then several periods earlier to divide what error is left.
float PitchDetector::Refine(const float* window, float period)
{
	const int half = bufferSize / 2;
	const float* newest = window + half;

	auto difference = [&](int lag)
	{
		float sum = 0;

		for (int i = 0; i < half; i++)
		{
			float delta = newest[i] - newest[i - lag];
			sum += delta * delta;
		}

		return sum;
	};

	for (int periods : { 1, std::clamp((int)((half - 2) / period), 1, 8) })
	{
		int lag = std::clamp((int)lround(period * periods), 2, half - 1);
		float before = difference(lag - 1), at = difference(lag), after = difference(lag + 1);

		for (int steps = 0; (steps < 16) && ((before < at) || (after < at)); steps++)
		{
			if (before < after)
			{
				if (--lag < 2)
					return period;

				after = at;
				at = before;
				before = difference(lag - 1);
			}
			else
			{
				if (++lag >= half)
					return period;

				before = at;
				at = after;
				after = difference(lag + 1);
			}
		}

		float curve = before - (2 * at) + after;

		if (!(curve > 0) || (before < at) || (after < at))
			return period;

		period = (lag + 0.5f * (before - after) / curve) / periods;
	}

	return period;
}

// The median of the last three readings: one stray reading, such as an octave jump, never reaches the display
void PitchDetector::Publish(float pitch)
{
	if (pitch <= 0)
	{
		numRecent = 0;
		currentPitch = 0;

		return;
	}

	recent[2] = recent[1];
	recent[1] = recent[0];
	recent[0] = pitch;
	numRecent = std::min(numRecent + 1, 3);

	currentPitch = (numRecent < 3) ? pitch :
		std::max(std::min(recent[0], recent[1]), std::min(std::max(recent[0], recent[1]), recent[2]));
}
