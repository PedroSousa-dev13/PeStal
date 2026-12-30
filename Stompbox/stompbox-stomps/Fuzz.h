#pragma once

#include "StompBox.h"
#include "Oversampler.h"

class Fuzz : public StompBox
{
private:
	float level;
	float fuzz;
	float octave;
	float asymmetry;

	float driveMix = 0, levelMix = 0, biasMix = 0, octaveMix = 0;
	float env = 0, envDecay = 0;
    float tone = 1, dark = 0, toneMix = 1, pole = 0, slew = 0;
    float rectifiedMean = 0, meanPole = 0, offset = 0, offsetPole = 0;
    Oversampler oversampler;

    void Distort(int count, const float* input, float* output);
public:
	Fuzz();
	~Fuzz() {}

	virtual void init(int samplingFreq);
	virtual void instanceClear() override;
	virtual void compute(int count, float* input, float* output);
};
