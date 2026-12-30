#include <iostream>
#include <fstream>
#include <sstream>

#include "architecture.hpp"

#include "PluginProcessor.h"
#include "FiniteAudio.h"
#include "PathUtf8.h"

#ifdef __linux__
#include <cstdlib>
#endif

#if _WIN32
void GetDataPathFromModule(std::filesystem::path& dataPath)
{
    char path[MAX_PATH];

    HMODULE hm = NULL;

    if (GetModuleHandleExA(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS |
        GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        (LPCSTR)&GetDataPathFromModule, &hm) == 0)
    {
        int ret = GetLastError();
        fprintf(stderr, "GetModuleHandle failed, error = %d\n", ret);
        // Return or however you want to handle an error.
    }
    if (GetModuleFileNameA(hm, path, MAX_PATH) == 0)
    {
        int ret = GetLastError();
        fprintf(stderr, "GetModuleFileName failed, error = %d\n", ret);
        // Return or however you want to handle an error.
    }

    size_t len = strlen(path);

    for (size_t i = len - 1; i > 0; i--)
    {
        if ((path[i] == '/') || (path[i] == '\\'))
        {
            path[i] = 0;

            break;
        }
    }

    dataPath.assign(path);
}
#endif

std::string PluginProcessor::GetVersion()
{
    return "stompbox v0.2.2 - Copyright 2023-2026 Mike Oliphant";
}

PluginProcessor::PluginProcessor(std::filesystem::path dataPath)
{
    this->dataPath.assign(dataPath);

    presetPath.assign(dataPath);
    presetPath.append("Presets");    

    if (!std::filesystem::exists(presetPath))
        std::filesystem::create_directory(presetPath);

    ScanPresets();

    pluginFactory.SetDataPath(dataPath);

    for (int i = 0; i < 16; i++)
    {
        stompCC[i] = -1;
    }

    needPluginUpdate = true;

    serialDisplayInterface.Connect();

    //StartServer();

    //StompboxClient.SetLineCallback([this](std::string line) { return HandleCommand(line); });
    //StompboxClient.Start();
}

PluginProcessor::~PluginProcessor()
{
    if (serialDisplayInterface.IsConnected())
        serialDisplayInterface.Close();
}

void PluginProcessor::Init(float newSampleRate)
{
    fprintf(stderr, "Init with sample rate: %d\n", (int)newSampleRate);

    sampleRate = newSampleRate;

    bool wasInitialized = initialized;
    initialized = true;

    for (auto& element : chainList)
    {
        for (auto& plugin : element->Plugins.GetRead())
        {
            // Initialize right now if it is the first time. Otherwise we could be running, so set a flag to initialize in Process()
            if (!wasInitialized)
                InitPlugin(plugin);
            else
                plugin->NeedsInit = true;
        }
    }

    // Process() initializes them (UpdatePlugins() acts on NeedsInit)
    if (wasInitialized)
        needPluginUpdate = true;

    initialized = true;
}

void PluginProcessor::SetMaxAudioBufferSize(size_t numSamples)
{
    splitBuffer.resize(numSamples);
    branchBuffer.resize(numSamples);
    dryBuffer.resize(numSamples);
}

void PluginProcessor::ScanPresets()
{
    presets.clear();

    for (const auto& entry : std::filesystem::directory_iterator(presetPath))
    {
        presets.push_back(PathToUtf8(entry.path().filename()));
    }

    // By name, whatever order the file system lists them in
    std::sort(presets.begin(), presets.end(), [](const std::string& a, const std::string& b)
    {
        return std::lexicographical_compare(a.begin(), a.end(), b.begin(), b.end(),
            [](unsigned char x, unsigned char y) { return std::tolower(x) < std::tolower(y); });
    });
}

void PluginProcessor::SetBPM(float newBpm)
{
    if (!(newBpm > 0))
        return;

    bpm = newBpm;

    for (auto& element : chainList)
    {
        for (auto& plugin : element->Plugins.GetRead())
        {
            plugin->SetBPM(bpm);
        }
    }
}

void PluginProcessor::StartServer()
{
    fprintf(stderr, "Starting client update thread\n");

    clientUpdateThread = new std::thread(&PluginProcessor::UpdateClient, this);

    stompboxServer.SetLineCallback([this](std::string line) { return HandleCommand(line); });
    stompboxServer.Start();

    serverIsRunning = true;
}

void PluginProcessor::SetMessageCallback(std::function<void(const std::string)> callback)
{
    messageCallback = callback;

    if (clientUpdateThread == nullptr)
    {
        clientUpdateThread = new std::thread(&PluginProcessor::UpdateClient, this);
    }
}

void PluginProcessor::ReportDSPLoad(float currentLoad)
{
    if (currentLoad < minDSPLoad)
        minDSPLoad = currentLoad;

    if (currentLoad > maxDSPLoad)
        maxDSPLoad = currentLoad;
}

void PluginProcessor::UpdateClient()
{
    std::string cmd;

    do
    {
        if (!(HaveClient() && pluginOutputOn) && (messageCallback == nullptr) && !serialDisplayInterface.IsConnected())
        {
            std::this_thread::sleep_for(std::chrono::seconds(1));
        }
        else
        {
            std::this_thread::sleep_for(std::chrono::milliseconds(100));

            if (serialDisplayInterface.IsConnected())
            {
                switch (currentMidiMode)
                {
                    case MIDI_MODE_TUNER:
                    {
                        if ((tuner != nullptr) && (tuner->Enabled && (tuner->GetParameter("Pitch") != nullptr)))
                        {
                            serialDisplayInterface.UpdateTuner(tuner->GetParameter("Pitch")->GetValue());
                        }

                        break;
                    }

                    case MIDI_MODE_RECORDER:
                    {
                        //if ((audioFileRecorder != nullptr) && audioFileRecorder->Enabled)
                        //{
                        //    float secondsRecorded = audioFileRecorder->GetParameterValue(AUDIOFILERECORDER_SECONDSRECORDED);

                        //    serialDisplayInterface.UpdateRecordSeconds(secondsRecorded);
                        //}

                        break;
                    }
                }
            }

            if ((HaveClient() || (messageCallback != nullptr)) && pluginOutputOn)
            {
                clientUpdateFrame++;

                // Output parameters go only when they change, or all of them when a client needs them again
                bool resend = resendOutputs.exchange(false);

                for (auto& element : chainList)
                {
                    for (auto& plugin : element->Plugins.GetRead())
                    {
                        if (plugin->Enabled)
                        {
                            for (auto& param : plugin->Parameters)
                            {
                                if (param.IsOutput)
                                {
                                    float value = param.GetValue();

                                    if (!resend && (value == param.LastSentValue))
                                        continue;

                                    param.LastSentValue = value;

                                    cmd.clear();

                                    cmd.append("SetParam ");
                                    cmd.append(plugin->ID);
                                    cmd.append(" ");
                                    cmd.append(param.Name);
                                    cmd.append(" ");
                                    cmd.append(std::to_string(value));
                                    cmd.append("\r\n");

                                    SendClientMessage(cmd);
                                }
                            }
                        }

                        if (plugin->ParamIsDirty || plugin->EnabledIsDirty)
                        {
                            cmd.clear();

                            AppendPluginParams(cmd, *plugin, true);

                            plugin->ParamIsDirty = false;
                            plugin->EnabledIsDirty = false;

                            SendClientMessage(cmd);
                        }
                    }
                }

                if (((clientUpdateFrame % 10) == 0) && (maxDSPLoad != 0))
                {
                    SendClientMessage("DSPLoad " + std::to_string(maxDSPLoad) + " " + std::to_string(minDSPLoad) + "\r\n");

                    minDSPLoad = 1;
                    maxDSPLoad = 0;
                }
            }
        }
    }
    while (true);
}

