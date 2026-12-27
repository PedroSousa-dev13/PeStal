#pragma once

#include "StompBox.h"

class Fuzz : public StompBox
{
private:
	float level;
	float fuzz;
	float octave;
	float asymmetry;

	float driveMix = 0, levelMix = 0, biasMix = 0, octaveMix = 0;
	float env = 0;
    float tone = 1, dark = 0, toneMix = 1, pole = 0, slew = 0;
public:
	Fuzz();
	~Fuzz() {}

	virtual void init(int samplingFreq);
	virtual void compute(int count, float* input, float* output);
};
