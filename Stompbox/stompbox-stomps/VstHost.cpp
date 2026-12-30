// Stage 1 VST3 host for PeStal: loads an external .vst3 and processes it inside the rig graph.
// Manual COM (no SDK base sources compiled): every host-side interface carries its own atomic refcount.
#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#endif

#include "VstHost.h"

#include "pluginterfaces/base/funknown.h"
#include "pluginterfaces/base/ipluginbase.h"
#include "pluginterfaces/vst/ivstaudioprocessor.h"
#include "pluginterfaces/vst/ivstcomponent.h"
#include "pluginterfaces/vst/ivsteditcontroller.h"
#include "pluginterfaces/vst/ivsthostapplication.h"
#include "pluginterfaces/vst/ivstmessage.h"
#include "pluginterfaces/vst/ivstparameterchanges.h"
#include "pluginterfaces/vst/vstspeaker.h"

#include <atomic>
#include <cstring>
#include <filesystem>
#include <iterator>
#include <list>
#include <mutex>

using namespace Steinberg;
using namespace Steinberg::Vst;

#ifndef _WIN32
// VST3s load on Windows only (Load returns before this): lets the engine build elsewhere, for the offline tests.
static void* GetProcAddress(void*, const char*) { return nullptr; }
#endif

// ---- string helpers (String128 is UTF-16 on every platform; class ids are 8-bit hex) ----

static std::string String128ToUtf8(const String128 str)
{
    std::string result;

    for (int32 i = 0; i < 128; i++)
    {
        uint16 code = (uint16)str[i];

        if (code == 0)
            break;

        if (code < 0x80)
            result.push_back((char)code);
        else if (code < 0x800)
        {
            result.push_back((char)(0xC0 | (code >> 6)));
            result.push_back((char)(0x80 | (code & 0x3F)));
        }
        else
        {
            result.push_back((char)(0xE0 | (code >> 12)));
            result.push_back((char)(0x80 | ((code >> 6) & 0x3F)));
            result.push_back((char)(0x80 | (code & 0x3F)));
        }
    }

    return result;
}

static void Utf16FromUtf8(const std::string& utf8, String128 dst)
{
    int32 i = 0;
    int32 o = 0;

    while (utf8[(size_t)i] && o < 127)
    {
        unsigned char c = (unsigned char)utf8[i++];
        uint16 code;

        if (c < 0x80)
            code = c;
        else if ((c & 0xE0) == 0xC0)
            code = (uint16)(((c & 0x1F) << 6) | ((unsigned char)utf8[i++] & 0x3F));
        else
            code = (uint16)(((c & 0x0F) << 12) | (((unsigned char)utf8[i++] & 0x3F) << 6) | ((unsigned char)utf8[i++] & 0x3F));

        dst[o++] = (TChar)code;
    }

    dst[o] = 0;
}

static void TuidToHex(const TUID tuid, char* out)
{
    static const char digits[] = "0123456789abcdef";

    for (int i = 0; i < 16; i++)
    {
        unsigned char byte = (unsigned char)tuid[i];

        out[i * 2] = digits[byte >> 4];
        out[i * 2 + 1] = digits[byte & 0x0F];
    }

    out[32] = 0;
}

// ---- host-side IHostApplication (the plugins ask for it at initialize; a stub is enough) ----

class HostApp : public Vst::IHostApplication
{
public:
    std::atomic<uint32> refs { 1 };

    uint32 addRef() override { return ++refs; }
    uint32 release() override { return --refs; }

    tresult PLUGIN_API queryInterface(const TUID _iid, void** obj) override
    {
        if (memcmp(_iid, Vst::IHostApplication_iid, sizeof(TUID)) == 0)
        {
            *obj = this;
            addRef();
            return kResultTrue;
        }

        *obj = nullptr;
        return kNoInterface;
    }

    tresult PLUGIN_API getName(String128 name) override
    {
        Utf16FromUtf8("PeStal", name);
        return kResultTrue;
    }

    tresult PLUGIN_API createInstance(TUID cid, TUID _iid, void** obj) override
    {
        (void)cid;
        (void)_iid;
        (void)obj;
        return kResultFalse;
    }
};

static HostApp hostApp;

// ---- host-side IComponentHandler (no UI in stage 1: the plugin never drives parameter changes) ----

class HostHandler : public Vst::IComponentHandler
{
public:
    std::atomic<uint32> refs { 1 };