void PluginProcessor::SendClientMessage(const std::string message)
{
    if (messageCallback != nullptr)
        messageCallback(message);

    if (HaveClient())
        stompboxServer.SendData(message);
}

void PluginProcessor::UpdatePlugins()
{
    needPluginUpdate = false;

    fprintf(stderr, "Update Plugins\n");

    // Found in the rig, not in the factory: this runs on the audio thread, and the interface may be adding a plugin to
    // the factory's map right now (that crashed or froze the app)
    tuner = nullptr;
    audioFileRecorder = nullptr;

    for (auto& element : chainList)
    {
        for (auto& plugin : element->Plugins.GetRead())
        {
            if (plugin->NeedsInit)
            {
                InitPlugin(plugin);
            }

            if (plugin->ID == "Tuner")
                tuner = plugin;
            else if (plugin->ID == "AudioFileRecorder")
                audioFileRecorder = plugin;

            fprintf(stderr, "%s ", plugin->ID.c_str());
        }
    }

    fprintf(stderr, "\n");

    // A client may have made new plugins for the chains, which don't have the output values yet
    resendOutputs = true;
}

StompBox* PluginProcessor::CreatePlugin(std::string const& id)
{
    StompBox* plugin = pluginFactory.CreatePlugin(id);

    if (plugin == nullptr)
        return nullptr;

    plugin->MidiCallback = midiCallback;

    InitPlugin(plugin);

    return plugin;
}

void PluginProcessor::InitPlugin(StompBox* plugin)
{
    if (initialized)
    {
        fprintf(stderr, "Init plugin: %s\n", plugin->Name.c_str());

        plugin->init((int)sampleRate);
        plugin->SetBPM(bpm);

        if (plugin->InputGain != nullptr)
            InitPlugin(plugin->InputGain);

        if (plugin->OutputVolume != nullptr)
            InitPlugin(plugin->OutputVolume);

        plugin->NeedsInit = false;
    }
}

std::string PluginProcessor::DumpConfig()
{
    std::string dump;

    for (const auto& pluginName : pluginFactory.GetAllPlugins())
    {
        StompBox* plugin = pluginFactory.CreatePlugin(pluginName, pluginName);

        dump.append("PluginConfig ");
        dump.append(plugin->Name);

        if (!plugin->BackgroundColor.empty())
        {
            dump.append(" BackgroundColor ");
            dump.append(plugin->BackgroundColor);
        }

        if (!plugin->ForegroundColor.empty())
        {
            dump.append(" ForegroundColor ");
            dump.append(plugin->ForegroundColor);
        }

        dump.append(" IsUserSelectable ");
        dump.append(plugin->IsUserSelectable ? "1" : "0");

        if (!plugin->Description.empty())
        {
            dump.append(" Description ");

            dump.append("\"");
            dump.append(plugin->Description);
            dump.append("\"");
        }

        if (!plugin->Category.empty())
        {
            dump.append(" Category ");
            dump.append(plugin->Category);
        }

        dump.append("\r\n");

        if (plugin->InputGain != nullptr)
            AppendParamDef(dump, *plugin->InputGain->GetParameter("Gain"));

        AppendParamDefs(dump, *plugin);

        if (plugin->OutputVolume != nullptr)
            AppendParamDef(dump, *plugin->OutputVolume->GetParameter("Volume"));

        dump.append("EndConfig\r\n");
    }

    return dump;
}

void PluginProcessor::AppendParamDefs(std::string& dump, const StompBox& plugin)
{
    for (auto& param : plugin.Parameters)
    {
        AppendParamDef(dump, param);
    }
}

void PluginProcessor::AppendParamDef(std::string& dump, const StompBoxParameter& param)
{
    dump.append("ParameterConfig ");
    dump.append(param.Stomp->ID);
    dump.append(" ");
    dump.append(param.Name);

    dump.append(" Type ");

    switch (param.ParameterType)
    {
    case PARAMETER_TYPE_KNOB:
        dump.append("Knob");
        break;
    case PARAMETER_TYPE_BOOL:
        dump.append("Bool");
        break;
    case PARAMETER_TYPE_INT:
        dump.append("Int");
        break;
    case PARAMETER_TYPE_VSLIDER:
        dump.append("VSlider");
        break;
    case PARAMETER_TYPE_ENUM:
        dump.append("Enum");
        break;
    case PARAMETER_TYPE_FILE:
        dump.append("File");
        break;
    case PARAMETER_TYPE_POWER:
        dump.append("Power");
        break;
    }

    dump.append(" MinValue ");
    dump.append(std::to_string(param.MinValue));

    dump.append(" MaxValue ");
    dump.append(std::to_string(param.GetMaxValue()));

    dump.append(" DefaultValue ");
    dump.append(std::to_string(param.DefaultValue));

    dump.append(" RangePower ");
    dump.append(std::to_string(param.RangePower));

    dump.append(" ValueFormat ");
    dump.append(param.DisplayFormat);

    dump.append(" CanSyncToHostBPM ");
    dump.append(param.CanSyncToHostBPM ? "1" : "0");

    dump.append(" IsAdvanced ");
    dump.append(param.IsAdvanced ? "1" : "0");

    dump.append(" IsOutput ");
    dump.append(param.IsOutput ? "1" : "0");

    if (!param.Description.empty())
    {
        dump.append(" Description ");

        dump.append("\"");
        dump.append(param.Description);
        dump.append("\"");
    }

    dump.append("\r\n");

    if (param.ParameterType == PARAMETER_TYPE_ENUM)
    {
        dump.append("ParameterEnumValues ");

        dump.append(param.Stomp->Name);
        dump.append(" ");
        dump.append(param.Name);


        for (const auto& enumValue : *(param.EnumValues))
        {
            dump.append(" ");
            dump.append(enumValue);
        }

        dump.append("\r\n");
    }
    else if (param.ParameterType == PARAMETER_TYPE_FILE)
    {
        dump.append("ParameterFileTree ");

        dump.append(param.Stomp->Name);
        dump.append(" ");
        dump.append(param.Name);
        dump.append(" ");
        dump.append(param.FilePath);
        dump.append(" ");

        for (const auto& enumValue : *(param.EnumValues))
        {
            dump.append(" \"");
            dump.append(enumValue);
            dump.append("\"");
        }

        dump.append("\r\n");
    }
}

