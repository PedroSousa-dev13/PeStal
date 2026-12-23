
#include "DefaultPlugins.h"

#include "Gain.h"
#include "GuitarConvolver.h"
#include "PitchDetector.h"
#include "Metronome.h"
#include "AudioFilePlayer.h"
#include "AudioFileRecorder.h"
#include "NAM.h"
#include "NAMMultiBand.h"
#include "VstHost.h"
#include "MicSim.h"
#include "AmpTone.h"
#include "Tremolo.h"
#include "PitchShift.h"
#include "Fuzz.h"
#include "GraphicEqualizer.h"
#include "SymDspStomp.h"
#include "SymDsp/HighLowFilterDsp.h"
#include "SymDsp/NoiseGateDsp.h"
#include "SymDsp/MultiGateDsp.h"
#include "SymDsp/CompressorDsp.h"
#include "SymDsp/PhaserDsp.h"
#include "SymDsp/VibratoDsp.h"
#include "SymDsp/FlangerDsp.h"
#include "SymDsp/ChorusDsp.h"
#include "SymDsp/DelayDsp.h"
#include "SymDsp/WahDsp.h"
#include "SymDsp/AutoWahDsp.h"
#include "SymDsp/ReverbDsp.h"
#include "SymDsp/PlateDsp.h"
#include "SymDsp/ShimmerDsp.h"
#include "SymDsp/SpringDsp.h"
#include "SymDsp/ScreamerDsp.h"
#include "SymDsp/DistortionDsp.h"
#include "SymDsp/OctaveDsp.h"

StompBox* CreateInputGainPlugin(PluginFactory &factory)
{
	Gain* input = new Gain(0, -40, 40);

	input->IsUserSelectable = false;

	return input;
}

StompBox* CreateMasterVolumePlugin(PluginFactory& factory)
{
	Gain* master = new Gain(0, -40, 40);

	master->GetParameter("Gain")->Name = "Volume";

	master->IsUserSelectable = false;

	return master;
}

StompBox* CreateGuitarConvolverPlugin(PluginFactory& factory)
{
	GuitarConvolver* convolver = new GuitarConvolver(factory.GetFileType("Cabinets", { ".wav" }));
	convolver->Category = PluginCategory::Cab;

	// PeStal divergence (D-20): no 2048-sample cap — cab IRs load in full (ConvoReverb already lifts it);
	// the tail is still trimmed below the epsilon threshold. Without this, long IRs lose their decay.
	convolver->SetMaxIRSamples(-1);

	return convolver;
}

StompBox* CreateConvolutionReverbPlugin(PluginFactory& factory)
{
	GuitarConvolver* reverb = new GuitarConvolver(factory.GetFileType("Reverb", { ".wav" }));
	reverb->Description = "Convolution reverb (impulse response)";
	reverb->Category = PluginCategory::Reverb;

	reverb->GetParameter("Dry")->SetValue(1);
	reverb->GetParameter("Dry")->DefaultValue = 1;
	reverb->GetParameter("Wet")->SetValue(0.3f);
	reverb->GetParameter("Wet")->DefaultValue = 0.3f;

	reverb->SetMaxIRSamples(-1);
	reverb->SetIREpsilon(0);
	reverb->SetThreaded(true);
    reverb->EnableTailControls();

	return reverb;
}

StompBox* CreateNAMPlugin(PluginFactory& factory)
{
	NAM* nam = new NAM(factory.GetFileType("NAM", { ".nam", ".json", ".aidax" }));
	nam->Category = PluginCategory::Amp;

	nam->InputGain = CreateInputGainPlugin(factory);
	nam->OutputVolume = CreateMasterVolumePlugin(factory);

	return nam;
}

StompBox* CreateNAMMultiBandPlugin(PluginFactory& factory)
{
	NAMMultiBand* nam = new NAMMultiBand(factory.GetFileType("NAM", { ".nam", ".json", ".aidax" }));
	nam->Category = PluginCategory::Amp;

	return nam;
}

