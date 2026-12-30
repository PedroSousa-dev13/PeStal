#pragma once

#include "StompBox.h"

class Tremolo : public StompBox
{
private:
	float speed;
	float depth;
	float shape;
	float phase = 0;	// Of one cycle, 0 to 1. Counting seconds in a float ran fast after minutes and stopped after ten
	float depthMix = 0, shapeMix = 1;
public:
	Tremolo();
	~Tremolo() {}

	virtual void init(int samplingFreq);
	virtual void compute(int count, float* input, float* output);
};