void PluginProcessor::AppendPluginParams(std::string& dump, const StompBox& plugin, bool dirtyOnly)
{
    if (!dirtyOnly || plugin.EnabledIsDirty)
    {
        dump.append("SetParam ");
        dump.append(plugin.ID);
        dump.append(" Enabled ");
        dump.append(plugin.Enabled ? "1" : "0");
        dump.append("\r\n");
    }

    if (plugin.InputGain != nullptr)
    {
        AppendParams(dump, *plugin.InputGain, dirtyOnly);
    }

    if (plugin.OutputVolume != nullptr)
    {
        AppendParams(dump, *plugin.OutputVolume, dirtyOnly);
    }

    AppendParams(dump, plugin, dirtyOnly);
}

void PluginProcessor::AppendParams(std::string& dump, const StompBox& plugin, bool dirtyOnly)
{
    for (auto& param : plugin.Parameters)
    {
        // Not output parameters (levels, compression, the tuner's pitch, the player's record state): they follow the
        // audio, so a saved program would change all the time. Clients get them as they change (UpdateClient).
        if (!param.SuppressSave && !param.IsOutput && (!dirtyOnly || param.IsDirty))
        {
            dump.append("SetParam ");
            dump.append(plugin.ID);
            dump.append(" ");
            dump.append(param.Name);
            dump.append(" ");

            if (param.ParameterType == PARAMETER_TYPE_ENUM)
            {
                int enumIndex = (int)param.GetValue();

                if ((enumIndex >= 0) && (enumIndex <= param.GetMaxValue()))
                    dump.append((*param.EnumValues)[enumIndex]);
            }
            else if (param.ParameterType == PARAMETER_TYPE_FILE)
            {
                int enumIndex = (int)param.GetValue();

                if ((enumIndex >= 0) && (enumIndex <= param.GetMaxValue()))
                {
                    dump.append("\"");
                    dump.append((*param.EnumValues)[enumIndex]);
                    dump.append("\"");
                }
            }
            else if ((param.ParameterType == PARAMETER_TYPE_INT) || (param.ParameterType == PARAMETER_TYPE_BOOL))
            {
                dump.append(std::to_string((int)param.GetValue()));
            }
            else if (param.CanSyncToHostBPM && (param.BPMSyncNumerator != 0) && (param.BPMSyncDenominator != 0))
            {
                dump.append(std::to_string(param.BPMSyncNumerator));
                dump.append("/");
                dump.append(std::to_string(param.BPMSyncDenominator));
            }
            else
            {
                dump.append(std::to_string(param.GetValue()));
            }
            dump.append("\r\n");
        }
    }
}

std::string PluginProcessor::DumpSettings()
{
    std::string dump;

    dump.append(DumpProgram(true));

    if (modeChangeCC != -1)
    {
        dump.append("MapModeController ");
        dump.append(std::to_string(modeChangeCC));
        dump.append("\r\n");
    }

    for (int i = 0; i < 16; i++)
    {
        if (stompCC[i] != -1)
        {
            dump.append("MapStompController ");
            dump.append(std::to_string(i + 1));
            dump.append(" ");
            dump.append(std::to_string(stompCC[i]));
            dump.append("\r\n");
        }
    }

    return dump;
}

bool PluginProcessor::UsesTempo()
{
    for (auto& element : chainList)
    {
        for (auto& plugin : element->Plugins.GetRead())
        {
            for (const auto& param : plugin->Parameters)
            {
                if ((param.BPMSyncNumerator > 0) && (param.BPMSyncDenominator > 0))
                    return true;
            }
        }
    }

    return false;
}

std::string PluginProcessor::DumpProgram(bool isMaster)
{
    std::string dump;

    dump.append("SetPreset ");
    dump.append(currentPreset);
    dump.append("\r\n");

    // The tempo belongs to a preset only when something in it follows the tempo
    if (!isMaster && UsesTempo())
    {
        dump.append("SetBPM ");
        dump.append(std::to_string(bpm));
        dump.append("\r\n");
    }

    for (auto& element : chainList)
    {
        if (element->IsMaster == isMaster)
        {
            if (element->IsChain)
            {
                dump.append("SetChain ");
                dump.append(element->Name);
                dump.append(" ");
            }
            else
            {
                dump.append("SetPluginSlot ");
                dump.append(element->Name);
                dump.append(" ");
            }

            auto& plugins = element->Plugins.GetRead();

            for (auto& plugin : plugins)
            {
                dump.append(plugin->ID);
                dump.append(" ");
            }

            dump.append("\r\n");

            for (const auto& plugin : plugins)
            {
                AppendPluginParams(dump, *plugin, false);
            }
        }
    }

    if (!isMaster)
    {
        for (auto& entry : ccMapEntries)
        {
            dump.append("MapController ");
            dump.append(std::to_string(entry.CCNumber));
            dump.append(" ");
            dump.append(entry.Plugin->ID);

            if (entry.Parameter.empty())
            {
                dump.append(" Enabled");
            }
            else
            {
                dump.append(" ");
                dump.append(entry.Parameter);
            }

            dump.append("\r\n");
        }
    }

    dump.append("EndProgram\r\n");

    return dump;
}

// This is pretty gross - should probably read presets into a list and keep it around...
std::string PluginProcessor::GetNextPreset(std::string afterPreset)
{
    bool isFirst = true;
    bool returnNext = false;
    std::string first;

    for (const auto& entry : std::filesystem::directory_iterator(presetPath))
    {
        if (returnNext)
        {
            return PathToUtf8(entry.path().filename());
        }

        if (isFirst)
        {
            first = PathToUtf8(entry.path().filename());

            isFirst = false;
        }

        if (PathToUtf8(entry.path().filename()) == afterPreset)
        {
            returnNext = true;
        }
    }

    return first;
}

