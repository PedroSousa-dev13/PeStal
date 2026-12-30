#include "MicSim.h"

#include <algorithm>
#include <cmath>
#include <utility>

// ---- RBJ cookbook biquads ----

static constexpr double TWO_PI = 6.283185307179586;

// A filter at or above half the sample rate would be unstable
static double safeFreq(double freq, double sampleRate)
{
    return std::min(freq, sampleRate * 0.45);
}

void MicSim::Biquad::lowPass(double freq, double q, double sampleRate)
{
    double w0 = TWO_PI * safeFreq(freq, sampleRate) / sampleRate;
    double cw = cos(w0);
    double alpha = sin(w0) / (2 * q);
    double a0 = 1 + alpha;

    b0 = b2 = ((1 - cw) * 0.5) / a0;
    b1 = (1 - cw) / a0;
    a1 = (-2 * cw) / a0;
    a2 = (1 - alpha) / a0;
}

void MicSim::Biquad::peaking(double freq, double gainDb, double q, double sampleRate)
{
    double a = pow(10, gainDb / 40);
    double w0 = TWO_PI * safeFreq(freq, sampleRate) / sampleRate;
    double cw = cos(w0);
    double alpha = sin(w0) / (2 * q);
    double a0 = 1 + alpha / a;

    b0 = (1 + alpha * a) / a0;
    b1 = a1 = (-2 * cw) / a0;
    b2 = (1 - alpha * a) / a0;
    a2 = (1 - alpha / a) / a0;
}

void MicSim::Biquad::lowShelf(double freq, double gainDb, double sampleRate)
{
    double a = pow(10, gainDb / 40);
    double w0 = TWO_PI * safeFreq(freq, sampleRate) / sampleRate;
    double cw = cos(w0);
    double beta = sqrt(2 * a) * sin(w0);
    double a0 = (a + 1) + (a - 1) * cw + beta;

    b0 = a * ((a + 1) - (a - 1) * cw + beta) / a0;
    b1 = 2 * a * ((a - 1) - (a + 1) * cw) / a0;
    b2 = a * ((a + 1) - (a - 1) * cw - beta) / a0;
    a1 = -2 * ((a - 1) + (a + 1) * cw) / a0;
    a2 = ((a + 1) + (a - 1) * cw - beta) / a0;
}

void MicSim::Biquad::highShelf(double freq, double gainDb, double sampleRate)
{
    double a = pow(10, gainDb / 40);
    double w0 = TWO_PI * safeFreq(freq, sampleRate) / sampleRate;
    double cw = cos(w0);
    double beta = sqrt(2 * a) * sin(w0);
    double a0 = (a + 1) - (a - 1) * cw + beta;

    b0 = a * ((a + 1) + (a - 1) * cw + beta) / a0;
    b1 = -2 * a * ((a - 1) + (a + 1) * cw) / a0;
    b2 = a * ((a + 1) + (a - 1) * cw - beta) / a0;
    a1 = 2 * ((a - 1) - (a + 1) * cw) / a0;
    a2 = ((a + 1) - (a - 1) * cw - beta) / a0;
}

double MicSim::Biquad::process(double x)
{
    double y = b0 * x + z1;

    z1 = b1 * x + z2 - a1 * y;
    z2 = b2 * x - a2 * y;

    return y;
}

// ---- One mic ----

