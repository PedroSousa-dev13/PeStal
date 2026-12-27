#include <math.h>
#include <algorithm>
#include "Fuzz.h"

Fuzz::Fuzz()
{
	Name = "Fuzz";
	Description = "Simple fuzz simulation";

	level = 0.5;
	fuzz = 0.5;
	octave = 0;
	asymmetry = 0.5;

	auto& fuzzParam = AddParameter();
	fuzzParam.Name = "Fuzz";
	fuzzParam.SourceVariable = &fuzz;
	fuzzParam.DefaultValue = fuzz;
	fuzzParam.Description = "Fuzz effect strength";

	auto& levelParam = AddParameter();
	levelParam.Name = "Level";
	levelParam.SourceVariable = &level;
	levelParam.DefaultValue = level;
	levelParam.Description = "Effect output level";

	auto& octaveParam = AddParameter();
	octaveParam.Name = "Octave";
	octaveParam.ParameterType = PARAMETER_TYPE_BOOL;
	octaveParam.SourceVariable = &octave;
	octaveParam.DefaultValue = octave;
	octaveParam.Description = "Enable/disable octave effect";

	auto& asymParam = AddParameter();
	asymParam.Name = "Bias";
	asymParam.SourceVariable = &asymmetry;
	asymParam.DefaultValue = asymmetry;
	asymParam.IsAdvanced = true;
	asymParam.Description = "DC offset bias";

    auto& brightness = AddParameter();
    brightness.Name = "Tone";
    brightness.Description = "Treble after clipping, fully open at maximum";
    brightness.SourceVariable = &tone;
    brightness.DefaultValue = 1;
}

void Fuzz::init(int samplingFreq)
{
	StompBox::init(samplingFreq);
    dark = env = 0;
    toneMix = tone;
    driveMix = fuzz;
    levelMix = level;
    biasMix = asymmetry;
    octaveMix = octave;
    pole = 1 - std::exp(-6.2831853f * 650 / samplingFreq);
    slew = 1 - std::exp(-200.0f / samplingFreq);
}

void Fuzz::compute(int count, float* input0, float* output0)
{
    const float drive = fuzz, volume = level, bias = asymmetry, rectify = octave, brightness = tone;
    for (int i = 0; i < count; ++i)
    {
        driveMix += .5f * slew * (drive - driveMix);
        levelMix += slew * (volume - levelMix);
        biasMix += slew * (bias - biasMix);
        octaveMix += slew * (rectify - octaveMix);
        toneMix += slew * (brightness - toneMix);

        env = std::max(env, std::abs(input0[i]));
        float biased = input0[i] + env * biasMix * .8f;
        float clipped = std::atan(biased * (5 + driveMix * 100)) * levelMix * .25f;
        clipped += octaveMix * (std::abs(clipped) - clipped);
        dark += pole * (clipped - dark);
        output0[i] = clipped + (1 - toneMix) * (dark - clipped);
        env *= .99f;
    }
}