std::string PluginProcessor::GetPreviousPreset(std::string beforePreset)
{
    bool isFirst = true;
    std::string last;

    for (const auto& entry : std::filesystem::directory_iterator(presetPath))
    {
        if (PathToUtf8(entry.path().filename()) == beforePreset)
        {
            if (!isFirst)
                return last;
        }

        isFirst = false;

        last = PathToUtf8(entry.path().filename());
    }

    return last;
}


// Joins the words of a parameter name with spaces in it ("Mic A Position"), which programs are saved with unquoted.
// The longest name that fits wins: "Mic A" is a parameter too.
static void JoinParameterName(std::vector<std::string>& words, size_t first, StompBox& plugin)
{
    std::string name;
    size_t matched = 0;

    for (size_t i = first; i < words.size(); i++)
    {
        name += (i > first) ? " " + words[i] : words[i];

        if (plugin.GetParameter(name) != nullptr)
            matched = i + 1;
    }

    for (size_t i = first + 1; i < matched; i++)
        words[first] += " " + words[i];

    if (matched > first + 1)
        words.erase(words.begin() + first + 1, words.begin() + matched);
}

std::string PluginProcessor::HandleCommand(std::string const& line)
{
    std::string err;

    std::cerr << "Got message: " << line << "\n";

    std::vector<std::string> commandWords;
    std::istringstream iss(line);
    std::string s;

    while (iss >> std::quoted(s)) {
        commandWords.push_back(s);
    }

    for (std::string word; iss >> word; )
    {
        commandWords.push_back(word);
    }

    if (commandWords.size() > 0)
    {
        if ((commandWords[0] == "Ok") || (commandWords[0] == "Error"))
        {
            // Handle responses
        }
        else if (commandWords[0] == "Shutdown")
        {
#ifdef __linux__
            if (system("shutdown -P now") != 0)
                fprintf(stderr, "Shutdown failed\n");
#endif
        }
        else if (commandWords[0] == "SetGlobalChain")
        {
            // Fixme: not freeing chain elements
            std::vector<ChainElement*> newChainList;

            for (size_t cmd = 1; cmd < commandWords.size(); cmd+=2)
            {
                if (cmd == commandWords.size() - 1)
                    break;

                if ((commandWords[cmd] == "Slot") || (commandWords[cmd] == "MasterSlot"))
                {
                    auto iter = chainLookup.find(commandWords[cmd + 1]);

                    if (iter == chainLookup.end())
                    {
                        auto slot = new ChainElement();
                        slot->IsChain = false;
                        slot->Name = commandWords[cmd + 1];
                        slot->IsMaster = (commandWords[cmd] == "MasterSlot");

                        chainLookup[slot->Name] = slot;
                        newChainList.push_back(slot);
                    }
                    else
                    {
                        newChainList.push_back(iter->second);
                    }
                }
                else if ((commandWords[cmd] == "Chain") || (commandWords[cmd] == "MasterChain") || (commandWords[cmd] == "SplitChain") || (commandWords[cmd] == "BranchChain"))
                {
                    auto iter = chainLookup.find(commandWords[cmd + 1]);

                    if (iter == chainLookup.end())
                    {
                        auto chain = new ChainElement();
                        chain->IsChain = true;
                        chain->Name = commandWords[cmd + 1];
                        chain->IsMaster = (commandWords[cmd] == "MasterChain");
                        chain->IsSplit = (commandWords[cmd] == "SplitChain");
                        chain->IsBranch = (commandWords[cmd] == "BranchChain");

                        chainLookup[chain->Name] = chain;
                        newChainList.push_back(chain);
                    }
                    else
                    {
                        newChainList.push_back(iter->second);
                    }
                }
            }

            std::lock_guard<std::mutex> rig(chainMutex);

            chainList.swap(newChainList);
        }
        else if (commandWords[0] == "SetBPM")
        {
            if (commandWords.size() > 1)
                SetBPM((float)atof(commandWords[1].c_str()));
        }
        else if (commandWords[0] == "SetPluginSlot")
        {
            if (commandWords.size() > 2)
            {
                SetPluginSlot(commandWords[1], commandWords[2]);

                needPluginUpdate = true;
            }
        }
        else if (commandWords[0] == "SetParam")
        {
            if (commandWords.size() > 1)
            {
                StompBox* component = pluginFactory.FindPlugin(commandWords[1]);

                if (component == nullptr)
                {
                    err.append("Bad Plugin");

                    std::cerr << err << "\n";
                }
                else
                {
                    std::cerr << "Set on: " << commandWords[1] << "\n";

                    bool gotParam = false;

                    JoinParameterName(commandWords, 2, *component);

                    if (commandWords.size() > 2)
                    {
                        if (commandWords[2] == "Enabled")
                        {
                            if (commandWords.size() > 3)
                            {
                                component->Enabled = (atoi(commandWords[3].c_str()) == 1);

                                CheckMidiCommand(component, nullptr);
                            }

                            gotParam = true;
                        }
                        else
                        {
                            StompBoxParameter* param = component->GetParameter(commandWords[2]);

                            if (param != nullptr)
                            {
                                std::cerr << "Set on parameter: " << commandWords[2] << "\n";

                                if (commandWords.size() > 3)
                                {
                                    if (param->ParameterType == PARAMETER_TYPE_ENUM)
                                    {
                                        std::string paramValue = commandWords[3];

                                        // Concatenate any additional words - should probably enclose in quotes or something instead
                                        for (size_t i = 4; i < commandWords.size(); i++)
                                        {
                                            paramValue += " " + commandWords[i];
                                        }

                                        const std::vector<std::string>* enumValues = param->EnumValues;

                                        bool gotEnum = false;

                                        for (size_t e = 0; e < enumValues->size(); e++)
                                        {
                                            if ((*enumValues)[e] == paramValue)
                                            {
                                                param->SetValue((float)e);

                                                gotEnum = true;

                                                break;
                                            }
                                        }

                                        if (!gotEnum)
                                        {
                                            err.append("Bad Enum Value");

                                            param->SetValue(-1);
                                        }
                                    }
                                    else if (param->ParameterType == PARAMETER_TYPE_FILE)
                                    {
                                        std::string paramValue = commandWords[3];

                                        // Concatenate any additional words - should probably enclose in quotes or something instead
                                        for (size_t i = 4; i < commandWords.size(); i++)
                                        {
                                            paramValue += " " + commandWords[i];
                                        }

                                        const std::vector<std::string>* enumValues = param->EnumValues;

                                        bool gotEnum = false;

                                        for (size_t e = 0; e < enumValues->size(); e++)
                                        {
                                            if ((*enumValues)[e] == paramValue)
                                            {
                                                param->SetValue((float)e);

                                                gotEnum = true;

                                                break;
                                            }
                                        }

                                        if (!gotEnum)
                                        {
                                            err.append("Bad Enum Value");

                                            param->SetValue(-1);
                                        }
                                    }

                                    else if (param->CanSyncToHostBPM && (commandWords[3].find('/') != std::string::npos))
                                    {
                                        size_t pos = commandWords[3].find('/');

                                        param->BPMSyncNumerator = atoi(commandWords[3].substr(0, pos).c_str());
                                        param->BPMSyncDenominator = atoi(commandWords[3].c_str() + pos + 1);

                                        component->UpdateBPM();
                                    }
                                    else
                                    {
                                        if (param->CanSyncToHostBPM)
                                        {
                                            param->BPMSyncNumerator = param->BPMSyncDenominator = 0;
                                        }

                                        param->SetValue((float)atof(commandWords[3].c_str()));

                                        CheckMidiCommand(component, param);
                                    }

                                    gotParam = true;
                                }
                                else
                                {
                                    // No parameter value, so set default value

                                    std::cout << "Set default value" << std::endl;

                                    param->SetValue(param->DefaultValue);
                                }
                            }
                        }
                    }

                    if (!gotParam)
                    {
                        err.append("Bad Parameter");
                    }
                }
            }
        }
        else if (commandWords[0] == "SetChain")
        {
            if (commandWords.size() > 1)
            {
                auto chain = GetChain(commandWords[1]);

                if (chain != nullptr)
                {
                    size_t numPlugins = commandWords.size() - 2;

                    std::cerr << "SetChain " << commandWords[1] << "\n";

                    std::vector<StompBox*> plugins;

                    for (size_t i = 0; i < numPlugins; i++)
                    {
                        std::cerr << commandWords[i + 2] << "\n";

                        StompBox* newComponent = CreatePlugin(commandWords[i + 2]);

                        if (newComponent != nullptr)
                            plugins.push_back(newComponent);
                    }

                    SetChainPlugins(*chain, std::move(plugins));

                    needPluginUpdate = true;
                }
                else
                {
                    err = "Bad Chain";
                }
            }
        }
        else if (commandWords[0] == "RescanFiles")
        {
            // After files were added to a folder: its file parameters get the new list, keeping their file
            if ((commandWords.size() < 2) || !pluginFactory.RescanFiles(commandWords[1]))
            {
                err.append("Bad Folder");
            }
        }
        else if (commandWords[0] == "ReleasePlugin")
        {
            if (commandWords.size() > 1)
            {
                pluginFactory.ReleasePlugin(commandWords[1]);
            }
        }
        else if (commandWords[0] == "Dump")
        {
            if (commandWords.size() > 1)
            {
                if (commandWords[1] == "Program")
                {
                    SendClientMessage(DumpSettings());
                    SendClientMessage(DumpProgram(false));
                }
                else if (commandWords[1] == "Config")
                {
                    SendClientMessage(DumpConfig());
                }
                else if (commandWords[1] == "Version")
                {
                    SendClientMessage("Version " + GetVersion());
                }
            }
        }
        else if (commandWords[0] == "List")
        {
            if (commandWords.size() > 1)
            {
                if (commandWords[1] == "Presets")
                {
                    std::string presetList = "Presets ";

                    for (const auto& preset : GetPresets())
                    {
                        presetList.append(preset);
                        presetList.append(" ");
                    }

                    presetList.append("\r\n");

                    SendClientMessage(presetList);
                }
            }
        }
        else if (commandWords[0] == "SavePreset")
        {
            if (commandWords.size() > 1)
            {
                currentPreset = commandWords[1];

                std::string dump = DumpProgram(false);

                std::filesystem::path outPath;
                
                outPath.assign(presetPath);
                outPath /= Utf8ToPath(currentPreset);

                std::ofstream outFile(outPath, std::ios::binary);

                outFile << dump;

                outFile.close();

                ScanPresets();
            }
        }
        else if (commandWords[0] == "LoadPreset")
        {
            if (commandWords.size() > 1)
            {
                LoadPreset(commandWords[1]);
            }
        }
        else if (commandWords[0] == "SelectPreset")
        {
            // The preset the rig belongs to, without loading it: the rig may hold changes that aren't saved
            if (commandWords.size() > 1)
                currentPreset = commandWords[1];
        }
        else if (commandWords[0] == "DeletePreset")
        {
            if (commandWords.size() > 1)
            {
                std::filesystem::path outPath;

                outPath.assign(presetPath);
                outPath /= Utf8ToPath(commandWords[1]);

                if (std::filesystem::exists(outPath))
                    std::filesystem::remove(outPath);

                ScanPresets();
            }
        }
        else if (commandWords[0] == "SaveSettings")
        {
            SaveSettings();
        }
        else if (commandWords[0] == "MapController")
        {
            if (commandWords.size() > 2)
            {
                CCMap ccMap;

                ccMap.CCNumber = atoi(commandWords[1].c_str());

                if (commandWords.size() > 3)
                {
                    StompBox* plugin = pluginFactory.FindPlugin(commandWords[2]);

                    ccMap.Plugin = plugin;

                    if (plugin != nullptr)
                    {
                        JoinParameterName(commandWords, 3, *plugin);

                        if (commandWords[3] == "Enabled")
                        {
                            ccMap.Parameter = "";

                            ccMapEntries.push_back(ccMap);
                        }
                        else
                        {
                            ccMap.Parameter.assign(commandWords[3]);

                            ccMapEntries.push_back(ccMap);
                        }
                    }
                }
            }
        }
        else if (commandWords[0] == "ClearControllerMap")
        {
            ccMapEntries.clear();
        }
        else if (commandWords[0] == "MapStompController")
        {
            if (commandWords.size() > 2)
            {
                int stompIndex = atoi(commandWords[1].c_str()) - 1;
                int ccNumber = atoi(commandWords[2].c_str());

                stompCC[stompIndex] = ccNumber;
            }
        }
        else if (commandWords[0] == "MapModeController")
        {
            if (commandWords.size() > 1)
            {
                modeChangeCC = atoi(commandWords[1].c_str());
            }
        }
        else if (commandWords[0] == "SendCommand")
        {
            if (commandWords.size() > 1)
            {
                StompBox* component = pluginFactory.FindPlugin(commandWords[1]);

                if (component == nullptr)
                {
                    err.append("Bad Plugin");

                    std::cerr << err << "\n";
                }
                else
                {
                    component->HandleCommand(commandWords);
                }
            }
        }
        else if (commandWords[0] == "PluginOutputOn")
        {
            pluginOutputOn = true;

            // A client just connected: it has none of the output values
            resendOutputs = true;
        }
        else if (commandWords[0] == "PluginOutputOff")
        {
            pluginOutputOn = false;
        }
        else if (commandWords[0] == "HandleMidi")
        {
            if (commandWords.size() > 3)
            {
                int midiCommand = atoi(commandWords[1].c_str());
                int midiData1 = atoi(commandWords[2].c_str());
                int midiData2 = atoi(commandWords[3].c_str());

                HandleMidiCommand(midiCommand, midiData1, midiData2);
            }
        }
        else if (commandWords[0] == "MidiLockOn")
        {
            midiLocked = true;
        }
        else if (commandWords[0] == "MidiLockOff")
        {
            midiLocked = false;
        }
        else
        {
            err.append("Bad Command");
        }
    }

    return err;
}