StompBox* CreateLevelPlugin(PluginFactory& factory)
{
	Gain* level = new Gain(0, -40, 40);

	level->GetParameter("Gain")->Name = "Volume";
	level->Category = PluginCategory::Dynamics;

	return level;
}

StompBox* CreateBoostPlugin(PluginFactory& factory)
{
	Gain* gain = new Gain(10, 0, 20);
	gain->Description = "Clean boost effect";
	gain->Category = PluginCategory::Drive;

	gain->BackgroundColor = "#e31b00";
	gain->ForegroundColor = "#ffffff";

	return gain;
}

StompBox* CreateScreamerPlugin(PluginFactory& factory)
{
	// Name, category, colors and parameters come from the SymDsp effect (stompbox-symdsp/Effects/Screamer.cs).
	return new SymDspStomp<ScreamerDsp>();
}

StompBox* CreateShimmerPlugin(PluginFactory& factory)
{
	// Name, category, colors and parameters come from the SymDsp effect (stompbox-symdsp/Effects/Shimmer.cs):
	// a plate reverb with an octave-shifted feedback path.
	return new SymDspStomp<ShimmerDsp>();
}

StompBox* CreateSpringPlugin(PluginFactory& factory)
{
	// Name, category, colors and parameters come from the SymDsp effect (stompbox-symdsp/Effects/Spring.cs):
	// a two-spring tank with a dispersive allpass bounce.
	return new SymDspStomp<SpringDsp>();
}

StompBox* CreateDistortionPlugin(PluginFactory& factory)
{
	// Name, category, colors and parameters come from the SymDsp effect (stompbox-symdsp/Effects/Distortion.cs):
	// a soft/hard clipping distortion, complementing the Screamer's overdrive.
	return new SymDspStomp<DistortionDsp>();
}

StompBox* CreateOctavePlugin(PluginFactory& factory)
{
	// Name, category, colors and parameters come from the SymDsp effect (stompbox-symdsp/Effects/Octave.cs):
	// an octave-down voice under the dry signal.
	return new SymDspStomp<OctaveDsp>();
}

StompBox* CreateCompressorPlugin(PluginFactory& factory)
{
	// Name, category, colors, parameters and the Comp meter come from the SymDsp effect
	// (stompbox-symdsp/Effects/Compressor.cs).
	return new SymDspStomp<CompressorDsp>();
}

StompBox* CreateFuzzPlugin(PluginFactory& factory)
{
	Fuzz* fuzz = new Fuzz();
	fuzz->Category = PluginCategory::Drive;

	fuzz->BackgroundColor = "#fabd00";

	return fuzz;
}

StompBox* CreateAutoWahPlugin(PluginFactory& factory)
{
	// Name, category, colors and parameters come from the SymDsp effect (stompbox-symdsp/Effects/AutoWah.cs).
	auto* wah = new SymDspStomp<AutoWahDsp>();
    wah->GetParameter("Reverse")->ParameterType = PARAMETER_TYPE_BOOL;
    return wah;
}

StompBox* CreateWahPlugin(PluginFactory& factory)
{
	// Name, category, colors and parameters come from the SymDsp effect (stompbox-symdsp/Effects/Wah.cs).
	return new SymDspStomp<WahDsp>();
}

StompBox* CreatePhaserPlugin(PluginFactory& factory)
{
	// Name, category, colors and parameters come from the SymDsp effect (stompbox-symdsp/Effects/Phaser.cs).
	return new SymDspStomp<PhaserDsp>();
}

StompBox* CreateVibratoPlugin(PluginFactory& factory)
{
	// Name, category, colors and parameters come from the SymDsp effect (stompbox-symdsp/Effects/Vibrato.cs).
	return new SymDspStomp<VibratoDsp>();
}

StompBox* CreatePitchShiftPlugin(PluginFactory& factory)
{
	PitchShift* pitchShift = new PitchShift();
	pitchShift->Category = PluginCategory::Modulation;

	pitchShift->BackgroundColor = "#c4161c";
	pitchShift->ForegroundColor = "#ffffff";

	return pitchShift;
}

