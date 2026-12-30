#pragma once
#include "StompBox.h"
#include <cmath>

// Broad post-capture voicing. Centre detents are unity. Shelf filters use
// RBJ slope 1, the mid and treble bands overlap like guitar amp controls.
class AmpTone final : public StompBox
{
    struct Filter
    {
        double b0 = 1, b1 = 0, b2 = 0, a1 = 0, a2 = 0;
        double z1 = 0, z2 = 0;
        double tick(double x)
        {
            double y = b0 * x + z1;
            z1 = b1 * x - a1 * y + z2;
            z2 = b2 * x - a2 * y;
            return y;
        }

        void set(int band, double db, double rate)
        {
            constexpr double hz[] = { 180, 700, 2400, 4400 };
            double f = hz[band] < rate * .44 ? hz[band] : rate * .44;
            double w = 6.283185307179586 * f / rate;
            double c = std::cos(w), s = std::sin(w), a = std::pow(10., db / 40.);
            double den;
            if (band == 1 || band == 2)
            {
                double alpha = s / (2 * (band == 1 ? .75 : .65));
                den = 1 + alpha / a;
                b0 = (1 + alpha * a) / den;
                b1 = a1 = -2 * c / den;
                b2 = (1 - alpha * a) / den;
                a2 = (1 - alpha / a) / den;
            }
            else
            {
                double sign = band == 0 ? 1 : -1;
                double u = a + 1, v = a - 1, beta = std::sqrt(2 * a) * s;
                den = u + sign * v * c + beta;
                b0 = a * (u - sign * v * c + beta) / den;
                b1 = 2 * a * (sign * v - u * c) / den;
                b2 = a * (u - sign * v * c - beta) / den;
                a1 = -2 * (sign * v + u * c) / den;
                a2 = (u + sign * v * c - beta) / den;
            }
        }
    };
    float target[4] = {};
    double current[4] = {};
    Filter stages[4];
    bool fresh = true;

public:
    AmpTone()
    {
        Name = "AmpTone";
        Category = PluginCategory::EQ;
        IsUserSelectable = false;
        Description = "Amp tone controls after the capture";
        const char* labels[] = { "Bass", "Middle", "Treble", "Presence" };
        for (int i = 0; i < 4; ++i)
        {
            auto& p = AddParameter();
            p.Name = labels[i];
            p.Description = "Post-capture tone in dB. Double-click to return to neutral.";
            p.SourceVariable = &target[i];
            p.MaxValue = i == 3 ? 9.f : 12.f;
            p.MinValue = -p.MaxValue;
            p.DefaultValue = 0;
            p.DisplayFormat = "{0:0.0}dB";
        }
    }

    void init(int rate) override
    {
        StompBox::init(rate);
        for (auto& stage : stages) stage = Filter{};
        fresh = true;
    }

    void instanceClear() override
    {
        for (auto& stage : stages) stage.z1 = stage.z2 = 0;
    }

    void compute(int count, float* input, float* output) override
    {
        double rate = samplingFreq > 0 ? samplingFreq : 48000.;
        // Smooth changes over ~8 ms, updating only moving filters each 32 samples.
        double step = 1. - std::exp(-32. / (.008 * rate));
        for (int base = 0; base < count; base += 32)
        {
            int end = base + 32 < count ? base + 32 : count;
            for (int i = 0; i < 4; ++i)
            {
                double goal = target[i];
                if (!fresh && current[i] == goal) continue;
                double delta = goal - current[i];
                current[i] = fresh || std::abs(delta) < .001 ? goal : current[i] + step * delta;
                stages[i].set(i, current[i], rate);
            }
            fresh = false;
            for (int n = base; n < end; ++n)
            {
                double x = input[n];
                for (auto& stage : stages) x = stage.tick(x);
                output[n] = (float)x;
            }
        }
    }
};