bool PluginProcessor::HandleMidiCommand(int midiCommand, int midiData1, int midiData2)
{
    if (midiLocked)
        return false;

    if (midiCommand == 0xB0) // Control change
    {        
        bool handled = false;

        if (midiData1 == modeChangeCC)
        {
            switch (currentMidiMode)
            {
                case MIDI_MODE_PRESETCHANGE:
                    if (serialDisplayInterface.IsConnected())
                    {
                        serialDisplayInterface.SetPresetText(currentPreset.c_str(), PRESET_TEXT_COLOR);
                    }
                    break;

                case MIDI_MODE_TUNER:
                    if (tuner != nullptr)
                    {
                        tuner->Enabled = false;
                        tuner->EnabledIsDirty = true;
                    }
                    break;
            }

            currentMidiMode++;

            if (currentMidiMode == MIDI_MODE_MAX)
                currentMidiMode = 0;

            switch (currentMidiMode)
            {
                case MIDI_MODE_STOMP:
                    SyncPreset();
                    break;

                case MIDI_MODE_PRESETCHANGE:
                    previewPreset = currentPreset;

                    if (serialDisplayInterface.IsConnected())
                    {
                        serialDisplayInterface.SetPresetText(previewPreset.c_str(), PRESET_PREVIEW_COLOR);
                    }
                    break;

                case MIDI_MODE_TUNER:
                    if (serialDisplayInterface.IsConnected())
                    {
                        serialDisplayInterface.ResetDisplay();
                        serialDisplayInterface.SetPresetText("Tuner", PRESET_TEXT_COLOR);
                        serialDisplayInterface.ResetTuner();
                    }

                    if (tuner != nullptr)
                    {
                        tuner->Enabled = true;
                        tuner->EnabledIsDirty = true;
                    }
                    else
                    {
                        fprintf(stderr, "No tuner plugin available\n");
                    }

                    break;

                case MIDI_MODE_RECORDER:
                    if (serialDisplayInterface.IsConnected())
                    {
                        serialDisplayInterface.ResetDisplay();
                        serialDisplayInterface.SetPresetText("Recorder", PRESET_TEXT_COLOR);
                        serialDisplayInterface.ResetTuner();
                    }

                    break;
            }

            handled = true;
        }
        else
        {
            switch (currentMidiMode)
            {
            case MIDI_MODE_STOMP:
                for (auto& ccMap : ccMapEntries)
                {
                    if (ccMap.CCNumber == midiData1)
                    {
                        fprintf(stderr, "Got CC %d\n", midiData1);

                        fprintf(stderr, "Plugin is %s\n", ccMap.Plugin->Name.c_str());

                        if (ccMap.Parameter.empty()) // Enabled
                        {
                            ccMap.Plugin->Enabled = !ccMap.Plugin->Enabled; // (midiData2 > 1);

                            CheckMidiCommand(ccMap.Plugin, nullptr);

                            ccMap.Plugin->EnabledIsDirty = true;
                        }
                        else
                        {
                            StompBoxParameter* parameter = ccMap.Plugin->GetParameter(ccMap.Parameter);

                            if (parameter != nullptr)
                            {
                                float value = parameter->MinValue + ((parameter->GetMaxValue() - parameter->MinValue) * ((float)midiData2 / 127.0f));

                                parameter->SetValue(value);

                                CheckMidiCommand(ccMap.Plugin, parameter);

                                ccMap.Plugin->ParamIsDirty = true;
                                parameter->IsDirty = true;
                            }
                        }

                        handled = true;
                    }
                }
                break;

            case MIDI_MODE_PRESETCHANGE:
                if ((stompCC[0] != -1) && (midiData1 == stompCC[0]))
                {
                    previewPreset.assign(GetPreviousPreset(previewPreset));
                    serialDisplayInterface.SetPresetText(previewPreset.c_str(), PRESET_PREVIEW_COLOR);
                }
                else if ((stompCC[1] != -1) && (midiData1 == stompCC[1]))
                {
                    previewPreset.assign(GetNextPreset(previewPreset));
                    serialDisplayInterface.SetPresetText(previewPreset.c_str(), PRESET_PREVIEW_COLOR);
                }
                else if ((stompCC[2] != -1) && (midiData1 == stompCC[2]))
                {
                    LoadPreset(previewPreset);
                }
                break;

            case MIDI_MODE_RECORDER:
                if ((stompCC[2] != -1) && (midiData1 == stompCC[2]))
                {
                    //if ((audioFileRecorder != nullptr) && audioFileRecorder->Enabled)
                    //{
                    //    std::thread saveThread = std::thread(&AudioFileRecorder::SaveRecording, (AudioFileRecorder *)audioFileRecorder);
                    //    saveThread.detach();
                    //}
                }
                break;
            }
        }

        return handled;
    }
    else if (midiCommand == 0xC0) // Patch change
    {
        fprintf(stderr, "MIDI program change to %d\n", midiData1);

        for (const auto& entry : std::filesystem::directory_iterator(presetPath))
        {
            std::string preset = PathToUtf8(entry.path().filename());

            if (atoi(preset.substr(0, 2).c_str()) == (midiData1 + 1))
            {
                LoadPreset(preset);

                break;
            }
        }
    }

    return false;
}

