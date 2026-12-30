#include "GuitarConvolver.h"

GuitarConvolver::GuitarConvolver(const FileType& fileType) :
    irLoader(fileType)

{
    Name = "Cabinet";
    Description = "Cabinet impulse response playback";

    auto& impulseParam = AddParameter();
    impulseParam.Name = "Impulse";
    impulseParam.SourceVariable = &impulseIndex;
    impulseParam.Description = "Selected impulse response";
    fileType.BindParameter(impulseParam);

    auto& dryParam = AddParameter();
    dryParam.Name = "Dry";
    dryParam.SourceVariable = &dry;
    dryParam.DefaultValue = 0;
    dryParam.Description = "Strength of original signal";

    auto& wetParam = AddParameter();
    wetParam.Name = "Wet";
    wetParam.SourceVariable = &wet;
    wetParam.DefaultValue = 1;
    wetParam.Description = "Strength of impulse response output";
}

void GuitarConvolver::EnableTailControls()
{
    tailControls = true;
    irLoader.EnableEarly();
    auto add = [this](const char* name, float& value, float lo, float hi, const char* text, bool advanced = false, float power = 1)
    {
        auto& param = AddParameter();
        param.Name = name;
        param.Description = text;
        param.MinValue = lo;
        param.MaxValue = hi;
        param.DefaultValue = value;
        param.SourceVariable = &value;
        param.IsAdvanced = advanced;
        param.RangePower = power;
    };
    add("PreDelay", preDelay, 0, 200, "Delay the IR only, in milliseconds", false, 2);
    add("Decay", decay, 0, 100, "From short early reflections to the complete original IR");
    add("Tone", tone, 0, 1, "Brightness of the IR");
    add("LowCut", lowCut, 20, 500, "Bass cut in Hz. Minimum bypasses the filter", true, 2);
    add("HighCut", highCut, 1000, 20000, "Treble cut in Hz. Maximum bypasses the filter", true, 2);
}

void GuitarConvolver::init(int samplingFreq)
{
    StompBox::init(samplingFreq);

    if (tailControls)
    {
        delayLine.assign(samplingFreq / 5 + 2, 0);
        cursor = 0;
        starting = true;
        dark = bass = treble = 0;
    }
    mixStarting = true;
    swap.Reset();

    // The IR is resampled to the rate as it loads
    if (irLoader.SetSampleRate(samplingFreq))
        irLoader.Reload();
}

void GuitarConvolver::instanceClear()
{
    if (auto conv = irLoader.GetCurrentData())
    {
        conv->Reset();

        if (conv->early)
            conv->early->Reset();
    }

    std::fill(delayLine.begin(), delayLine.end(), 0.0f);
    dark = bass = treble = 0;
    swap.Clear();
}

void GuitarConvolver::SetParameterValue(StompBoxParameter &parameter, float value)
{
    StompBox::SetParameterValue(parameter, value);

    if (parameter.Name == "Impulse")
    {
        irLoader.LoadIndex((int)impulseIndex);
    }
}

void GuitarConvolver::compute(int count, float* input, float* output)
{
    auto conv = irLoader.GetCurrentData();

    if (conv == nullptr)
    {
        memmove(output, input, count * sizeof(float));
        swap.Process(conv, output, count, samplingFreq);

        return;
    }

    if (mixStarting)
    {
        wetMix = wet;
        dryMix = dry;
        mixStarting = false;
    }

    if (!tailControls && (wetMix == 1) && (dryMix == 0) && (wet == 1) && (dry == 0))
    {
        conv->Process(std::span<const float>(input, count), std::span<float>(output, count));
        swap.Process(conv, output, count, samplingFreq);

        return;
    }

    // Mixed: convolve a chunk at a time into a buffer, as input and output may be the same
    constexpr int CHUNK = 256;
    float wetBuffer[CHUNK], early[CHUNK];
    const float targetDelay = preDelay * 0.001f * samplingFreq;
    const float slew = 1 - std::exp(-200.0f / samplingFreq);
    auto coefficient = [this](float hz) { return 1 - std::exp(-6.2831853f * hz / samplingFreq); };
    const float tonePole = coefficient(900), hp = coefficient(lowCut), lp = coefficient(highCut);
    if (starting)
    {
        lengthMix = decay * 0.01f;
        brightness = tone;
        delaySamples = targetDelay;
        hpMix = lowCut > 20;
        lpMix = highCut < 20000;
        starting = false;
    }

    for (int pos = 0; pos < count; pos += CHUNK)
    {
        int chunk = std::min(CHUNK, count - pos);

        conv->Process(std::span<const float>(input + pos, chunk), std::span<float>(wetBuffer, chunk));

        if (conv->early)
        {
            conv->early->Process(std::span<const float>(input + pos, chunk), std::span<float>(early, chunk));
            for (int i = 0; i < chunk; ++i)
            {
                lengthMix += slew * (decay * 0.01f - lengthMix);
                brightness += slew * (tone - brightness);
                delaySamples += slew * (targetDelay - delaySamples);
                hpMix += slew * (float(lowCut > 20) - hpMix);
                lpMix += slew * (float(highCut < 20000) - lpMix);
                float v = wetBuffer[i] + (1 - lengthMix) * (early[i] - wetBuffer[i]);
                dark += tonePole * (v - dark);
                v += (1 - brightness) * (dark - v);
                bass += hp * (v - bass);
                v -= hpMix * bass;
                treble += lp * (v - treble);
                v += lpMix * (treble - v);
                delayLine[cursor] = v;
                size_t offset = (size_t)delaySamples;
                size_t index = (cursor + delayLine.size() - offset) % delayLine.size();
                float prev = delayLine[index == 0 ? delayLine.size()-1 : index-1];
                wetBuffer[i] = delayLine[index] + (delaySamples - offset) * (prev - delayLine[index]);
                if (++cursor == delayLine.size()) cursor = 0;
            }
        }
        for (int sample = 0; sample < chunk; sample++)
        {
            wetMix += slew * (wet - wetMix);
            dryMix += slew * (dry - dryMix);
            output[pos + sample] = (wetBuffer[sample] * wetMix) + (input[pos + sample] * dryMix);
        }
    }

    // Arrived (the glide itself never quite does), so the plain path can take over
    if ((std::abs(wet - wetMix) < 1e-4f) && (std::abs(dry - dryMix) < 1e-4f))
    {
        wetMix = wet;
        dryMix = dry;
    }

    swap.Process(conv, output, count, samplingFreq);
}
