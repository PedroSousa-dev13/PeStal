#pragma once

#include "StompBox.h"

#include <string>
#include <vector>

// Speaker/mic placement simulation, the PeStal answer to DuFFuL's CAB page mic controls.
// Two parallel mic chains (A/B) colour the cab IR signal the way a physical mic does:
//   position (height on the cone): centre bright -> edge dark (high shelf)
//   angle (off-axis):                darkens with a low-pass, like a cone's beaming
//   distance:                        proximity low-shelf boost
//   mic type:                        fixed colour per type (Dynamic/Ribbon/Condenser)
// A/B are crossfaded by Blend and can be phase-inverted, as on a real two-mic cab.
//
// Stage 1: approximation with RBJ biquads, no per-position IRs.
class MicSim : public StompBox
{
public:
    MicSim();

    void compute(int count, float* input, float* output) override;

private:
    struct Biquad
    {
        float b0 = 1, b1 = 0, b2 = 0, a1 = 0, a2 = 0;
        float z1 = 0, z2 = 0;

        void identity() { b0 = 1; b1 = 0; b2 = 0; a1 = 0; a2 = 0; z1 = 0; z2 = 0; }
        void lowPass(float freq, float q, float sampleRate);
        void lowShelf(float freq, float gainDb, float sampleRate);
        void highShelf(float freq, float gainDb, float sampleRate);
        void peaking(float freq, float gainDb, float q, float sampleRate);
        float process(float x);
    };

    struct MicChain
    {
        Biquad typeA, typeB;   // mic colour
        Biquad position;       // height on the cone
        Biquad angle;          // off-axis
        Biquad distance;       // proximity
    };

    MicChain micA, micB;

    // Parameter backing values
    float micAType = 0, micAPosition = 0.5f, micAAngle = 0, micADistance = 0;
    float micBType = 1, micBPosition = 0.5f, micBAngle = 0, micBDistance = 0;
    float blend = 0.5f;
    float phaseA = 0, phaseB = 0;

    void updateCoefficients(int sampleRate);
};