bool PluginProcessor::CheckMidiCommand(StompBox* plugin, StompBoxParameter* parameter)
{
    if (serialDisplayInterface.IsConnected())
    {
        for (auto& ccMap : ccMapEntries)
        {
            if ((ccMap.Plugin == plugin) && ((ccMap.Parameter.empty() && (parameter == nullptr)) || ((parameter != nullptr) && (ccMap.Parameter == parameter->Name))))
            {
                int16_t stomp = -1;

                for (int16_t i = 0; i < 16; i++)
                {
                    if (stompCC[i] == ccMap.CCNumber)
                    {
                        stomp = i;

                        break;
                    }
                }

                if (stomp != -1)
                {
                    if (ccMap.Parameter.empty())
                    {
                        serialDisplayInterface.HandleStomp(stomp, ccMap.Plugin->Enabled, ccMap.Plugin->Name.c_str(), "Enabled",
                            ccMap.Plugin->BackgroundColor.c_str(), ccMap.Plugin->ForegroundColor.c_str());
                    }
                    else
                    {
                        serialDisplayInterface.HandleStomp(stomp, (parameter->GetValue()) > 0, ccMap.Plugin->Name.c_str(), parameter->Name.c_str(),
                            ccMap.Plugin->BackgroundColor.c_str(), ccMap.Plugin->ForegroundColor.c_str());
                    }
                }
            }
        }
    }

    return false;
}

