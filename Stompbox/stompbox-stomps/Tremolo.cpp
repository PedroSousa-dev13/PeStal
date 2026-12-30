#include <math.h>
#include <algorithm>
#include "Tremolo.h"

Tremolo::Tremolo()
{
	Name = "Tremolo";
	Description = "Tremolo (volume modulation) effect";

	speed = 5;
	depth = 0.8f;
	shape = 0.5;

	auto& speedParam = AddParameter();
	speedParam.Name = "Speed";
	speedParam.SourceVariable = &speed;
	speedParam.MinValue = 1;
	speedParam.MaxValue = 20;
	speedParam.Step = 0.1f;
	speedParam.RangePower = 2;
	speedParam.CanSyncToHostBPM = speedParam.BPMSyncIsRate = true;
	speedParam.DefaultValue = speed;
	speedParam.DisplayFormat = "{0:0.0}hz";
	speedParam.Description = "Modulation speed";

	auto& depthParam = AddParameter();
	depthParam.Name = "Depth";
	//Parameters[TREMOLO_DEPTH].MinValue = -12;
	//Parameters[TREMOLO_DEPTH].MaxValue = 0;
	depthParam.DefaultValue = depth;
	depthParam.SourceVariable = &depth;
	depthParam.Description = "Amount of modulation volume variance";

	auto& shapeParam = AddParameter();
	shapeParam.Name = "Shape";
	shapeParam.MinValue = .05f;
	shapeParam.DefaultValue = shape;
	shapeParam.SourceVariable = &shape;
	shapeParam.Description = "Smooth vs squared modulation shape";
}

void Tremolo::init(int samplingFreq)
{
	StompBox::init(samplingFreq);

	phase = 0;
	depthMix = depth;
	shapeMix = shape;
}

void Tremolo::compute(int count, float* input0, float* output0)
{
	const float linearGain = std::pow(10.0f, 0.05f * shape);
	const float slew = 1 - std::exp(-200.0f / samplingFreq);
	const float step = speed / samplingFreq;

	for (int i = 0; i < count; i++)
	{
		depthMix += slew * (depth - depthMix);
		shapeMix += slew * (shape - shapeMix);

		// Rounded towards a square as Shape goes down
		const float lfo = std::atan(std::sin(phase * 6.2831853f) / shapeMix) / std::atan(1 / shapeMix);

		output0[i] = input0[i] * (1 - (depthMix * (1 + lfo) * 0.5f)) * linearGain;

		phase += step;

		if (phase >= 1)
			phase -= 1;
	}
}