    uint32 addRef() override { return ++refs; }
    uint32 release() override { return --refs; }

    tresult PLUGIN_API queryInterface(const TUID _iid, void** obj) override
    {
        if (memcmp(_iid, Vst::IComponentHandler_iid, sizeof(TUID)) == 0)
        {
            *obj = this;
            addRef();
            return kResultTrue;
        }

        *obj = nullptr;
        return kNoInterface;
    }

    tresult PLUGIN_API beginEdit(ParamID id) override { (void)id; return kResultTrue; }
    tresult PLUGIN_API performEdit(ParamID id, ParamValue value) override { (void)id; (void)value; return kResultTrue; }
    tresult PLUGIN_API endEdit(ParamID id) override { (void)id; return kResultTrue; }
    tresult PLUGIN_API restartComponent(int32 flags) override { (void)flags; return kResultTrue; }
};

// ---- host-side IParameterChanges: the control thread queues normalized values, the audio thread merges them
// into the queues the plugin reads during process. Queues live in a list so the pointers handed to the plugin
// stay valid; the merge/clear happen on the audio thread only. ----

class HostParamQueue : public Vst::IParamValueQueue
{
public:
    ParamID id = 0;
    std::vector<std::pair<int32, ParamValue>> points;

    ParamID getParameterId() override { return id; }
    int32 getPointCount() override { return (int32)points.size(); }

    tresult getPoint(int32 index, int32& sampleOffset, ParamValue& value) override
    {
        if (index < 0 || (size_t)index >= points.size())
            return kResultFalse;

        sampleOffset = points[(size_t)index].first;
        value = points[(size_t)index].second;
        return kResultTrue;
    }

    tresult addPoint(int32 sampleOffset, ParamValue value, int32& index) override
    {
        index = (int32)points.size();
        points.emplace_back(sampleOffset, value);
        return kResultTrue;
    }

    uint32 addRef() override { return 1; }
    uint32 release() override { return 0; }

    tresult PLUGIN_API queryInterface(const TUID _iid, void** obj) override
    {
        if (memcmp(_iid, Vst::IParamValueQueue_iid, sizeof(TUID)) == 0) { *obj = this; return kResultTrue; }
        *obj = nullptr;
        return kNoInterface;
    }
};

class HostParamChanges : public Vst::IParameterChanges
{
public:
    // Control thread
    void Set(ParamID id, ParamValue value)
    {
        std::lock_guard<std::mutex> lock(mutex);
        pendingAdds.emplace_back(id, value);
    }

    // Audio thread, before process: fold the pending adds into the queues
    void PrepareForProcess()
    {
        std::lock_guard<std::mutex> lock(mutex);

        for (const auto& [id, value] : pendingAdds)
        {
            HostParamQueue* queue = nullptr;

            for (auto& q : queues)
                if (q.id == id)
                    queue = &q;

            if (queue == nullptr)
            {
                queues.emplace_back();
                queue = &queues.back();
                queue->id = id;
            }

            int32 index = 0;
            queue->addPoint(0, value, index);
        }

        pendingAdds.clear();
    }

    // Audio thread, after process
    void Clear()
    {
        std::lock_guard<std::mutex> lock(mutex);

        for (auto& q : queues)
            q.points.clear();

        pendingAdds.clear();
    }

    int32 getParameterCount() override { return (int32)queues.size(); }

    IParamValueQueue* getParameterData(int32 index) override
    {
        if (index < 0 || (size_t)index >= queues.size())
            return nullptr;

        auto it = queues.begin();
        std::advance(it, index);
        return &*it;
    }

    IParamValueQueue* addParameterData(const ParamID& id, int32& index) override
    {
        (void)id;
        (void)index;
        return nullptr; // the host fills the queues itself; the plugin only reads them
    }

    uint32 addRef() override { return 1; }
    uint32 release() override { return 0; }

    tresult PLUGIN_API queryInterface(const TUID _iid, void** obj) override
    {
        if (memcmp(_iid, Vst::IParameterChanges_iid, sizeof(TUID)) == 0) { *obj = this; return kResultTrue; }
        *obj = nullptr;
        return kNoInterface;
    }

private:
    std::mutex mutex;
    std::list<HostParamQueue> queues;
    std::vector<std::pair<ParamID, ParamValue>> pendingAdds;
};

// ---- the loaded VST3 instance ----

struct VstParamInfo
{
    ParamID id = 0;
    std::string title;
    int32 steps = 0;
};

