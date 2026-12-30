#pragma once

#include <filesystem>
#include <math.h>
#include <algorithm>
#include <cstring>
#include <memory>
#include <vector>

#include "AudioDsp/Convolution.h"
#include "AudioDsp/Worker.h"

#include "StompBox.h"
#include "AudioFile.h"
#include "FileType.h"
#include "SwapSmoother.h"

enum
{
	IMPUlSE_PARAM_SAMPLERATE
};

struct Convolution : AudioDsp::Convolver<float>
{
    std::unique_ptr<AudioDsp::Convolver<float>> early;
};

class IRLoader : public FileLoader<Convolution>
{
private:
	float epsilon = 0.0005; // -66dB RMS
	int maxIRSamples = 2048; // FIXME: should be based on sample rate
	int sampleRate = 0;	// Unknown until init: a preset sets the IR before that
	bool threaded = false;
    bool shorten = false;

protected:
	Convolution* LoadFromFile(const std::filesystem::path& loadPath) override
	{
		// Not before the sample rate is known: init loads it again
		if (sampleRate == 0)
			return nullptr;

		std::cout << "Loading IR from: " << PathToUtf8(loadPath) << std::endl;

		std::unique_ptr<AudioFileReader> fileReader = std::make_unique<AudioFileReader>(loadPath, (int)sampleRate, AudioFileChannels::First);

		float* waveData = fileReader->GetSamples();

		if ((waveData == nullptr) || (fileReader->NumSamples == 0))
		{
			std::cout << "** IR load failed" << std::endl;

			return nullptr;
		}

		size_t length = fileReader->NumSamples;

		if ((maxIRSamples > 0) && (length > (size_t)maxIRSamples))
			length = (size_t)maxIRSamples;

		// Trim the tail below epsilon: end 10 samples past the last run of more than 10 samples above it
		size_t numSamples = length;
		size_t numGreater = 0;

		for (size_t pos = length; pos > 0; pos--)
		{
			if (abs(waveData[pos - 1]) > epsilon)
			{
				numGreater++;

				if (numGreater > 10)
				{
					numSamples = std::min(length, pos + 10);

					break;
				}
			}
			else
			{
				numGreater = 0;
			}
		}

		std::cout << "IR size: " << fileReader->NumSamples << " trimmed to: " << numSamples << std::endl;

		std::vector<float> impulse(numSamples);

		float gain = (float)pow(10, -18 * 0.05);  // IRs are usually too loud

		for (size_t i = 0; i < numSamples; i++)
		{
			impulse[i] = waveData[i] * gain;
		}

		Convolution* conv = new Convolution();

		conv->SetImpulse(impulse);
        // Precompute a short version for continuous decay changes without disk I/O.
        if (shorten)
        {
            impulse.resize(std::min(impulse.size(), (size_t)(sampleRate / 8)));
            for (size_t i = 0; i < impulse.size(); ++i)
                impulse[i] *= std::exp(-69.07755f * (float)i / sampleRate);
            conv->early = std::make_unique<AudioDsp::Convolver<float>>();
            conv->early->SetImpulse(impulse);
        }

		// Long responses' later stages on a background thread, off the (single) audio thread's core
		if (threaded)
			conv->SetScheduler(AudioDsp::Worker::GetShared());

		return conv;
	}

public:
	IRLoader(const FileType& fileType) :
		FileLoader<Convolution>(fileType)
	{
	}

	void EnableEarly() { shorten = true; }

    void SetEpsilon(float newEpsilon)
	{
		epsilon = newEpsilon;
	}

	void SetMaxIRSamples(int maxSamples)
	{
		maxIRSamples = maxSamples;
	}

	void SetThreaded(bool newThreaded)
	{
		threaded = newThreaded;
	}

	// True if the rate changed
	bool SetSampleRate(int newSampleRate)
	{
		if (newSampleRate == sampleRate)
			return false;

		sampleRate = newSampleRate;

		return true;
	}
};


class GuitarConvolver : public StompBox
{
private:
	float impulseIndex = -1;
	float wet = 1;
	float dry = 0;
	IRLoader irLoader;
    std::vector<float> delayLine;
    size_t cursor = 0;
    bool tailControls = false;
    float preDelay = 0, decay = 100, tone = 1, lowCut = 20, highCut = 20000;
    float delaySamples = 0, lengthMix = 1, brightness = 1, dark = 0, bass = 0, treble = 0;
    float hpMix = 0, lpMix = 0;
    bool starting = true;
    // The mix glides to Wet and Dry
    float wetMix = 1, dryMix = 0;
    bool mixStarting = true;
    SwapSmoother swap;

public:
	GuitarConvolver(const FileType& fileType);
	virtual ~GuitarConvolver() {}
    void EnableTailControls();
	virtual void init(int samplingFreq) override;
	void SetParameterValue(StompBoxParameter& parameter, float value) override;
	void SetMaxIRSamples(int numSamples)
	{
		irLoader.SetMaxIRSamples(numSamples);
	}
	void SetIREpsilon(float epsilon)
	{
		irLoader.SetEpsilon(epsilon);
	}
	// Convolve long IRs' later parts on a background thread (for reverbs). Applies to IRs loaded after the call.
	void SetThreaded(bool threaded)
	{
		irLoader.SetThreaded(threaded);
	}
	virtual void instanceClear() override;
	virtual void compute(int count, float* input, float* output) override;
};