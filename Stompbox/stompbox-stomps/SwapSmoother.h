#pragma once

#include <cmath>

// Hides the step when a plugin starts playing another file. The new one starts cold while the old one stops dead, which
// clicks: the new sound fades in from the last sample heard instead. Audio thread only.
class SwapSmoother
{
    static constexpr float FADE_SECONDS = 0.01f;

    const void* playing = nullptr;
    bool started = false;
    float last = 0, held = 0, turn = 1; // turn: 0 is the held sample, 1 the new sound

public:
    // The next file to be heard is heard as it is
    void Reset()
    {
        started = false;
        Clear();
    }

    // Silence before the next block, with the same file
    void Clear()
    {
        last = held = 0;
        turn = 1;
    }

    // After every block, with the file it came from (null for none)
    void Process(const void* file, float* output, int count, int sampleRate)
    {
        if (count <= 0)
            return;

        if (file != playing && started)
        {
            held = last;
            turn = 0;
        }

        playing = file;
        started = true;

        const float step = 1 / (FADE_SECONDS * (sampleRate > 0 ? sampleRate : 48000));

        for (int i = 0; i < count && turn < 1; i++)
        {
            const float mix = turn * turn * (3 - 2 * turn);

            output[i] = held + mix * (output[i] - held);
            turn += step;
        }

        last = output[count - 1];
    }
};
