#pragma once

#include "StompBox.h"

#include <string>
#include <vector>

// Speaker/mic placement simulation, the PeStal answer to DuFFuL's CAB page mic controls.
// Two parallel mic chains (A/B) colour the cab IR signal the way a physical mic does:
//   position (across the cone):      centre bright -> edge dark (high shelf)
//   angle (off-axis):                darkens with a low-pass, like a cone's beaming
//   distance:                        proximity low-shelf boost
//   mic type:                        fixed colour per type (Dynamic/Ribbon/Condenser)
// A/B are crossfaded by Blend and can be phase-inverted, as on a real two-mic cab.
//
// Every control glides, so a mic can be dragged across the cone while playing.
// Stage 1: approximation with RBJ biquads, no per-position IRs.
class MicSim : public StompBox
{
public:
    MicSim();

    void init(int samplingFreq) override;
    void instanceClear() override;
    void compute(int count, float* input, float* output) override;

private:
    // Setting a filter keeps its state: it runs on while its control moves
    struct Biquad
    {
        double b0 = 1, b1 = 0, b2 = 0, a1 = 0, a2 = 0;
        double z1 = 0, z2 = 0;

        void lowPass(double freq, double q, double sampleRate);
        void peaking(double freq, double gainDb, double q, double sampleRate);
        void lowShelf(double freq, double gainDb, double sampleRate);
        void highShelf(double freq, double gainDb, double sampleRate);
        double process(double x);
        void clear() { z1 = z2 = 0; }
    };

    // What a mic's filters are set to
    enum Control { TopHz, PresenceHz, PresenceDb, BodyHz, BodyDb, Position, Angle, Distance, NumControls };

    struct Mic
    {
        float type = 0, position = 0.5f, angle = 0, distance = 0, phase = 0;	// The parameters

        double current[NumControls] = {};
        double gain = 0;	// Blend and polarity
        Biquad top, presence, body, cone, axis, proximity;

        void update(double glide, double sampleRate);
        double process(double x);
        void clear();
    };

    Mic micA, micB;
    float blend = 0.5f;
    bool starting = true;	// Take the settings as they are instead of gliding to them
};
