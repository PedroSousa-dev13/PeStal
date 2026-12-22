#include "Metronome.h"

#include <algorithm>
#include <cmath>
#include <cstring>
#include <vector>

static const std::vector<std::string> Subdivisions = { "Quarter", "Eighth", "Triplet", "Sixteenth" };
static const int SubdivisionsPerBeat[4] = { 1, 2, 3, 4 };

constexpr double MetronomeTwoPi = 6.283185307179586476925286766559;

Metronome::Metronome()
{
    Name = "Metronome";
    Description = "Practice click track, summed after the rig and before the master volume";
    Category = "Utility";
    BackgroundColor = "#111111";
    ForegroundColor = "#FFFFFF";

    auto& bpmParam = AddParameter();
    bpmParam.Name = "BPM";
    bpmParam.SourceVariable = &bpm;
    bpmParam.MinValue = 30;
    bpmParam.MaxValue = 300;
    bpmParam.DefaultValue = 120;
    bpmParam.DisplayFormat = "{0:0}";
    bpmParam.Description = "Tempo in beats per minute";

    auto& beatsParam = AddParameter();
    beatsParam.Name = "Beats";
    beatsParam.SourceVariable = &beats;
    beatsParam.MinValue = 2;
    beatsParam.MaxValue = 12;
    beatsParam.DefaultValue = 4;
    beatsParam.ParameterType = PARAMETER_TYPE_INT;
    beatsParam.DisplayFormat = "{0:0}";
    beatsParam.Description = "Beats per bar";

    auto& subdivisionParam = AddParameter();
    subdivisionParam.Name = "Subdivision";
    subdivisionParam.SourceVariable = &subdivision;
    subdivisionParam.MinValue = 0;
    subdivisionParam.MaxValue = 3;
    subdivisionParam.DefaultValue = 0;
    subdivisionParam.ParameterType = PARAMETER_TYPE_ENUM;
    subdivisionParam.EnumValues = &Subdivisions;
    subdivisionParam.Description = "Clicks per beat";

    auto& accentParam = AddParameter();
    accentParam.Name = "Accent";
    accentParam.SourceVariable = &accent;
    accentParam.MinValue = 0;
    accentParam.MaxValue = 1;
    accentParam.DefaultValue = 1;
    accentParam.ParameterType = PARAMETER_TYPE_BOOL;
    accentParam.Description = "Louder, higher click on beat one";

    auto& volumeParam = AddParameter();
    volumeParam.Name = "Volume";
    volumeParam.SourceVariable = &volume;
    volumeParam.MinValue = 0;
    volumeParam.MaxValue = 1;
    volumeParam.DefaultValue = 0.7f;
    volumeParam.Description = "Click level";

    auto& runParam = AddParameter();
    runParam.Name = "Run";
    runParam.SourceVariable = &run;
    runParam.MinValue = 0;
    runParam.MaxValue = 1;
    runParam.DefaultValue = 0;
    runParam.ParameterType = PARAMETER_TYPE_BOOL;
    runParam.SuppressSave = true;
    runParam.Description = "Start or stop the metronome";

    auto& beatParam = AddParameter();
    beatParam.Name = "Beat";
    beatParam.SourceVariable = &beatOut;
    beatParam.MinValue = -1;
    beatParam.MaxValue = 11;
    beatParam.DefaultValue = -1;
    beatParam.IsOutput = true;
    beatParam.SuppressSave = true;
    beatParam.Description = "Current beat (output for the UI)";
}

void Metronome::init(int samplingFreq)
{
    StompBox::init(samplingFreq);

    tickPhase = 0;
    tickIndex = 0;
    wasRunning = false;
    clickAge = 1e9;
    beatOut = -1;
}

void Metronome::startClick(bool accentBeat, bool mainBeat)
{
    clickAge = 0;
    clickFrequency = accentBeat ? 1500.0 : (mainBeat ? 1000.0 : 800.0);
    clickGain = accentBeat ? 1.0f : (mainBeat ? 0.7f : 0.35f);
}

void Metronome::compute(int count, float* input, float* output)
{
    const bool running = run > 0.5f;

    if (!running)
    {
        if (wasRunning)
        {
            wasRunning = false;
            beatOut = -1;
            clickAge = 1e9;
        }

        memcpy(output, input, (size_t)count * sizeof(float));
        return;
    }

    if (!wasRunning)
    {
        // Start on a downbeat, with no leftover click from the previous run
        wasRunning = true;
        tickPhase = 0;
        tickIndex = 0;
        clickAge = 1e9;
        startClick(accent > 0.5f, true);
        beatOut = 0;
    }

    const int subdiv = SubdivisionsPerBeat[std::clamp((int)subdivision, 0, 3)];
    const int numBeats = std::clamp((int)beats, 2, 12);
    const int ticksPerBar = numBeats * subdiv;
    const double secondsPerTick = (60.0 / std::clamp((double)bpm, 30.0, 300.0)) / subdiv;
    const double dt = 1.0 / samplingFreq;
    const double clickDecay = 0.009;  // exponential amplitude decay, seconds
    const double clickLength = 0.06;  // hard stop after 60 ms

    for (int i = 0; i < count; i++)
    {
        tickPhase += dt;

        if (tickPhase >= secondsPerTick)
        {
            tickPhase -= secondsPerTick;
            tickIndex = (tickIndex + 1) % ticksPerBar;

            const int beat = tickIndex / subdiv;
            const bool mainBeat = (tickIndex % subdiv) == 0;

            if (mainBeat)
            {
                beatOut = (float)beat;
                startClick(accent > 0.5f && beat == 0, true);
            }
            else
            {
                startClick(false, false);
            }
        }

        float click = 0;

        if (clickAge < clickLength)
        {
            double envelope = exp(-clickAge / clickDecay);
            click = (float)(sin(MetronomeTwoPi * clickFrequency * clickAge) * envelope * clickGain * volume);
            clickAge += dt;
        }

        // Sum, like AudioFilePlayer: the metronome never replaces the rig's output
        output[i] = input[i] + click;
    }
}
