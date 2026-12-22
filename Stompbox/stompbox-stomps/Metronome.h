#pragma once

#include "StompBox.h"

// A practice metronome for PeStal. It is pinned in MasterOut (after the rig, before Master) and SUMS its
// clicks into the output exactly like AudioFilePlayer does — so the click never feeds the amp chain and
// stays under the master volume. Run starts/stops it and resets the clock to a clean downbeat; Beat is an
// output parameter the UI polls for its beat lamps.
class Metronome : public StompBox
{
public:
    Metronome();

    void init(int samplingFreq) override;
    void compute(int count, float* input, float* output) override;

private:
    // Parameter backing values
    float bpm = 120;
    float beats = 4;
    float subdivision = 0;   // 0 = quarter, 1 = eighth, 2 = triplet, 3 = sixteenth
    float accent = 1;
    float volume = 0.7f;
    float run = 0;
    float beatOut = -1;      // output: current beat (0-based), -1 when stopped

    // Clock and click voice
    double tickPhase = 0;    // seconds into the current subdivision tick
    int tickIndex = 0;       // ticks since the bar started
    bool wasRunning = false;
    double clickAge = 1e9;   // seconds since the click began (large = silent)
    double clickFrequency = 1000;
    float clickGain = 0;

    void startClick(bool accentBeat, bool mainBeat);
};
