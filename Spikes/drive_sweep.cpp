// g++ -std=c++20 -IStompbox/stompbox-core -IStompbox/stompbox-stomps Spikes/drive_sweep.cpp Stompbox/stompbox-core/StompBox.cpp Stompbox/stompbox-stomps/{Gain,Fuzz,GraphicEqualizer}.cpp -o /tmp/drive_sweep
#include <algorithm>
#include <cmath>
#include <iostream>
#include <vector>
#include "Fuzz.h"
#include "Gain.h"
#include "GraphicEqualizer.h"
#include "SymDspStomp.h"
#include "SymDsp/DistortionDsp.h"

// A constant input isolates the discontinuity introduced by a control change.
bool step(StompBox& effect, const char* name, int rate, float low, float high)
{
    auto* p = effect.GetParameter(name);
    p->SetValue(low);
    effect.init(rate);
    std::vector<float> input(rate / 20, .01f), output(input.size());
    effect.compute(input.size(), input.data(), output.data());
    float start = output.back(), previous = start, peak = 0;
    p->SetValue(high);
    for (int pos = 0; pos < (int)input.size(); pos += 63)
        effect.compute(std::min(63, (int)input.size() - pos), input.data() + pos, output.data() + pos);
    for (float sample : output)
    {
        if (!std::isfinite(sample)) return false;
        peak = std::max(peak, std::abs(sample - previous));
        previous = sample;
    }
    float change = output.back() - start;
    std::cout << rate << " " << effect.Name << " " << name << " peak step / change: " << peak / change << " first ratio: " << output.front() / start << '\n';
    return change > .001f && peak < .04f * change && output.front() < start * 1.05f;
}

bool sweep(int rate)
{
    Gain gain(0, -40, 40);
    SymDspStomp<DistortionDsp> drive;
    drive.GetParameter("Drive")->SetValue(.85f);
    gain.init(rate);
    drive.init(rate);
    const int count = rate / 100;
    const double omega = 4 * std::acos(-1.) / count;
    std::vector<float> block(count);
    for (int b = 0; b < 100; ++b)
    {
        gain.GetParameter("Gain")->SetValue(12.f * std::abs(b - 50) / 50);
        for (int i = 0; i < count; ++i) block[i] = .08f * std::sin(omega * i);
        gain.compute(count, block.data(), block.data());
        drive.compute(count, block.data(), block.data());
        // A dry sine has no third harmonic. Check every block, not just the settled output.
        double third = 0;
        for (int i = 0; i < count; ++i) third += block[i] * std::sin(3 * omega * i);
        if (!std::isfinite(third) || std::abs(third) / count < .02)
        {
            std::cerr << rate << " Hz: weak third harmonic in block " << b << '\n';
            return false;
        }
    }
    return true;
}

int main()
{
    bool ok = true;
    for (int rate : {44100, 48000, 96000, 192000})
    {
        Gain gain(0, -40, 40);
        Fuzz fuzz;
        float hz = 100;
        GraphicEqualizer eq(1, &hz, 1);
        ok &= step(gain, "Gain", rate, -40, 40);
        ok &= step(eq, "Vol", rate, -15, 15);
        ok &= step(fuzz, "Fuzz", rate, 0, 1);
        ok &= step(fuzz, "Level", rate, .1f, 1);
        ok &= sweep(rate);
    }
    return ok ? 0 : 1;
}