StompBox* CreateFlangerPlugin(PluginFactory& factory)
{
	// Name, category, colors and parameters come from the SymDsp effect (stompbox-symdsp/Effects/Flanger.cs).
	return new SymDspStomp<FlangerDsp>();
}

StompBox* CreateChorusPlugin(PluginFactory& factory)
{
	// Name, category, colors and parameters come from the SymDsp effect (stompbox-symdsp/Effects/Chorus.cs).
	return new SymDspStomp<ChorusDsp>();
}

StompBox* CreateTremoloPlugin(PluginFactory& factory)
{
	Tremolo* tremolo = new Tremolo();
	tremolo->Category = PluginCategory::Modulation;

	tremolo->BackgroundColor = "#008a60";
	tremolo->ForegroundColor = "#ffffff";

	return tremolo;
}

StompBox* CreateDelayPlugin(PluginFactory& factory)
{
	// Name, category, colors and parameters come from the SymDsp effect (stompbox-symdsp/Effects/Delay.cs).
	return new SymDspStomp<DelayDsp>();
}

StompBox* CreateReverbPlugin(PluginFactory& factory)
{
	// Name, category, colors and parameters come from the SymDsp effect (stompbox-symdsp/Effects/Reverb.cs).
	return new SymDspStomp<ReverbDsp>();
}

StompBox* CreatePlatePlugin(PluginFactory& factory)
{
	// Name, category, colors and parameters come from the SymDsp effect (stompbox-symdsp/Effects/Plate.cs).
	return new SymDspStomp<PlateDsp>();
}

StompBox* CreateEQ7Plugin(PluginFactory& factory)
{
	float* frequencies = new float[7];
	float startFrequency = 100;

	for (int band = 0; band < 7; band++)
	{
		frequencies[band] = startFrequency * (float)pow(2, band);
	}

	GraphicEqualizer* eq7 = new GraphicEqualizer(7, frequencies, 1);
	eq7->Description = "7-band EQ for guitar frequencies";
	eq7->Category = PluginCategory::EQ;

	eq7->BackgroundColor = "#d6d3c1";

	return eq7;
}

StompBox* CreateBassEQ7Plugin(PluginFactory& factory)
{
	float* frequencies = new float[7];

	frequencies[0] = 50;
	frequencies[1] = 120;
	frequencies[2] = 400;
	frequencies[3] = 500;
	frequencies[4] = 800;
	frequencies[5] = 4500;
	frequencies[6] = 10000;


	GraphicEqualizer* beq7 = new GraphicEqualizer(7, frequencies, 1);
	beq7->Description = "7-band EQ for bass frequencies";
	beq7->Category = PluginCategory::EQ;

	beq7->BackgroundColor = "#a0a0a0";

	return beq7;
}

StompBox* CreateHighLowFilter(PluginFactory& factory)
{
	// Name, category and parameters come from the SymDsp effect (stompbox-symdsp/Effects/HighLowFilter.cs).
	return new SymDspStomp<HighLowFilterDsp>();
}

StompBox* CreateNoiseGatePlugin(PluginFactory& factory)
{
	// Name, category, colors and parameters come from the SymDsp effect (stompbox-symdsp/Effects/NoiseGate.cs).
	return new SymDspStomp<NoiseGateDsp>();
}

StompBox* CreateMultiGatePlugin(PluginFactory& factory)
{
	// From the SymDsp effect (stompbox-symdsp/Effects/MultiGate.cs).
	return new SymDspStomp<MultiGateDsp>();
}

StompBox* CreateTunerPlugin(PluginFactory& factory)
{
	PitchDetector* tuner = new PitchDetector(4096);

	tuner->IsUserSelectable = false;
	tuner->Enabled = false;

	return tuner;
}

StompBox* CreateMetronomePlugin(PluginFactory& factory)
{
    // Utility, not a pedal: pinned in MasterOut so the click sums into the output after the rig
    Metronome* metronome = new Metronome();

    metronome->IsUserSelectable = false;

    return metronome;
}

