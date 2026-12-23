#include <math.h>
#include <algorithm>

#include "PitchShift.h"

// TODO: Re-enabling resumes on stale audio. A disabled plugin's compute() isn't called, so the shifter can't tell it
// was switched off: on the first block back the tap reads whatever was in the rings when it stopped (up to a window's
// worth, 30 ms by default) before the onset re-sync or the next splice catches up. The fix needs either a way to
// notice the gap (comparing against a global block counter) or a hook on StompBox when Enabled turns on, from which
// to call shifter.Reset().

PitchShift::PitchShift()
{
	Name = "PitchShift";
	Description = "Polyphonic pitch shifter";

	auto& shiftParam = AddParameter();
	shiftParam.Name = "Shift";
	shiftParam.MinValue = -12;
	shiftParam.MaxValue = 12;
	shiftParam.SourceVariable = &shift;
	shiftParam.DefaultValue = shift;
	shiftParam.Step = 1;
	shiftParam.DisplayFormat = "{0:0}st";
	shiftParam.Description = "Pitch shift in semitones";

	auto& fineParam = AddParameter();
	fineParam.Name = "Fine";
	fineParam.MinValue = -1;
	fineParam.MaxValue = 1;
	fineParam.SourceVariable = &fine;
	fineParam.DefaultValue = fine;
	fineParam.DisplayFormat = "{0:0.00}st";
	fineParam.Description = "Fine tuning, up to a semitone either way";

	for (int window : Shifter::WINDOW_MS)
	{
		windowValues.push_back(std::to_string(window) + "ms");
	}

	auto& windowParam = AddParameter();
	windowParam.Name = "Buffer";
	windowParam.ParameterType = PARAMETER_TYPE_ENUM;
	windowParam.EnumValues = &windowValues;
	windowParam.MinValue = 0;
	windowParam.MaxValue = (float)windowValues.size() - 1;
	windowParam.SourceVariable = &window;
	windowParam.DefaultValue = window;
	windowParam.IsAdvanced = true;

    auto& blend = AddParameter();
    blend.Name = "Mix";
    blend.SourceVariable = &mix;
    blend.MaxValue = blend.DefaultValue = 100;
    blend.Description = "Balance of direct and shifted voices";
	windowParam.Description = "Delay buffer size: shorter is tighter, longer handles lower notes (40ms for 5-string bass)";
}

void PitchShift::init(int samplingFreq)
{
	StompBox::init(samplingFreq);

	UpdateShifter();

	shifter.Init(samplingFreq);
}

void PitchShift::UpdateShifter()
{
	// Whole semitones, so a knob or a MIDI controller always lands in tune; Fine covers anything in between
	shifter.SetSemitones(roundf(shift) + fine);
    shifter.SetMix(mix * 0.01f);

	int windowIndex = std::clamp((int)window, 0, (int)Shifter::WINDOW_MS.size() - 1);

	shifter.SetWindow((Shifter::Window)windowIndex);
}

void PitchShift::compute(int count, float* input, float* output)
{
	UpdateShifter();

	shifter.Process(AudioDsp::ChannelView<const float>(&input, 1, (size_t)count), AudioDsp::ChannelView<float>(&output, 1, (size_t)count));
}
