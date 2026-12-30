#pragma once

#include "StompBox.h"
#include "FileType.h"

#include <string>
#include <vector>

class VstLoaded;
class VstLoader;
class HostParamChanges;

// Hosts an external VST3 plugin as a chain element. The .vst3 (a PE DLL on Windows, a bundle folder on macOS) is
// loaded into the rig graph like any other StompBox plugin; its parameters become this plugin's parameters and its
// audio is processed in the chain. Loading happens on the control thread (FileLoader handoff); the audio thread only
// swaps pointers and processes.
//
// Stage 1 (PeStal - VST3 host): headless, no editor, mono in/mono out, parameter changes queued for the audio thread.
class VstHost : public StompBox
{
public:
    explicit VstHost(const FileType& fileType);
    ~VstHost() override;

    void init(int samplingFreq) override;
    void SetParameterValue(StompBoxParameter& parameter, float value) override;
    void instanceClear() override;
    void compute(int count, float* input, float* output) override;

private:
    void LoadIndex(int index);
    void SyncParameterList();

    const FileType& fileType;
    VstLoader* loader = nullptr;
    HostParamChanges* paramChanges = nullptr;

    int sampleRate = 48000;

    // The "Plugin" file parameter's backing value (the engine dereferences SourceVariable on set/get)
    float pluginIndex = -1;

    // Dynamic parameters (the hosted plugin's): parallel to Parameters[1..], empty when none is loaded
    std::vector<int> dynParamIds;
    std::vector<float> dynValues;
};