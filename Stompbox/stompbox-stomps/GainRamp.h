#pragma once

#include <algorithm>
#include <cmath>

// A linear dB ramp avoids a large first step when boosting from a deep cut.
class GainRamp
{
    int duration = 1, remaining = 0;
    float targetDb = 0;
    double current = 1, target = 1, ratio = 1;

public:
    void Reset(int sampleRate, float db)
    {
        duration = std::max(1, sampleRate / 125); // 8 ms, including at oversampled rates
        remaining = 0;
        targetDb = db;
        current = target = std::pow(10., db / 20.);
    }

    void SetTarget(float db)
    {
        if (db == targetDb || !std::isfinite(db)) return;
        targetDb = db;
        target = std::pow(10., db / 20.);
        ratio = std::pow(target / current, 1. / duration);
        remaining = duration;
    }

    float Next()
    {
        if (remaining > 0)
            current = --remaining == 0 ? target : current * ratio;
        return static_cast<float>(current);
    }
};