void MicSim::Mic::update(double glide, double sampleRate)
{
    double target[NumControls];

    // Mic colour
    switch ((int)type)
    {
    case 1: // Ribbon: dark, mid-forward
        target[TopHz] = 9000;
        target[PresenceHz] = 5000;
        target[PresenceDb] = 0;
        target[BodyHz] = 300;
        target[BodyDb] = 2;
        break;

    case 2: // Condenser: extended, airy
        target[TopHz] = 20000;
        target[PresenceHz] = 11000;
        target[PresenceDb] = 3;
        target[BodyHz] = 300;
        target[BodyDb] = 0;
        break;

    default: // Dynamic (SM57-ish): presence peak
        target[TopHz] = 20000;
        target[PresenceHz] = 5000;
        target[PresenceDb] = 4;
        target[BodyHz] = 250;
        target[BodyDb] = -2;
        break;
    }

    // Across the cone: centre bright, edge dark
    target[Position] = 5 - 15 * position;

    // Off-axis: the cone beams, so angle darkens
    target[Angle] = 16000 - 13200 * angle;

    // Proximity
    target[Distance] = 8 * distance;

    bool moved = false;

    for (int i = 0; i < NumControls; i++)
    {
        double step = target[i] - current[i];

        if (step == 0)
            continue;

        // Close enough to have arrived: 0.001 dB, or a tenth of a Hz
        bool isHz = i == TopHz || i == PresenceHz || i == BodyHz || i == Angle;
        current[i] = fabs(step) < (isHz ? 0.1 : 0.001) ? target[i] : current[i] + step * glide;
        moved = true;
    }

    if (!moved)
        return;

    top.lowPass(current[TopHz], 0.707, sampleRate);
    presence.peaking(current[PresenceHz], current[PresenceDb], 1, sampleRate);
    body.peaking(current[BodyHz], current[BodyDb], 1, sampleRate);
    cone.highShelf(3000, current[Position], sampleRate);
    axis.lowPass(current[Angle], 0.707, sampleRate);
    proximity.lowShelf(200, current[Distance], sampleRate);
}

double MicSim::Mic::process(double x)
{
    return proximity.process(axis.process(cone.process(body.process(presence.process(top.process(x))))));
}

void MicSim::Mic::clear()
{
    for (Biquad* filter : { &top, &presence, &body, &cone, &axis, &proximity })
        filter->clear();
}

// ---- MicSim ----

static const std::vector<std::string> MicTypes = { "Dynamic", "Ribbon", "Condenser" };

MicSim::MicSim()
{
    Name = "MicSim";
    Description = "Mic placement and colour for the cab (DuFFuL-style CAB page)";

    micB.type = 1;	// Two different mics from the start: two of the same in the same place are one mic

    auto add = [this](const std::string& name, float& target, int type, float max = 1)
    {
        auto& p = AddParameter();
        p.Name = name;
        p.SourceVariable = &target;
        p.MinValue = 0;
        p.MaxValue = max;
        p.DefaultValue = target;
        p.ParameterType = type;

        if (type == PARAMETER_TYPE_ENUM)
            p.EnumValues = &MicTypes;
    };

    for (auto [name, mic] : { std::pair<std::string, Mic*>{ "Mic A", &micA }, { "Mic B", &micB } })
    {
        add(name, mic->type, PARAMETER_TYPE_ENUM, 2);
        add(name + " Position", mic->position, PARAMETER_TYPE_KNOB);
        add(name + " Angle", mic->angle, PARAMETER_TYPE_KNOB);
        add(name + " Distance", mic->distance, PARAMETER_TYPE_KNOB);
        add(name + " Phase", mic->phase, PARAMETER_TYPE_BOOL);
    }

    add("Mic Blend", blend, PARAMETER_TYPE_KNOB);
}

void MicSim::init(int newSamplingFreq)
{
    StompBox::init(newSamplingFreq);

    starting = true;
    instanceClear();
}

void MicSim::instanceClear()
{
    micA.clear();
    micB.clear();
}

void MicSim::compute(int count, float* input, float* output)
{
    constexpr int STEP = 32;	// Samples between two moves of the filters

    const double sampleRate = samplingFreq > 0 ? samplingFreq : 48000;
    const double glide = 1 - exp(-STEP / (0.008 * sampleRate));
    const double gainGlide = 1 - exp(-1 / (0.008 * sampleRate));

    const double gainA = (1 - blend) * (micA.phase > 0.5f ? -1 : 1);
    const double gainB = blend * (micB.phase > 0.5f ? -1 : 1);

    if (starting)
    {
        micA.gain = gainA;
        micB.gain = gainB;
    }

    for (int start = 0; start < count; start += STEP)
    {
        micA.update(starting ? 1 : glide, sampleRate);
        micB.update(starting ? 1 : glide, sampleRate);
        starting = false;

        for (int i = start; i < std::min(start + STEP, count); i++)
        {
            micA.gain += (gainA - micA.gain) * gainGlide;
            micB.gain += (gainB - micB.gain) * gainGlide;

            const double x = input[i];

            output[i] = (float)(micA.process(x) * micA.gain + micB.process(x) * micB.gain);
        }
    }
}
