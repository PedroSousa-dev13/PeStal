#pragma once

#include "StompBox.h"
#include "NAM.h"
#include "SymDsp/CrossoverDsp.h"

class NAMMultiBand : public StompBox
{
private:
	NAM nam;
	CrossoverDsp crossover;

	float crossoverFreq = 300;
	static constexpr int ChunkSize = 4096;
	float splitBuf[2][ChunkSize];

public:

	NAMMultiBand(const FileType& fileType);
	virtual ~NAMMultiBand() {}
    bool PrepareAudioBlock() override { return nam.PrepareAudioBlock(); }
	virtual void init(int samplingFreq);
	float GetParameterValue(const StompBoxParameter& parameter) override;
	void SetParameterValue(StompBoxParameter& parameter, float value) override;
	virtual void compute(int count, float* input, float* output) override;
};