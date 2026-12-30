#pragma once

#include <vector>

#include "StompBox.h"
#include "AudioDsp/PitchDetector.h"

class PitchDetector : public StompBox
{
private:
	AudioDsp::PitchDetector<float> detector;
	std::vector<AudioDsp::PitchDetector<float>::Peak> peaks;
	int bufferSize;
	int bufferSizeTimesTwo;
	float* buffer;
	int bufIndex = 0;
	int samplesSinceDetect = 0;
	// The engine may run oversampled. The detector always listens near 48 kHz, so its window covers the same time
	int decimation = 1;
	int decimationCount = 0;
	float decimationSum = 0;
	float detectorRate = 0;
	float recent[3] = {};
	int numRecent = 0;
	float currentPitch = 0;
	float muteOutput = 1;

	float Detect(const float* window);
	float Refine(const float* window, float period);
	void Publish(float pitch);
public:
	PitchDetector(int bufferSize);
	~PitchDetector()
	{
		delete[] buffer;
	}

	virtual void init(int samplingFreq);
	virtual void instanceClear();
	virtual void compute(int count, float* input, float* output);

	float GetCurrentPitch();
};
