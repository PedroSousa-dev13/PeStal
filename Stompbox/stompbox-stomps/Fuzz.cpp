#include <math.h>
#include <algorithm>
#include "Fuzz.h"

Fuzz::Fuzz()
{
	Name = "Fuzz";
	Description = "Simple fuzz simulation";

	level = 0.25;	// Noon with the taper below: near the level of the clean guitar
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
	levelParam.RangePower = 2;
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
	asymParam.Description = "Symmetry of the clipping: more bias, more even harmonics";

    auto& brightness = AddParameter();
    brightness.Name = "Tone";
    brightness.Description = "Treble after clipping, fully open at maximum";
    brightness.SourceVariable = &tone;
    brightness.DefaultValue = 1;
}

void Fuzz::init(int samplingFreq)
{
	StompBox::init(samplingFreq);

    const int factor = Oversampler::FactorFor(samplingFreq);
    oversampler.Init(factor);
    samplingFreq *= factor;
    instanceClear();
    toneMix = tone;
    driveMix = fuzz;
    levelMix = level;
    biasMix = asymmetry;
    octaveMix = octave;
    pole = 1 - std::exp(-6.2831853f * 650 / samplingFreq);
    slew = 1 - std::exp(-200.0f / samplingFreq);
    meanPole = 1 - std::exp(-6.2831853f * 60 / samplingFreq);
    offsetPole = 1 - std::exp(-6.2831853f * 8 / samplingFreq);
    envDecay = std::pow(.99f, 48000.0f / samplingFreq);
}

void Fuzz::instanceClear()
{
    dark = env = rectifiedMean = offset = 0;
    oversampler.Reset();
}

void Fuzz::compute(int count, float* input0, float* output0)
{
    oversampler.Process(input0, output0, count, [this](float* samples, int size) { Distort(size, samples, samples); });
}

void Fuzz::Distort(int count, const float* input0, float* output0)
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

        // Octave: rectify before the clipping, as octave fuzzes do. Afterwards the wave is nearly square, and a
        // rectified square is only an offset.
        const float rectified = std::abs(input0[i]);
        rectifiedMean += meanPole * (rectified - rectifiedMean);
        const float voiced = input0[i] + octaveMix * (2 * (rectified - rectifiedMean) - input0[i]);

        float biased = voiced + env * biasMix * .8f;
        float clipped = std::atan(biased * (5 + driveMix * 100)) * levelMix * .25f;

        // The bias leaves an offset that would push the amp after it off centre
        offset += offsetPole * (clipped - offset);
        clipped -= offset;

        dark += pole * (clipped - dark);
        output0[i] = clipped + (1 - toneMix) * (dark - clipped);
        env *= envDecay;
    }
}