class VstLoaded
{
public:
    std::vector<VstParamInfo> params;
    HostHandler handler;

#ifdef _WIN32
    HMODULE module = nullptr;
#else
    void* module = nullptr;
#endif

    Steinberg::IPluginFactory* factory = nullptr;
    Vst::IComponent* component = nullptr;
    Vst::IAudioProcessor* processor = nullptr;
    Vst::IEditController* controller = nullptr;

    ~VstLoaded()
    {
        if (controller)
            controller->setComponentHandler(nullptr);

        if (processor)
        {
            processor->setProcessing(false);
            processor->release();
        }

        if (component)
            component->setActive(false);

        if (controller)
        {
            controller->terminate();
            controller->release();
        }

        if (component)
        {
            component->terminate();
            component->release();
        }

        if (factory)
            factory->release();

#ifdef _WIN32
        if (module)
            FreeLibrary(module);
#endif
    }

    bool Load(const std::filesystem::path& selectedPath, int sampleRate)
    {
        static int loadCount = 0; fprintf(stderr, "VST3: Load enter #%d\n", ++loadCount);
        std::filesystem::path binary = ResolveBinaryPath(selectedPath);
        fprintf(stderr, "VST3: resolved -> %s\n", binary.empty() ? "(empty)" : binary.string().c_str());

        if (binary.empty())
            return false;

#ifdef _WIN32
        std::wstring wide = binary.wstring();
        fprintf(stderr, "VST3: LoadLibraryW begin\n");
        module = (HMODULE)LoadLibraryW(wide.c_str());
        fprintf(stderr, "VST3: LoadLibraryW done\n");
#else
        (void)sampleRate;
        return false; // stage 1 hosts on Windows only
#endif

        fprintf(stderr, "VST3: LoadLibrary ok\n");
        if (!module)
            return false;

        using GetFactoryProc = Steinberg::IPluginFactory* (*)();
        auto getFactory = (GetFactoryProc)(void*)GetProcAddress(module, "GetPluginFactory");

        fprintf(stderr, "VST3: GetPluginFactory ok\n");
        if (!getFactory)
            return false;

        factory = getFactory();

        fprintf(stderr, "VST3: factory ok\n");
        if (!factory)
            return false;

        TUID zeroCid = {};
        PClassInfo info(zeroCid, 0, "Fx", "VstHost");
        fprintf(stderr, "VST3: getClassInfo\n");
        factory->getClassInfo(0, &info);

        char cid[33];
        TuidToHex(info.cid, cid);

        // JUCE's factory memcpy()s _iid as raw TUID bytes and compares cid against the class entries;
        // try the sensible combinations until one sticks (the prints say which).
        char componentIidHex[33];
        TuidToHex(Vst::IComponent_iid, componentIidHex);

        bool cidRaw = false;

        auto tryCreate = [&](const char* cidArg, const char* iidArg, const char* tag, bool raw) -> bool
        {
            component = nullptr;
            Steinberg::tresult r = factory->createInstance(cidArg, iidArg, (void**)&component);
            fprintf(stderr, "VST3: createInstance %s -> %d comp=%p\n", tag, (int)r, (void*)component);

            if (r == kResultTrue && component)
            {
                cidRaw = raw;
                return true;
            }

            if (component)
            {
                component->release();
                component = nullptr;
            }

            return false;
        };

        if (!tryCreate(componentIidHex, reinterpret_cast<const char*>(Vst::IComponent_iid), "hexcid+rawiid", false) &&
            !tryCreate(reinterpret_cast<const char*>(info.cid), reinterpret_cast<const char*>(Vst::IComponent_iid), "rawcid+rawiid", true) &&
            !tryCreate(componentIidHex, componentIidHex, "hexcid+hexiid", false))
            return false;

        fprintf(stderr, "VST3: component ok\n");

        fprintf(stderr, "VST3: component initialize\n");
        component->initialize(&hostApp);
        fprintf(stderr, "VST3: component initialized\n");

        if (component->queryInterface(Vst::IEditController_iid, (void**)&controller) != kResultTrue || !controller)
        {
            TUID controllerCid {};

            if (component->getControllerClassId(controllerCid) != kResultTrue)
                return false;

            TuidToHex(controllerCid, cid);

            char controllerCidHex[33];
            TuidToHex(controllerCid, controllerCidHex);

            const char* controllerCidArg = cidRaw ? reinterpret_cast<const char*>(controllerCid) : controllerCidHex;

            if (factory->createInstance(controllerCidArg, reinterpret_cast<const char*>(Vst::IEditController_iid), (void**)&controller) != kResultTrue || !controller)
                return false;
        }

        fprintf(stderr, "VST3: controller ok, initializing\n");
        controller->initialize(&hostApp);
        fprintf(stderr, "VST3: controller initialized\n");

        // Connect component and controller so messages flow both ways
        {
            Vst::IConnectionPoint* componentPoint = nullptr;
            Vst::IConnectionPoint* controllerPoint = nullptr;

            if (component->queryInterface(Vst::IConnectionPoint_iid, (void**)&componentPoint) == kResultTrue &&
                controller->queryInterface(Vst::IConnectionPoint_iid, (void**)&controllerPoint) == kResultTrue &&
                componentPoint && controllerPoint)
            {
                componentPoint->connect(controllerPoint);
                controllerPoint->connect(componentPoint);
            }

            if (componentPoint)
                componentPoint->release();

            if (controllerPoint)
                controllerPoint->release();
        }

        fprintf(stderr, "VST3: connected, setComponentHandler\n");
        controller->setComponentHandler(&handler);
        fprintf(stderr, "VST3: handler set\n");

        Vst::IAudioProcessor* audio = nullptr;

        if (component->queryInterface(Vst::IAudioProcessor_iid, (void**)&audio) != kResultTrue || !audio)
            return false;

        processor = audio; // released in the destructor

        // Mono in / mono out: the rig chains are mono
        Vst::SpeakerArrangement mono = Vst::SpeakerArr::kMono;
        fprintf(stderr, "VST3: setBusArrangements\n");
        processor->setBusArrangements(&mono, 1, &mono, 1);
        component->activateBus(Vst::kAudio, Vst::kInput, 0, true);
        component->activateBus(Vst::kAudio, Vst::kOutput, 0, true);
        fprintf(stderr, "VST3: buses activated\n");

        Vst::ProcessSetup setup {};
        setup.processMode = Vst::kRealtime;
        setup.symbolicSampleSize = Vst::kSample32;
        setup.maxSamplesPerBlock = 4096;
        setup.sampleRate = (Vst::SampleRate)sampleRate;
        processor->setupProcessing(setup);

        component->setActive(true);
        processor->setProcessing(true);
        fprintf(stderr, "VST3: processing on\n");

        fprintf(stderr, "VST3: reading params\n");
        int32 count = controller->getParameterCount();
        fprintf(stderr, "VST3: %d params\n", count);

        for (int32 i = 0; i < count; i++)
        {
            Vst::ParameterInfo paramInfo {};

            if (controller->getParameterInfo(i, paramInfo) != kResultTrue)
                continue;

            VstParamInfo info2;
            info2.id = paramInfo.id;
            info2.title = String128ToUtf8(paramInfo.title);
            info2.steps = paramInfo.stepCount;
            params.push_back(info2);
        }

        return true;
    }

private:
    // The Windows package is a bundle folder (Contents/x86_64-win/*.vst3); a bare .vst3 PE is used as-is
    static std::filesystem::path ResolveBinaryPath(const std::filesystem::path& selected)
    {
        if (!std::filesystem::is_directory(selected))
            return selected;

        std::filesystem::path win = selected / "Contents" / "x86_64-win";

        if (std::filesystem::is_directory(win))
        {
            for (const auto& entry : std::filesystem::directory_iterator(win))
                if (entry.path().extension() == ".vst3" && std::filesystem::is_regular_file(entry))
                    return entry.path();
        }

        // Fallback: any .vst3 file one level down
        for (const auto& entry : std::filesystem::directory_iterator(selected))
            if (entry.is_directory())
            {
                for (const auto& inner : std::filesystem::directory_iterator(entry))
                    if (inner.path().extension() == ".vst3" && std::filesystem::is_regular_file(inner))
                        return inner.path();
            }

        return {};
    }
};

