#pragma once

#include "StompBox.h"

#include "AudioDsp/PitchShifter.h"

// A voice an octave down and one an octave up, mixed with the direct signal. Both use the PitchShift pedal's engine,
// which splices in step with the note: the fixed window this pedal had before could only land on multiples of 25 Hz
// from the note, so the low E's octave sounded at 32 Hz instead of 41.
class Octave : public StompBox
{
private:
	using Shifter = AudioDsp::PitchShifter<float>;

	// Second-order Butterworth low-pass
	struct LowPass
	{
		double b0 = 1, b1 = 0, b2 = 0, a1 = 0, a2 = 0;
		double z1 = 0, z2 = 0;

		void Set(double hz, double sampleRate);

		void Clear()
		{
			z1 = z2 = 0;
		}

		float Process(float input)
		{
			const double output = (b0 * input) + z1;

			z1 = (b1 * input) - (a1 * output) + z2;
			z2 = (b2 * input) - (a2 * output);

			return (float)output;
		}
	};

	static constexpr int CHUNK = 64;

	Shifter down, up;
	LowPass downTone, upInput;
	float sub = 70;
	float dry = 100;
	float tone = 0.5f;
	float upper = 0;
	float subMix = 0, dryMix = 0, upMix = 0, toneMix = 0;

	void SetMixes();

public:
	Octave();
	virtual ~Octave() {}
	virtual void init(int samplingFreq) override;
	virtual void instanceClear() override;
	virtual void compute(int count, float* input, float* output) override;
};
