#pragma once

#include <filesystem>

#if _WIN32
#include "windows.h"
#endif

#include <math.h>
#include <algorithm>
#include <memory.h>
#include <sys/stat.h>
#include <fstream>
#include <iostream>
#include <memory>
#include <limits.h>

#include "StompBox.h"
#include "SwapSmoother.h"
#include "FileType.h"
#include "FiniteAudio.h"

#include "NeuralAudio/NeuralModel.h"
#include "AudioDsp/Resampler.h"

// A capture only knows inputs up to full scale, what it was trained on. Driven past that it stops distorting (or jumps
// in level): the amp turned clean as its gain went up. Below the knee samples pass untouched; above it they saturate
// towards full scale, so more gain is always more drive.
inline float LimitCaptureDrive(float sample)
{
	constexpr float knee = 0.8f, room = 1.0f - knee;

	if (!IsFiniteSample(sample))
		return 0.0f;

	const float level = std::abs(sample);

	return (level <= knee) ? sample : std::copysign(knee + (room * std::tanh((level - knee) / room)), sample);
}

// A loaded model, and the conversion between the device's rate and the model's (straight through when they match)
struct NAMModel
{
	std::unique_ptr<NeuralAudio::NeuralModel> Model;
	AudioDsp::RateAdapter<float> Adapter;
};

class NAMLoader : public FileLoader<NAMModel>
{
private:
	// The most samples the adapter converts at once (larger blocks go in pieces)
	static constexpr size_t MAX_BLOCK = 1024;

	int sampleRate = 0;	// Unknown until init: a preset sets the model before that

protected:
	NAMModel* LoadFromFile(const std::filesystem::path& loadPath) override
	{
		// Not before the sample rate is known: init loads it again
		if (sampleRate == 0)
			return nullptr;

		NeuralAudio::NeuralModel* model = modelLoader.CreateFromFile(loadPath);

		if (model == nullptr)
			return nullptr;

		NAMModel* nam = new NAMModel();

		nam->Model.reset(model);

		// Run the model at the rate it was trained at
		double modelRate = (model->GetSampleRate() > 0) ? model->GetSampleRate() : 48000;

		nam->Adapter.Init(sampleRate, modelRate, MAX_BLOCK);

		if (modelRate != sampleRate)
			std::cout << "NAM model rate " << modelRate << ", resampling from " << sampleRate << std::endl;

		return nam;
	}

public:
	NAMLoader(const FileType& fileType) :
		FileLoader<NAMModel>(fileType)
	{
	}

	// True if the rate changed
	bool SetSampleRate(int newSampleRate)
	{
		if (newSampleRate == sampleRate)
			return false;

		sampleRate = newSampleRate;

		return true;
	}

private:
	NeuralAudio::NeuralModelLoader modelLoader;
};

class NAM : public StompBox
{
private:
	float modelIndex = -1;
	float prevDCInput = 0;
	double prevDCOutput = 0;
	float qualityScale = 1.0f;
	float currentQualityScale = 1.0f;
	NeuralAudio::NeuralModel* scaledModel = nullptr;	// The model currentQualityScale was set on
	NAMLoader namLoader;
    NAMModel* blockModel = nullptr;
    SwapSmoother swap;

public:

	NAM(const FileType& fileType);
	virtual ~NAM() {}
    bool PrepareAudioBlock() override
    {
        blockModel = namLoader.GetCurrentData();
        return blockModel != nullptr;
    }
	virtual void init(int samplingFreq) override;
	void SetParameterValue(StompBoxParameter& parameter, float value) override;
	virtual void compute(int count, float* input, float* output) override;
	void ProcessChunk(int count, float* input, float* output, bool last);
};
