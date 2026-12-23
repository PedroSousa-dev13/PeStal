using Stompbox;

namespace PeStalUI.Services;

/// <summary>
/// The detector listens before the rig and passes audio through while tuning.
/// Pitch is an output parameter the detector updates ~10×/second; in-process reads are live native reads
/// (UnmanagedAudioPlugin → NativeApi.GetParameterValue), so the interface's 100 ms timer can poll it directly.
/// </summary>
public class TunerService
{
    const string TunerId = "Tuner";

    readonly EngineService engine;

    public TunerService(EngineService engine) => this.engine = engine;

    /// <summary>Whether the detector is currently enabled (the TUNER tab is open).</summary>
    public bool IsActive { get; private set; }

    IAudioPlugin? Plugin
    {
        get
        {
            IAudioPlugin? plugin = engine.Client.PluginFactory.GetPlugin(TunerId);

            // The instance is created engine-side (SetChain MasterIn Tuner Input); its wrapper is registered
            // when the chain is fetched. Ask for the chain once if the wrapper is not there yet.
            if (plugin == null)
            {
                engine.GetChain("MasterIn");
                plugin = engine.Client.PluginFactory.GetPlugin(TunerId);
            }

            return plugin;
        }
    }

    /// <summary>Enables/disables the detector. Keep the rig audible.</summary>
    public void SetActive(bool active)
    {
        if (IsActive == active) return;

        IsActive = active;
        Reassert();
    }

    /// <summary>Sends the current state to the engine again — after a preset load, which replays Enabled.</summary>
    public void Reassert()
    {
        if (Plugin == null) return;
        if (IsActive) engine.Client.SendCommand("SetParam Tuner Mute 0");
        engine.Client.SendCommand($"SetParam {TunerId} Enabled {(IsActive ? 1 : 0)}");
    }

    /// <summary>The detected pitch in Hz (0 when inactive or silent).</summary>
    public float ReadPitch()
    {
        if (!IsActive) return 0;

        PluginParameter? pitch = Plugin?.GetParameter("Pitch");

        return pitch?.Value ?? 0;
    }
}