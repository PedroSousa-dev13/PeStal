#include "NAMMultiBand.h"
#include "Gain.h"

NAMMultiBand::NAMMultiBand(const FileType& fileType) :
	nam(fileType)
{
    Name = "NAMMulti";

	nam.InputGain = new Gain(0, -40, 40);
	nam.OutputVolume = new Gain(0, -40, 40);
	nam.OutputVolume->GetParameter("Gain")->Name = "Volume";

	auto& crossoverParam = AddParameter();
	crossoverParam.Name = "Freq";
	crossoverParam.Description = "Bass below this frequency stays clean. Use NAM for full-range drive.";
	crossoverParam.MinValue = 10;
	crossoverParam.MaxValue = 1000;
	crossoverParam.SourceVariable = &crossoverFreq;
	crossoverParam.DefaultValue = crossoverFreq;
	crossoverParam.RangePower = 3;
	crossoverParam.DisplayFormat = "{0:0}hz";

	AddParameter(*nam.GetParameter("Gain")).Description = "Drive above the crossover only. Use NAM to drive the entire signal.";
	AddParameter(*nam.GetParameter("Volume"));

	auto& modelParam = AddParameter(*nam.GetParameter("Model"));
	modelParam.Stomp = this;
}

void NAMMultiBand::init(int samplingFreq)
{
    nam.init(samplingFreq);
	nam.InputGain->init(samplingFreq);
	nam.OutputVolume->init(samplingFreq);

	crossover.Prepare(samplingFreq);
	crossover.Reset();
}

float NAMMultiBand::GetParameterValue(const StompBoxParameter& parameter)
{
	if (parameter.Name == "Model")
	{
		return nam.GetParameter("Model")->GetValue();
	}

	return *(parameter.SourceVariable);
}


void NAMMultiBand::SetParameterValue(StompBoxParameter &parameter, float value)
{
	StompBox::SetParameterValue(parameter, value);

	if (parameter.Name == "Model")
	{
		nam.GetParameter("Model")->SetValue(value);
	}
}

void NAMMultiBand::compute(int count, float* input, float* output)
{
	float* bands[] = { splitBuf[0], splitBuf[1] };

	crossover.Freq = crossoverFreq;
	for (int pos = 0; pos < count; )
	{
		const int chunk = std::min(ChunkSize, count - pos);
		crossover.Process(input + pos, bands, chunk);
		nam.InputGain->compute(chunk, bands[1], bands[1]);
		nam.ProcessChunk(chunk, bands[1], output + pos, pos + chunk == count);
		nam.OutputVolume->compute(chunk, output + pos, output + pos);

		for (int i = 0; i < chunk; ++i)
			output[pos + i] += bands[0][i];
		pos += chunk;
	}
}