void PluginProcessor::SyncPreset()
{
    serialDisplayInterface.ResetDisplay();
    serialDisplayInterface.SetPresetText(currentPreset.c_str(), PRESET_TEXT_COLOR);

    for (auto& ccMap : ccMapEntries)
    {
        CheckMidiCommand(ccMap.Plugin, ccMap.Plugin->GetParameter(ccMap.Parameter));
    }
}

void PluginProcessor::LoadPreset(std::string preset)
{
    std::cout << "Loading preset: " << preset << std::endl;

    if (ramp == 0)
    {
        loadPreset.assign(preset);

        StartRamp(-1, defaultRampMS);
    }
    else
    {
        std::cout << "Error: Can't load preset while another is still loading" << std::endl;
    }
}

void PluginProcessor::ThreadLoadPreset()
{
    std::filesystem::path inPath;

    inPath.assign(presetPath);
    inPath /= Utf8ToPath(loadPreset);

    // Clear any MIDI CC mappings we have
    ccMapEntries.clear();

    if (LoadCommandsFromFile(inPath))
    {
        currentPreset.assign(loadPreset);

        if (serialDisplayInterface.IsConnected())
        {
            SyncPreset();
        }

        currentMidiMode = MIDI_MODE_STOMP;
    }

    UpdatePlugins();

    StartRamp(1, defaultRampMS);

    if (stompboxServer.HaveClient())
    {
        std::string dump = DumpProgram(false);

        SendClientMessage(dump);
    }
}

void PluginProcessor::LoadSettings()
{
    std::filesystem::path settingsPath;

    settingsPath.assign(dataPath);
    settingsPath.append("StompboxSettings");

    LoadCommandsFromFile(settingsPath);
}

void PluginProcessor::SaveSettings()
{
    std::string dump = DumpSettings();

    std::filesystem::path settingsPath;

    settingsPath.assign(dataPath);
    settingsPath.append("StompboxSettings");

    std::ofstream outFile(settingsPath, std::ios::binary);

    outFile << dump;

    outFile.close();
}

bool PluginProcessor::LoadCommandsFromFile(std::filesystem::path filePath)
{
    std::cout << "Load commands from file :" << PathToUtf8(filePath) << std::endl;

    if (!std::filesystem::exists(filePath))
        return false;

    std::ifstream inFile(filePath);

    std::string line;

    // A cached plugin can still hold edits from the last rig. Old presets omit
    // newly introduced controls. Restore their neutral defaults before replaying
    // that chain's SetParam records, without changing ordinary live reordering.
    static const std::unordered_map<std::string, std::vector<std::string>> additions = {
        {"Reverb", {"PreDelay", "LowCut", "HighCut"}},
        {"Plate", {"PreDelay", "LowCut", "HighCut"}},
        {"Spring", {"PreDelay", "LowCut", "HighCut", "Drip"}},
        {"Shimmer", {"PreDelay", "LowCut", "HighCut"}},
        {"ConvoReverb", {"PreDelay", "LowCut", "HighCut", "Tone", "Decay"}},
        {"AutoWah", {"Sensitivity", "Manual", "Decay", "Resonance", "Reverse"}},
        {"Octave", {"Up"}}, {"Compressor", {"Makeup"}}, {"PitchShift", {"Mix"}},
        {"Flanger", {"Manual", "Mix", "Width"}}, {"Chorus", {"Tone", "Mix"}},
        {"Delay", {"Modulation", "Wow", "Flutter"}}, {"Fuzz", {"Tone"}}
    };
    while (std::getline(inFile, line))
    {
        if (!line.empty() && line.back() == '\r') line.pop_back();
        if (line.empty()) continue;
        if (line.starts_with("SetChain "))
        {
            std::istringstream words(line);
            std::string id;
            words >> id >> id;
            while (words >> std::quoted(id))
            {
                auto* plugin = pluginFactory.FindPlugin(id);
                if (!plugin) continue;
                auto entry = additions.find(plugin->Name);
                if (entry == additions.end()) continue;
                for (const auto& key : entry->second)
                    if (auto* param = plugin->GetParameter(key))
                        param->SetValue(param->DefaultValue);
            }
        }
        HandleCommand(line);
    }

    return true;
}

void PluginProcessor::StartRamp(int rampDirection, float rampMS)
{
    rampSamplesSoFar = 0;
    ramp = rampDirection;
    rampSamples = (int)(sampleRate * (rampMS / 1000.0f));
}

void PluginProcessor::SetChainPlugins(ChainElement& chain, std::vector<StompBox*> plugins)
{
    std::lock_guard<std::mutex> rig(chainMutex);

    chain.Plugins.GetWriteLock().swap(plugins);
    chain.Plugins.FinishWrite();
}

float PluginProcessor::FadeStep(const StompBox& plugin) const
{
    constexpr float fadeSeconds = 0.008f;
    const float step = 1.0f / (fadeSeconds * sampleRate);

    return plugin.Enabled ? step : -step;
}

// Runs a plugin on the buffer. One that was just switched on or off fades with its input instead of clicking.
void PluginProcessor::RunPlugin(StompBox& plugin, float* buffer, size_t count)
{
    const float target = plugin.Enabled ? 1.0f : 0.0f;

    if (plugin.ActiveMix < 0)
        plugin.ActiveMix = target;

    const bool fading = plugin.ActiveMix != target;

    if (!fading && !plugin.Enabled)
        return;

    if (fading)
    {
        if (plugin.ActiveMix == 0)
            plugin.instanceClear();

        std::copy_n(buffer, count, dryBuffer.data());
    }

    if (plugin.InputGain != nullptr)
        plugin.InputGain->compute((int)count, buffer, buffer);

    plugin.compute((int)count, buffer, buffer);

    if (plugin.OutputVolume != nullptr)
        plugin.OutputVolume->compute((int)count, buffer, buffer);

    if (fading)
    {
        const float step = FadeStep(plugin);

        for (size_t i = 0; i < count; i++)
        {
            plugin.ActiveMix = std::clamp(plugin.ActiveMix + step, 0.0f, 1.0f);
            buffer[i] = dryBuffer[i] + (plugin.ActiveMix * (buffer[i] - dryBuffer[i]));
        }
    }
}

