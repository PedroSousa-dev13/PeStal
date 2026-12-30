#include "Octave.h"

#include <algorithm>
#include <cmath>

void Octave::LowPass::Set(double hz, double sampleRate)
{
	const double w = 6.283185307179586 * std::min(hz, sampleRate * 0.45) / sampleRate;
	const double c = std::cos(w), alpha = std::sin(w) * 0.7071067811865476;
	const double norm = 1 / (1 + alpha);

	b0 = b2 = (1 - c) * 0.5 * norm;
	b1 = (1 - c) * norm;
	a1 = -2 * c * norm;
	a2 = (1 - alpha) * norm;
}

Octave::Octave()
{
	Name = "Octave";
	Description = "Octave-down and octave-up voices with the direct signal";

	auto add = [this](const char* name, float& value, float max, const char* format, const char* description)
	{
		auto& param = AddParameter();
		param.Name = name;
		param.SourceVariable = &value;
		param.MaxValue = max;
		param.DefaultValue = value;
		param.DisplayFormat = format;
		param.Description = description;

		if (max > 1)
			param.Step = 1;
	};

	add("Sub", sub, 100, "{0:0}", "Level of the octave-down voice");
	add("Dry", dry, 100, "{0:0}", "Level of the direct signal");
	add("Tone", tone, 1, "{0:0.00}", "Brightness of the octave-down voice");
	add("Up", upper, 100, "{0:0}", "Level of the octave-up voice");
}

void Octave::SetMixes()
{
	subMix = sub * 0.01f;
	dryMix = dry * 0.01f;
	upMix = upper * 0.01f;
	toneMix = tone;
}

void Octave::init(int samplingFreq)
{
	StompBox::init(samplingFreq);

	// The longer window holds two periods of a low B; the upper voice gets the shorter, tighter one
	down.SetSemitones(-12);
	down.SetWindow(Shifter::Window::Ms40);
	down.Init(samplingFreq);

	up.SetSemitones(12);
	up.SetWindow(Shifter::Window::Ms30);
	up.Init(samplingFreq);

	upInput.Set(9000, samplingFreq);	// an octave up, anything above would fold back

	instanceClear();
	SetMixes();
}

void Octave::instanceClear()
{
	down.Reset();
	up.Reset();
	downTone.Clear();
	upInput.Clear();
}

void Octave::compute(int count, float* input, float* output)
{
	const float slew = 1 - std::exp(-200.0f / samplingFreq);
	const float chunkSlew = 1 - std::exp((-200.0f * CHUNK) / samplingFreq);
	float low[CHUNK], high[CHUNK];

	for (int pos = 0; pos < count; pos += CHUNK)
	{
		const int chunk = std::min(CHUNK, count - pos);
		const float* in = input + pos;
		float* lowOut = low;
		float* highBuffer = high;

		down.Process(AudioDsp::ChannelView<const float>(&in, 1, (size_t)chunk), AudioDsp::ChannelView<float>(&lowOut, 1, (size_t)chunk));

		for (int i = 0; i < chunk; i++)
			high[i] = upInput.Process(in[i]);

		up.Process(AudioDsp::ChannelView<const float>(&highBuffer, 1, (size_t)chunk), AudioDsp::ChannelView<float>(&highBuffer, 1, (size_t)chunk));

		// 400 Hz to 4 kHz, exponentially
		toneMix += chunkSlew * (tone - toneMix);
		downTone.Set(400 * std::pow(10.0, toneMix), samplingFreq);

		for (int i = 0; i < chunk; i++)
		{
			subMix += slew * ((sub * 0.01f) - subMix);
			dryMix += slew * ((dry * 0.01f) - dryMix);
			upMix += slew * ((upper * 0.01f) - upMix);

			output[pos + i] = (dryMix * in[i]) + (subMix * downTone.Process(low[i])) + (upMix * high[i]);
		}
	}
}