class VstLoader : public FileLoader<VstLoaded>
{
public:
    int rate = 48000;

    explicit VstLoader(const FileType& fileType) : FileLoader<VstLoaded>(fileType) {}

protected:
    VstLoaded* LoadFromFile(const std::filesystem::path& loadPath) override
    {
        VstLoaded* loaded = new VstLoaded();

        if (!loaded->Load(loadPath, rate))
        {
            delete loaded;
            return nullptr;
        }

        return loaded;
    }
};

// ---- VstHost ----

VstHost::VstHost(const FileType& fileType) :
    fileType(fileType),
    loader(new VstLoader(fileType)),
    paramChanges(new HostParamChanges())
{
    Name = "VstHost";
    Description = "External VST3 plugin hosted inside the rig";

    auto& pluginParam = AddParameter();
    pluginParam.SourceVariable = &pluginIndex;
    pluginParam.Name = "Plugin";
    pluginParam.Description = "VST3 plugin file";
    fileType.BindParameter(pluginParam);
}

VstHost::~VstHost()
{
    delete loader;
    delete paramChanges;
}

void VstHost::init(int samplingFreq)
{
    StompBox::init(samplingFreq);

    sampleRate = samplingFreq;
    loader->rate = samplingFreq;
    loader->Reload();
}