void PluginProcessor::Process(float* input, float* output, size_t count)
{
    if (ramp != 0)
    {
        if (rampSamplesSoFar == rampSamples)
        {
            if (ramp == -1)
            {
                if (presetLoadThread == nullptr)
                {
                    presetLoadThread = new std::thread(&PluginProcessor::ThreadLoadPreset, this);
                }
            }
            else
            {
                presetLoadThread->join();
                presetLoadThread = nullptr;

                ramp = 0;
            }
        }
    }

    std::lock_guard<std::mutex> rig(chainMutex);

    if ((ramp == 0) && needPluginUpdate)
        UpdatePlugins();

    // Disable floating point denormals
    std::fenv_t fe_state;
    std::feholdexcept(&fe_state);
    disable_denormals();

    memcpy(output, input, count * sizeof(float));

    if ((ramp == 0) || (rampSamplesSoFar != rampSamples))
    {
        // Parallel groups: a SplitChain element snapshots the signal entering the group and processes its own
        // plugins on the main path. The element right after it (legacy graphs: a plain Chain) and every
        // BranchChain element that follows are branches: each one starts from the same snapshot and is summed
        // onto the main path, so a group can hold two, three or more amps in parallel.
        bool inSplit = false;      // the previous element was a SplitChain or a BranchChain
        bool prevWasSplit = false; // the previous element was a SplitChain (legacy single plain branch)

        for (auto& element : chainList)
        {
            bool isSplit = element->IsSplit;
            bool isBranch = inSplit && (element->IsBranch || prevWasSplit);

            if (isSplit)
            {
                memcpy(splitBuffer.data(), output, count * sizeof(float));
            }

            auto& plugins = element->Plugins.GetRead();
            StompBox* head = nullptr;
            if (isSplit || isBranch)
            {
                // PeStal: pre pedals, amp capture, AmpTone, cabinet, post pedals.
                // A captured pedal may also be a NAM. Legacy lanes use the first amp.
                StompBox* lastAmp = nullptr;
                bool hasTone = false;
                for (auto* candidate : plugins)
                {
                    if (candidate->Name == "AmpTone")
                    {
                        head = lastAmp;
                        hasTone = true;
                        break;
                    }
                    if (candidate->Category == PluginCategory::Amp)
                    {
                        lastAmp = candidate;
                        if (!head) head = candidate;
                    }
                }
                bool ampLane = head || hasTone || element->Name == "Split1" ||
                    element->Name.starts_with("Branch");
                // Switched off: the lane still sounds until it has faded out
                const bool sounding = head && (head->Enabled || head->ActiveMix > 0) && head->PrepareAudioBlock();
                if (ampLane && !sounding)
                {
                    if (head) head->ActiveMix = 0;
                    // Preserve the split snapshot for later lanes, but never sum dry input.
                    if (isSplit) std::fill_n(output, count, 0.0f);
                    prevWasSplit = isSplit;
                    inSplit = isSplit || element->IsBranch;
                    continue;
                }
            }

            float* processBuffer = output;

            if (isBranch)
            {
                memcpy(branchBuffer.data(), splitBuffer.data(), count * sizeof(float));
                processBuffer = branchBuffer.data();
            }

            // In a parallel lane the amp switches the whole lane, not just itself: hold it on and fade the lane's output
            float laneMix = 1.0f;
            const float laneStep = head ? FadeStep(*head) : 0.0f;
            const bool ampEnabled = head && head->Enabled;

            if (head)
            {
                if (head->ActiveMix < 0)
                    head->ActiveMix = ampEnabled ? 1.0f : 0.0f;

                laneMix = head->ActiveMix;

                if (laneMix == 0)
                {
                    for (auto& plugin : plugins)
                        plugin->instanceClear();
                }
            }

            for (auto& plugin : plugins)
            {
                if (plugin == head)
                {
                    if (plugin->InputGain != nullptr)
                        plugin->InputGain->compute((int)count, processBuffer, processBuffer);

                    plugin->compute((int)count, processBuffer, processBuffer);

                    if (plugin->OutputVolume != nullptr)
                        plugin->OutputVolume->compute((int)count, processBuffer, processBuffer);
                }
                else if (plugin->Enabled || (plugin->ActiveMix > 0))
                {
                    // A standalone empty capture is transparent, including its input gain.
                    if (!plugin->PrepareAudioBlock()) continue;

                    RunPlugin(*plugin, processBuffer, count);
                }

                if (plugin == monitorPlugin)
                {
                    monitorCallback(processBuffer, (int)count);
                }
            }

            if (head && (laneMix != (ampEnabled ? 1.0f : 0.0f)))
            {
                for (size_t i = 0; i < count; i++)
                {
                    laneMix = std::clamp(laneMix + laneStep, 0.0f, 1.0f);
                    processBuffer[i] *= laneMix;
                }

                head->ActiveMix = laneMix;
            }

            if (isBranch)
            {
                // Merge this branch back onto the main path
                for (size_t i = 0; i < count; i++)
                {
                    output[i] += branchBuffer[i];
                }
            }

            prevWasSplit = isSplit;
            inSplit = isSplit || element->IsBranch;
        }
    }

    if (ramp != 0)
    {
        for (size_t i = 0; i < count; i++)
        {
            float rampPercent = (float)rampSamplesSoFar / (float)rampSamples;

            rampSamplesSoFar = std::min(rampSamplesSoFar + 1, rampSamples);

            output[i] *= (ramp == -1) ? (1.0f - rampPercent) : rampPercent;
        }
    }

    // One bad value from a driver, a capture or a hosted plugin stays in every filter after it, and the rig is silent
    // until the app restarts. Drop the block and start the plugins again.
    if (!AllFinite(output, count))
    {
        std::fill_n(output, count, 0.0f);

        for (auto& element : chainList)
        {
            for (auto& plugin : element->Plugins.GetRead())
                plugin->NeedsInit = true;
        }

        needPluginUpdate = true;
    }

    // restore previous floating point state
    std::feupdateenv(&fe_state);
}
