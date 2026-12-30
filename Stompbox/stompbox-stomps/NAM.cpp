#include "NAM.h"

NAM::NAM(const FileType& fileType) :
    namLoader(fileType)
{
    Name = "NAM";
    Description = "Neural Amp Modeler capture playback";

    auto& modelParam = AddParameter();
    modelParam.Name = "Model";
    modelParam.SourceVariable = &modelIndex;
    modelParam.Description = "Selected NAM model";
    fileType.BindParameter(modelParam);

    auto& qualityParam = AddParameter();
    qualityParam.Name = "Quality";
    qualityParam.SourceVariable = &qualityScale;
    qualityParam.ParameterType = PARAMETER_TYPE_KNOB;
    qualityParam.DefaultValue = 1.0f;
    qualityParam.Description = "Model quality scale factor";
    qualityParam.MinValue = 0.0f;
    qualityParam.MaxValue = 1.0f;
    qualityParam.IsAdvanced = true;
}

void NAM::init(int samplingFreq)
{
    StompBox::init(samplingFreq);

    swap.Reset();

    // The model's rate conversion is set up as it loads
    if (namLoader.SetSampleRate(samplingFreq))
        namLoader.Reload();
}

void NAM::SetParameterValue(StompBoxParameter& parameter, float value)
{
    StompBox::SetParameterValue(parameter, value);

    if (parameter.Name == "Model")
    {
        namLoader.LoadIndex((int)modelIndex);
    }
}

void NAM::compute(int count, float* input, float* output)
{
    ProcessChunk(count, input, output, true);
}

void NAM::ProcessChunk(int count, float* input, float* output, bool last)
{
    // A model swap must wait until the next device block, even when NAMMulti splits it.
    auto nam = blockModel ? blockModel : namLoader.GetCurrentData();
    blockModel = last ? nullptr : nam;

    if (nam == nullptr)
    {
        memmove(output, input, count * sizeof(float));
        swap.Process(nullptr, output, count, samplingFreq);

        return;
    }

    NeuralAudio::NeuralModel* activeModel = nam->Model.get();

    // A model that was just swapped in starts at full quality
    if (activeModel != scaledModel)
    {
        scaledModel = activeModel;
        currentQualityScale = 1.0f;
    }

    if (qualityScale != currentQualityScale)
    {
        activeModel->SetQualityScaleFactor(qualityScale);

        currentQualityScale = qualityScale;
    }

    for (int i = 0; i < count; i++)
        output[i] = LimitCaptureDrive(input[i]);

    // At the model's rate (straight through when it matches the device's)
    nam->Adapter.Process(std::span<const float>(output, count), std::span<float>(output, count),
        [activeModel](std::span<const float> in, std::span<float> out)
        {
            activeModel->Process(in.data(), out.data(), in.size());
        });

    float adjustDB = activeModel->GetRecommendedOutputDBAdjustment();

    float modelLoudnessAdjustmentGain = (float)pow(10.0, adjustDB / 20.0);

    for (int i = 0; i < count; i++)
    {
        output[i] = IsFiniteSample(output[i]) ? output[i] * modelLoudnessAdjustmentGain : 0.0f;
    }

    swap.Process(nam, output, count, samplingFreq);
}