void VstHost::SetParameterValue(StompBoxParameter& parameter, float value)
{
    StompBox::SetParameterValue(parameter, value);

    fprintf(stderr, "VST3: SetParameterValue %s = %f\n", parameter.Name.c_str(), value);

    if (parameter.Name == "Plugin")
    {
        LoadIndex((int)value);
        SyncParameterList();
    }
    else if (!dynParamIds.empty())
    {
        size_t index = (size_t)(&parameter - Parameters.data());

        if (index >= 1 && index - 1 < dynParamIds.size())
        {
            ParamID id = dynParamIds[index - 1];
            float span = parameter.MaxValue - parameter.MinValue;
            float normalized = span > 0 ? (value - parameter.MinValue) / span : 0;

            paramChanges->Set(id, normalized < 0 ? 0 : (normalized > 1 ? 1 : normalized));
        }
    }
}

void VstHost::LoadIndex(int index)
{
    loader->LoadIndex(index);
}

void VstHost::SyncParameterList()
{
    VstLoaded* loaded = loader->GetCurrentData();

    // Drop the previous plugin's parameters (Parameters[0] is the file picker)
    Parameters.resize(1);
    dynParamIds.clear();
    dynValues.clear();

    if (loaded == nullptr)
        return;

    dynValues.resize(loaded->params.size(), 0);

    for (size_t i = 0; i < loaded->params.size(); i++)
    {
        const VstParamInfo& info = loaded->params[i];

        auto& newParam = AddParameter();
        newParam.Name = info.title.empty() ? ("Param " + std::to_string((int)i)) : info.title;
        newParam.MinValue = 0;
        newParam.MaxValue = info.steps > 0 ? (float)info.steps : 1.0f;
        newParam.DefaultValue = 0;
        newParam.ParameterType = info.steps == 1 ? PARAMETER_TYPE_BOOL : PARAMETER_TYPE_KNOB;
        newParam.Step = info.steps > 1 ? 1.0f : 0.01f;

        dynParamIds.push_back(info.id);
        Parameters[1 + i].SourceVariable = &dynValues[i];
    }
}

// Stopping and starting the processing is how VST3 lets a host drop delay lines and tails from the audio thread.
void VstHost::instanceClear()
{
    VstLoaded* loaded = loader->GetCurrentData();

    if (loaded == nullptr || loaded->processor == nullptr)
        return;

    loaded->processor->setProcessing(false);
    loaded->processor->setProcessing(true);
}

void VstHost::compute(int count, float* input, float* output)
{
    VstLoaded* loaded = loader->GetCurrentData();

    if (loaded == nullptr || loaded->processor == nullptr)
    {
        memcpy(output, input, (size_t)count * sizeof(float));
        return;
    }

    paramChanges->PrepareForProcess();

    float* inPtr = input;
    float* outPtr = output;

    Vst::AudioBusBuffers inputBus {};
    Vst::AudioBusBuffers outputBus {};

    inputBus.numChannels = 1;
    inputBus.channelBuffers32 = &inPtr;
    outputBus.numChannels = 1;
    outputBus.channelBuffers32 = &outPtr;

    Vst::ProcessData data {};
    data.processMode = Vst::kRealtime;
    data.symbolicSampleSize = Vst::kSample32;
    data.numSamples = count;
    data.numInputs = 1;
    data.inputs = &inputBus;
    data.numOutputs = 1;
    data.outputs = &outputBus;
    data.inputParameterChanges = paramChanges;

    loaded->processor->process(data);

    paramChanges->Clear();
}