StompBox* CreateAudioFilePlayerPlugin(PluginFactory& factory)
{
	AudioFilePlayer* player = new AudioFilePlayer(factory.GetFileType("Music", { ".wav", ".ogg", ".mp3" }));

	player->IsUserSelectable = false;

	return player;
}

StompBox* CreateAudioFileRecorderPlugin(PluginFactory& factory)
{
	AudioFileRecorder* recorder = new AudioFileRecorder(factory.GetDataPath() / "Music");

	recorder->IsUserSelectable = false;

	return recorder;
}

StompBox* CreateMicSimPlugin(PluginFactory& factory)
{
    // Mic placement/colour for the cab — the DuFFuL CAB page's mic controls, PeStal edition
    return new MicSim();
}

StompBox* CreateVstHostPlugin(PluginFactory& factory)
{
    // External VST3s live in the VST3 folder under the data path (a bundle folder or a bare .vst3 PE)
    return new VstHost(factory.GetFileType("VST3", { ".vst3" }));
}

void AddDefaultPlugins(PluginFactory& factory)
{
	factory.AddPlugin("Boost", &CreateBoostPlugin);
	factory.AddPlugin("Screamer", &CreateScreamerPlugin);
	factory.AddPlugin("Compressor", &CreateCompressorPlugin);
	factory.AddPlugin("Fuzz", &CreateFuzzPlugin);
	factory.AddPlugin("AutoWah", &CreateAutoWahPlugin);
	factory.AddPlugin("Wah", &CreateWahPlugin);
	factory.AddPlugin("Phaser", &CreatePhaserPlugin);
	factory.AddPlugin("Vibrato", &CreateVibratoPlugin);
	factory.AddPlugin("PitchShift", &CreatePitchShiftPlugin);
	factory.AddPlugin("Flanger", &CreateFlangerPlugin);
	factory.AddPlugin("Chorus", &CreateChorusPlugin);
	factory.AddPlugin("Tremolo", &CreateTremoloPlugin);
	factory.AddPlugin("Delay", &CreateDelayPlugin);
	factory.AddPlugin("Reverb", &CreateReverbPlugin);
	factory.AddPlugin("Plate", &CreatePlatePlugin);
	factory.AddPlugin("Shimmer", &CreateShimmerPlugin);
	factory.AddPlugin("Spring", &CreateSpringPlugin);
	factory.AddPlugin("Distortion", &CreateDistortionPlugin);
	factory.AddPlugin("Octave", &CreateOctavePlugin);
	factory.AddPlugin("ConvoReverb", &CreateConvolutionReverbPlugin);
	factory.AddPlugin("NAM", &CreateNAMPlugin);
	factory.AddPlugin("NAMMulti", &CreateNAMMultiBandPlugin);
	factory.AddPlugin("AmpTone", [](PluginFactory&) -> StompBox* { return new AmpTone(); });
	factory.AddPlugin("EQ-7", &CreateEQ7Plugin);
	factory.AddPlugin("BEQ-7", &CreateBassEQ7Plugin);
	factory.AddPlugin("HighLow", &CreateHighLowFilter);
	factory.AddPlugin("NoiseGate", &CreateMultiGatePlugin);
	factory.AddPlugin("SimpleGate", &CreateNoiseGatePlugin);
	factory.AddPlugin("Cabinet", &CreateGuitarConvolverPlugin);
	factory.AddPlugin("Level", &CreateLevelPlugin);
	factory.AddPlugin("Input", &CreateInputGainPlugin);
	factory.AddPlugin("Master", &CreateMasterVolumePlugin);
	factory.AddPlugin("Tuner", &CreateTunerPlugin);
	factory.AddPlugin("Metronome", &CreateMetronomePlugin);
	factory.AddPlugin("VstHost", &CreateVstHostPlugin);
	factory.AddPlugin("MicSim", &CreateMicSimPlugin);
	factory.AddPlugin("AudioFilePlayer", &CreateAudioFilePlayerPlugin);
	factory.AddPlugin("AudioFileRecorder", &CreateAudioFileRecorderPlugin);
}