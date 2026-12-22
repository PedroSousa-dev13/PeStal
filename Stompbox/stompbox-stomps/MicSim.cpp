#include "MicSim.h"


#include <cmath>

// ---- RBJ cookbook biquads ----

void MicSim::Biquad::lowPass(float freq, float q, float sampleRate)
{
    float w0 = 2.0f * (float)M_PI * freq / sampleRate;
    float cw = cosf(w0), sw = sinf(w0);
    float alpha = sw / (2.0f * q);
    float a0 = 1.0f + alpha;

    b0 = ((1.0f - cw) * 0.5f) / a0;
    b1 = (1.0f - cw) / a0;
    b2 = b0;
    a1 = (-2.0f * cw) / a0;
    a2 = (1.0f - alpha) / a0;
}

void MicSim::Biquad::peaking(float freq, float gainDb, float q, float sampleRate)
{
    identity();

    if (fabsf(gainDb) < 0.01f)
        return;

    float A = powf(10.0f, gainDb / 40.0f);
    float w0 = 2.0f * (float)M_PI * freq / sampleRate;
    float cw = cosf(w0), sw = sinf(w0);
    float alpha = sw / (2.0f * q);
    float a0 = 1.0f + alpha / A;

    b0 = (1.0f + alpha * A) / a0;
    b1 = (-2.0f * cw) / a0;
    b2 = (1.0f - alpha * A) / a0;
    a1 = (-2.0f * cw) / a0;
    a2 = (1.0f - alpha / A) / a0;
}

float MicSim::Biquad::process(float x)
{
    float y = b0 * x + z1;

    z1 = b1 * x + z2 - a1 * y;
    z2 = b2 * x - a2 * y;

    return y;
}

// ---- MicSim ----

static const std::vector<std::string> MicTypes = { "Dynamic", "Ribbon", "Condenser" };

MicSim::MicSim()
{
    Name = "MicSim";
    Description = "Mic placement and colour for the cab (DuFFuL-style CAB page)";

    auto addFloat = [this](const std::string& name, float& target, float min, float max, float def)
    {
        auto& p = AddParameter();
        p.Name = name;
        p.SourceVariable = &target;
        p.MinValue = min;
        p.MaxValue = max;
        p.DefaultValue = def;
        p.ParameterType = PARAMETER_TYPE_KNOB;
        return p;
    };

    auto addType = [this](const std::string& name, float& target)
    {
        auto& p = AddParameter();
        p.Name = name;
        p.SourceVariable = &target;
        p.MinValue = 0;
        p.MaxValue = 2;
        p.DefaultValue = 0;
        p.ParameterType = PARAMETER_TYPE_ENUM;
        p.EnumValues = &MicTypes;
        return p;
    };

    auto addBool = [this](const std::string& name, float& target)
    {
        auto& p = AddParameter();
        p.Name = name;
        p.SourceVariable = &target;
        p.MinValue = 0;
        p.MaxValue = 1;
        p.DefaultValue = 0;
        p.ParameterType = PARAMETER_TYPE_BOOL;
        return p;
    };

    addType("Mic A", micAType);
    addFloat("Mic A Position", micAPosition, 0, 1, 0.5f);
    addFloat("Mic A Angle", micAAngle, 0, 1, 0);
    addFloat("Mic A Distance", micADistance, 0, 1, 0);
    addBool("Mic A Phase", phaseA);

    addType("Mic B", micBType);
    addFloat("Mic B Position", micBPosition, 0, 1, 0.5f);
    addFloat("Mic B Angle", micBAngle, 0, 1, 0);
    addFloat("Mic B Distance", micBDistance, 0, 1, 0);
    addBool("Mic B Phase", phaseB);

    addFloat("Mic Blend", blend, 0, 1, 0.5f);
}

void MicSim::updateCoefficients(int sampleRate)
{
    auto setMic = [this, sampleRate](MicChain& chain, float type, float position, float angle, float distance)
    {
        // Mic colour
        switch ((int)type)
        {
        case 1: // Ribbon: dark, mid-forward
            chain.typeA.lowPass(9000.0f, 0.707f, (float)sampleRate);
            chain.typeB.peaking(300.0f, 2.0f, 1.0f, (float)sampleRate);
            break;

        case 2: // Condenser: extended, airy
            chain.typeA.peaking(11000.0f, 3.0f, 1.0f, (float)sampleRate);
            chain.typeB.identity();
            break;

        default: // Dynamic (SM57-ish): presence peak
            chain.typeA.peaking(5000.0f, 4.0f, 1.0f, (float)sampleRate);
            chain.typeB.peaking(250.0f, -2.0f, 1.0f, (float)sampleRate);
            break;
        }

        // Height on the cone: centre bright, edge dark
        chain.position.peaking(3500.0f, 5.0f - 15.0f * position, 1.0f, (float)sampleRate);

        // Off-axis: the cone beams, so angle darkens
        float cutoff = 16000.0f - 13200.0f * angle;
        chain.angle.lowPass(cutoff, 0.707f, (float)sampleRate);

        // Proximity
        chain.distance.peaking(140.0f, 8.0f * distance, 1.0f, (float)sampleRate);
    };

    setMic(micA, micAType, micAPosition, micAAngle, micADistance);
    setMic(micB, micBType, micBPosition, micBAngle, micBDistance);
}

void MicSim::compute(int count, float* input, float* output)
{
    updateCoefficients(samplingFreq > 0 ? samplingFreq : 48000);

    float blendA = 1.0f - blend;
    float signA = phaseA > 0.5f ? -1.0f : 1.0f;
    float signB = phaseB > 0.5f ? -1.0f : 1.0f;

    for (int i = 0; i < count; i++)
    {
        float a = micA.distance.process(
            micA.angle.process(
                micA.position.process(
                    micA.typeB.process(micA.typeA.process(input[i])))));

        float b = micB.distance.process(
            micB.angle.process(
                micB.position.process(
                    micB.typeB.process(micB.typeA.process(input[i])))));

        a *= signA;
        b *= signB;

        output[i] = a * blendA + b * blend;
    }
}