using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Avalonia.Threading;
using Stompbox;
using PeStalUI.Services;
using PeStalUI.Utilities;
using PeStalUI.Views;

namespace PeStalUI.ViewModels;

/// <summary>
/// The main window's view model: presets, the rig (backbone blocks as chips + the plugins as cards), the tabs,
/// the commands, and the timer that keeps the interface in step with the engine (parameter values, preset
/// loading finishing, the audio state).
///
/// The rig is the engine's ordered <see cref="RigBlock"/> list: every block is a chip in the signal strip
/// (effects and amp blocks move with ‹ ›; effects can be removed, and an amp while there are two), and the
/// plugins behind the blocks are cards. Each amp block is a complete unit (capture, tonestack, level, cabinet)
/// edited one at a time on the Amp and Cabinet pages. After a preset load the view model syncs the block
/// list with the engine's graph (adopting it, or migrating an older preset) and rebuilds.
/// </summary>
public class MainViewModel : ViewModelBase
{
    public EngineService Engine { get; }
    public AudioService Audio { get; }

    public ParameterViewModel? InputLevel { get; private set; }
    public ParameterViewModel? OutputLevel { get; private set; }

    /// <summary>What the engine measures after the input gain and after the master volume (linear peaks).</summary>
    public ParameterViewModel? InputMeter { get; private set; }
    public ParameterViewModel? OutputMeter { get; private set; }
    public bool HasInputLevel => InputLevel != null;
    public bool HasOutputLevel => OutputLevel != null;

    /// <summary>Five-slot rig snapshots with preview / Save & Play (G3 / G4).</summary>
    public SnapshotService Snapshots { get; private set; } = null!;

    public int ActiveSnapshotSlot => Snapshots?.ActiveSlot ?? 0;
    public bool IsPreviewing => Snapshots?.IsPreviewing ?? false;
    public string PreviewText => Snapshots?.PreviewText ?? "";
    public bool HasSnapshots => Snapshots?.HasAnySnapshot ?? false;

    public void OnUiPropertyChanged(string name) => OnPropertyChanged(name);

    public void SaveCurrentPreset() => Engine.SaveCurrentPreset();

    public void MapMidiController(int cc, string pluginId, string parameterName)
    {
        if (cc is < 0 or > 127 || string.IsNullOrEmpty(pluginId)) return;
        Engine.Client.SendCommand($"MapController {cc} {pluginId} {parameterName}");
    }

    public void ClearMidiMap() => Engine.Client.SendCommand("ClearControllerMap");

    /// <summary>The engine's Tuner plugin and the note/cents/strobe state driven by it (TUNER tab).</summary>
    public TunerService Tuner { get; }
    public TunerViewModel TunerState { get; } = new();

    readonly DispatcherTimer refreshTimer;

    // The needle follows the string on every frame, only while the TUNER tab is open
    readonly DispatcherTimer tunerTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
    readonly System.Diagnostics.Stopwatch tunerClock = new();
    bool wasPresetLoading;
    int lastDefinitionsVersion = -1;

    public MainViewModel(EngineService engine, AudioService audio)
    {
        Engine = engine;
        Audio = audio;
        Snapshots = new SnapshotService(this);
        Tuner = new TunerService(engine);

        RunCommands();

        Engine.ChainChanged += RebuildRig;
        Engine.Presets.CollectionChanged += OnPresetsChanged;

        refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        refreshTimer.Tick += (_, _) => Refresh();
        refreshTimer.Start();
        tunerTimer.Tick += (_, _) =>
        {
            double seconds = Math.Min(tunerClock.Elapsed.TotalSeconds, 0.25);
            tunerClock.Restart();
            TunerState.Update(Tuner.ReadPitch(), seconds);
        };

        RebuildRig();
        RefilterPresets();

        if (InputLevel != null) InputLevel.Parameter.Value = (float)Ui.InputGain;
        if (OutputLevel != null) OutputLevel.Parameter.Value = (float)Ui.OutputVolume;
        Engine.Client.BPM = (float)Math.Clamp(Ui.Tempo, TapTempo.MinBpm, TapTempo.MaxBpm);

        // The last preset the engine has: load it (the setter does), so the app opens on the owner's rig
        string? preset = Engine.CurrentPreset;

        if (preset != null)
        {
            selectedPreset = preset;
            wasPresetLoading = Engine.IsPresetLoading;
        }

        hasChanges = Engine.Session.HasChanges;
        ReportMissing(Engine.Session.Missing);
        if (Engine.Session.Page is "cab" or "fx") SelectTab(Engine.Session.Page);
    }

    // ---- tempo ----

    readonly TapTempo taps = new();
    double lastTempo;

    public decimal? Tempo
    {
        get => Math.Round((decimal)Engine.Client.BPM, 1);
        set
        {
            if (value is not { } bpm || bpm == Tempo) return;
            Engine.Client.BPM = (float)Math.Clamp((double)bpm, TapTempo.MinBpm, TapTempo.MaxBpm);
            OnPropertyChanged();
        }
    }

    public RelayCommand TapTempoCommand => tapTempoCommand ??= new RelayCommand(() =>
    {
        if (taps.Tap(System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency) is { } bpm)
            Tempo = (decimal)Math.Round(bpm, 1);
    });
    RelayCommand? tapTempoCommand;

    // ---- what is remembered between runs ----

    DateTime? levelsChanged;
    (double, double, double) seenLevels;

    /// <summary>Saves the IN and OUT gains and the tempo once they have been still for a second.</summary>
    void RememberLevels()
    {
        // As it is typed or shown, so rounding never looks like a change
        (double, double, double) now = (Math.Round(InputLevel?.Parameter.Value ?? 0, 2), Math.Round(OutputLevel?.Parameter.Value ?? 0, 2),
            Math.Round(Engine.Client.BPM, 1));

        if (now.Item3 != lastTempo)
        {
            lastTempo = now.Item3;
            OnPropertyChanged(nameof(Tempo)); // A preset can bring its own
        }

        if (now != seenLevels) (seenLevels, levelsChanged) = (now, DateTime.UtcNow);
        if (levelsChanged is not { } since || DateTime.UtcNow - since < TimeSpan.FromSeconds(1)) return;

        levelsChanged = null;
        if (now == (Ui.InputGain, Ui.OutputVolume, Ui.Tempo)) return;
        (Ui.InputGain, Ui.OutputVolume, Ui.Tempo) = now;
        Ui.Save();
    }

    // ---- tabs ----

    string activeTab = "amp";

    public string ActiveTab => activeTab;
    public bool IsAmpTab => activeTab == "amp";
    public bool IsCabTab => activeTab == "cab";
    public bool IsFxTab => activeTab == "fx";
    public bool IsTunerTab => activeTab == "tuner";

    public RelayCommand SelectTabCommand { get; private set; } = new(() => { });

    void SelectTab(string? tab)
    {
        if (string.IsNullOrEmpty(tab)) return;

        if (tab == "tone") tab = "amp"; // legacy alias: tone stack now lives on AMP
        if (tab == "practice") tab = "tuner"; // legacy alias: the practice page is now the tuner page
        if (tab is not ("amp" or "cab" or "fx" or "tuner")) return;
        if (tab == activeTab) return;

        activeTab = tab;

        Tuner.SetActive(tab == "tuner");
        if (tab == "tuner")
        {
            TunerState.Reset();
            tunerClock.Restart();
            tunerTimer.Start();
        }
        else tunerTimer.Stop();

        OnPropertyChanged(nameof(ActiveTab));
        OnPropertyChanged(nameof(IsAmpTab));
        OnPropertyChanged(nameof(IsCabTab));
        OnPropertyChanged(nameof(IsFxTab));
        OnPropertyChanged(nameof(IsTunerTab));

        RefreshChainSelection();
    }

    // ---- pedal drops and explicit rig imports ----

    bool isFileDragOver;

    /// <summary>True while files are being dragged over the window (drives the page drop hints).</summary>
    public bool IsFileDragOver
    {
        get => isFileDragOver;
        set
        {
            if (!Set(ref isFileDragOver, value)) return;

            lastReverbHint = ShowReverbDropHint;
            OnPropertyChanged(nameof(ShowReverbDropHint));
        }
    }

    bool lastReverbHint;

    /// <summary>Show the file destination on the Effects page.</summary>
    public bool ShowReverbDropHint => isFileDragOver && activeTab == "fx";

    string dropMessage = "";
    DateTime dropMessageUntil;

    public string DropMessage => dropMessage;

    /// <summary>Short-lived feedback for imports, saves and other rig actions.</summary>
    public void SetDropMessage(string message)
    {
        dropMessage = message;
        dropMessageUntil = DateTime.UtcNow.AddSeconds(6);
        OnPropertyChanged(nameof(DropMessage));
    }

    // A file drop never loads an amp. A new effect owns each file, even on a repeated drop.
    public void ImportDroppedFiles(IEnumerable<string> paths, FxTarget? target = null)
    {
        if (Engine.IsPresetLoading) { SetDropMessage("Wait for the preset to finish loading."); return; }
        FxTarget? next = target ?? (IsFxTab ? DestinationTarget(fxDestinationKey, int.MaxValue) : null);
        int added = 0, skipped = 0;
        string last = "", problem = "";
        foreach (var path in paths)
        {
            var kind = AssetImport.KindOf(path);
            if (kind is not (AssetImport.AssetKind.Capture or AssetImport.AssetKind.Ir) || !File.Exists(path))
            {
                skipped++;
                problem = kind == AssetImport.AssetKind.Archive ? "Extract pedal files first. For rig ZIPs, use Import." :
                    "Choose a NAM, AIDA-X, JSON capture or WAV response.";
                continue;
            }
            bool wav = kind == AssetImport.AssetKind.Ir;
            var destination = next ?? (wav ? FxTarget.SharedPost(int.MaxValue) : FxTarget.SharedPre(int.MaxValue));
            if (destination.IsLane && !Engine.CanAddLaneFx(destination.Slot, destination.IsPost))
            {
                skipped++;
                problem = "Lane full or unavailable. Choose another destination.";
                continue;
            }

            string? pending = null;
            try
            {
                string imported = AssetImport.ImportPedalFile(Engine, path);
                pending = Engine.AddPedal(wav ? "ConvoReverb" : "NAM", destination);
                var card = pending == null ? null : FxCards.FirstOrDefault(c => c.Id == pending);
                if (card == null || !SelectFile(card, wav ? "Impulse" : "Model", imported))
                    throw new InvalidDataException("Unable to select the imported file.");
                pending = null;
                if (next != null && Engine.TargetOf(card.Id) is { } placed)
                    next = placed with { Index = placed.Index + 1 };
                SelectedFxCard = card;
                last = card.PedalTitle;
                added++;
            }
            catch (Exception ex)
            {
                if (pending != null) Engine.RemoveFx(pending);
                Console.Error.WriteLine("Pedal import failed: " + ex.Message);
                skipped++;
                problem = "Could not import " + Path.GetFileName(path) + ". Check file format and folder access.";
            }
        }
        foreach (var c in AllCards()) c.RefreshChoices();
        Refresh();
        if (added > 0) SelectTab("fx");
        string result = added switch
        {
            0 => "No pedals added.",
            1 => "Added pedal " + last + ".",
            _ => $"Added {added} pedals."
        };
        SetDropMessage(skipped > 0 ? $"{result} Skipped {skipped}. {problem}" : result);
    }

    public void AddLibraryPedal(string name, FxTarget destination)
    {
        if (!AddablePlugins.Contains(name)) return;
        string? id = Engine.AddPedal(name, destination);
        if (id == null) { SetDropMessage("Cannot add a pedal here. Check the lane capacity or preset load."); return; }
        SelectFxCard(id);
        SelectTab("fx");
        Refresh();
    }

    public void ImportRigFiles(IEnumerable<string> paths)
    {
        string? capture = null, ir = null;
        int captures = 0, irs = 0, skipped = 0, archives = 0, fromArchives = 0;
        bool captureFromArchive = false, irFromArchive = false;

        foreach (string path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) { skipped++; continue; }

            if (AssetImport.KindOf(path) == AssetImport.AssetKind.Archive)
            {
                (string? archiveCapture, string? archiveIr, int count) = AssetImport.ImportArchive(Engine, path);
                archives++;
                fromArchives += count;

                if (archiveCapture != null) { captures++; capture ??= archiveCapture; captureFromArchive = true; }
                if (archiveIr != null) { irs++; ir ??= archiveIr; irFromArchive = true; }
                if (count == 0 && archiveCapture == null && archiveIr == null) skipped++;

                continue;
            }

            switch (AssetImport.KindOf(path))
            {
                case AssetImport.AssetKind.Capture:
                    captures++;
                    capture ??= path;
                    break;
                case AssetImport.AssetKind.Ir:
                    irs++;
                    ir ??= path;
                    break;
                default:
                    skipped++;
                    break;
            }
        }

        if (capture == null && ir == null)
        {
            SetDropMessage("That file isn't a NAM capture (.nam / .json / .aidax), a cabinet IR (.wav), or a .zip containing them.");
            return;
        }

        if (Amps.Count == 0) AddAmpCommand.Execute(null);

        int slot = SelectedAmpSlot;
        string label = SelectedAmp?.Label ?? "AMP A";
        List<string> loaded = new();

        if (capture != null)
        {
            // Archive entries have already been copied and the engine folder rescanned.
            string imported = captureFromArchive ? capture : AssetImport.Import(Engine, capture, AssetImport.AssetKind.Capture);
            if (ApplyCapture(imported, slot)) loaded.Add("capture " + Path.GetFileNameWithoutExtension(imported));
            else skipped++;
        }

        if (ir != null)
        {
            string imported = irFromArchive ? ir : AssetImport.Import(Engine, ir, AssetImport.AssetKind.Ir);
            if (ApplyIr(imported, slot)) loaded.Add("IR " + Path.GetFileNameWithoutExtension(imported));
            else skipped++;
        }

        if (loaded.Count == 0)
        {
            SetDropMessage($"Couldn't load that file on {label}. It must be a NAM capture or a readable WAV IR.");
            return;
        }

        SelectTab(ir != null && capture == null ? "cab" : "amp");

        string extra = skipped > 0 ? $" {skipped} file(s) skipped." : "";
        if (archives > 0) extra += fromArchives > 0
            ? $" Imported {fromArchives} file(s) from {archives} archive(s)."
            : " All archive files were already imported.";
        if (captures > 1 || irs > 1) extra += " First of each kind used.";
        SetDropMessage($"Loaded {string.Join(" + ", loaded)} on {label}.{extra}");
    }

    // ---- presets ----

    /// <summary>All preset names in the engine.</summary>
    public ObservableCollection<string> Presets => Engine.Presets;

    /// <summary>The presets left after the search box's filter.</summary>
    public ObservableCollection<string> FilteredPresets { get; } = new();

    string presetSearch = "";

    public string PresetSearch
    {
        get => presetSearch;
        set
        {
            if (Set(ref presetSearch, value ?? ""))
            {
                RefilterPresets();
            }
        }
    }

    void OnPresetsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RefilterPresets();
    }

    void RefilterPresets()
    {
        FilteredPresets.Clear();

        foreach (string name in Engine.Presets)
        {
            if (name.Contains(presetSearch.Trim(), StringComparison.OrdinalIgnoreCase))
                FilteredPresets.Add(name);
        }
    }

    string? selectedPreset;

    public string PresetTitle => selectedPreset ?? "Unsaved rig";

    public string? SelectedPreset
    {
        get => selectedPreset;
        set
        {
            if (value == null || value == selectedPreset) return;
            if (Engine.IsPresetLoading || IsPreviewing)
            {
                SetDropMessage(IsPreviewing ? "Finish the snapshot preview before switching presets." : "Wait for the preset to load.");
                return;
            }

            Engine.LoadPreset(value);
            Engine.Session.Settle();
            SyncPresetName();
            wasPresetLoading = Engine.IsPresetLoading;
        }
    }

    bool hasChanges;

    /// <summary>The rig has changes its preset doesn't.</summary>
    public bool HasChanges { get => hasChanges; private set => Set(ref hasChanges, value); }

    /// <summary>Another preset, by hand: asks first when this one has changes that would be lost.</summary>
    public async Task SwitchPreset(string name)
    {
        if (name == selectedPreset || switching) return;

        Engine.Session.Update(immediately: true);

        if (Engine.Session.HasChanges && !IsPreviewing && !Engine.IsPresetLoading)
        {
            switching = true;
            try
            {
                bool? save = await MessageDialog.AskToSaveAsync(
                    $"“{PresetTitle}” has changes you haven't saved. Opening “{name}” replaces them.");
                if (save == null) return;
                if (save == true)
                {
                    if (Engine.CurrentPreset != null) Engine.SaveCurrentPreset();
                    else if (!await SaveCopy("Save preset as")) return;
                }
            }
            finally { switching = false; }
        }

        SelectedPreset = name;
    }

    bool switching;

    void SyncPresetName()
    {
        if (!Set(ref selectedPreset, Engine.CurrentPreset, nameof(SelectedPreset))) return;
        OnPropertyChanged(nameof(PresetTitle));
        SavePresetCommand.Refresh();
        DuplicatePresetCommand.Refresh();
        DeletePresetCommand.Refresh();
        RenamePresetCommand.Refresh();
    }

    async Task<bool> SaveCopy(string title, string? initial = null)
    {
        string? name = await PresetDialog.AskNameAsync(title, initial);
        if (name == null) return false;
        string clean = EngineService.SanitizePresetName(name);
        if (clean.Length == 0)
        {
            await MessageDialog.ShowAsync(title, "Please enter a valid preset name.");
            return false;
        }
        if (Engine.IsReservedPreset(clean)) { SetDropMessage("Reserved preset name. Choose another name."); return false; }
        string? existing = Presets.FirstOrDefault(p => string.Equals(clean, p, StringComparison.OrdinalIgnoreCase));
        if (existing != null && !await MessageDialog.ConfirmAsync("Replace preset?", $"Replace “{existing}” with your current settings?", "Replace")) return false;
        string saved = Engine.SavePresetAs(existing ?? clean);
        if (saved.Length == 0 || !Presets.Contains(saved))
        {
            await MessageDialog.ShowAsync(title, "PeStal could not save the preset. Check the name and folder permissions.");
            return false;
        }
        SyncPresetName();
        if (SelectedPreset != saved) SelectedPreset = saved;
        wasPresetLoading = Engine.IsPresetLoading;
        SetDropMessage($"Saved “{saved}”.");
        return true;
    }

    public RelayCommand SavePresetCommand { get; private set; } = new(() => { });
    public RelayCommand SaveAsPresetCommand { get; private set; } = new(() => { });
    public RelayCommand DuplicatePresetCommand { get; private set; } = new(() => { });
    public RelayCommand RenamePresetCommand { get; private set; } = new(() => { });
    public RelayCommand DeletePresetCommand { get; private set; } = new(() => { });
    public RelayCommand ShowHelpCommand { get; private set; } = new(() => { });
    public RelayCommand CloseHelpCommand { get; private set; } = new(() => { });
    public RelayCommand SetSpectrumModeCommand { get; private set; } = new(() => { });
    public RelayCommand ActivateBlockCommand { get; private set; } = new(() => { });
    public RelayCommand StoreSnapshotCommand { get; private set; } = new(() => { });
    public RelayCommand RecallSnapshotCommand { get; private set; } = new(() => { });
    public RelayCommand PreviewSnapshotCommand { get; private set; } = new(() => { });
    public RelayCommand ClearSnapshotCommand { get; private set; } = new(() => { });
    public RelayCommand CancelPreviewCommand { get; private set; } = new(() => { });
    public RelayCommand SaveAndPlayCommand { get; private set; } = new(() => { });
    public RelayCommand NextTourCommand { get; private set; } = new(() => { });
    public RelayCommand SkipTourCommand { get; private set; } = new(() => { });
    public RelayCommand PrevPresetCommand { get; private set; } = new(() => { });
    public RelayCommand NextPresetCommand { get; private set; } = new(() => { });
    public RelayCommand OpenAudioSettingsCommand { get; private set; } = new(() => { });
    public RelayCommand AddLaneFxCommand { get; private set; } = new(() => { });
    public RelayCommand TripleAmpCommand { get; private set; } = new(() => { });
    public RelayCommand OpenBranchCabCommand { get; private set; } = new(() => { });
    public bool CanMakeTriple => AmpCount < 3;

    public RelayCommand AddAmpCommand { get; private set; } = new(() => { });
    public RelayCommand MoveBlockLeftCommand { get; private set; } = new(() => { });
    public RelayCommand MoveBlockRightCommand { get; private set; } = new(() => { });
    public RelayCommand RemoveBlockCommand { get; private set; } = new(() => { });
    public RelayCommand RemoveFxCardCommand { get; private set; } = new(() => { });
    public RelayCommand RescanFilesCommand { get; private set; } = new(() => { });
    public RelayCommand AddMicSimCommand { get; private set; } = new(() => { });
    public RelayCommand RemoveMicSimCommand { get; private set; } = new(() => { });
    public RelayCommand AddFxByNameCommand { get; private set; } = new(() => { });
    public RelayCommand OpenCaptureLibraryCommand { get; private set; } = new(() => { });
    public RelayCommand OpenMidiMapCommand { get; private set; } = new(() => { });
    public RelayCommand AddInputGateCommand { get; private set; } = new(() => { });
    public RelayCommand AddPostGateCommand { get; private set; } = new(() => { });
    public RelayCommand SelectAmpCommand { get; private set; } = new(() => { });
    public RelayCommand SetInputModeCommand { get; private set; } = new(() => { });
    public RelayCommand SetOversamplingCommand { get; private set; } = new(() => { });
    public RelayCommand SetFxCategoryCommand { get; private set; } = new(() => { });

    // ---- the rig ----

    /// <summary>The rig strip's chips in visual order: shared PRE effects, then each amp lane (PRE pedals, the
    /// amp, POST pedals), then shared POST effects. Amps are fixed in the middle of the chain.</summary>
    public ObservableCollection<RigChipViewModel> RigChips { get; } = new();

    /// <summary>The three regions of the rig: shared input effects, the amp group, shared output effects.</summary>
    public ObservableCollection<RigChipViewModel> PreChips { get; } = new();
    public ObservableCollection<RigChipViewModel> AmpChips { get; } = new();
    public ObservableCollection<RigChipViewModel> PostChips { get; } = new();

    // ---- FX library destination: where the next library pick lands ----

    /// <summary>One choice in the "Add to" selector: a shared input/output chain or one side of an amp lane.</summary>
    public sealed record FxDestination(string Key, string Label);

    public ObservableCollection<FxDestination> FxDestinations { get; } = new();
    string fxDestinationKey = "shared-post";

    public FxDestination? SelectedFxDestination
    {
        get => FxDestinations.FirstOrDefault(d => d.Key == fxDestinationKey) ?? FxDestinations.FirstOrDefault();
        set
        {
            if (value != null && value.Key != fxDestinationKey)
                SetFxDestination(value.Key);
        }
    }

    /// <summary>The destination the library adds to, in words (shown next to the library title).</summary>
    public string FxDestinationLabel => SelectedFxDestination?.Label ?? "Shared output";

    void SetFxDestination(string key)
    {
        if (!FxDestinations.Any(d => d.Key == key)) return;
        if (fxDestinationKey == key) return;

        fxDestinationKey = key;
        OnPropertyChanged(nameof(SelectedFxDestination));
        OnPropertyChanged(nameof(FxDestinationLabel));
    }

    /// <summary>Parses a destination key ("shared-pre", "lane-2-post"…) into a target, or null when invalid.</summary>
    FxTarget? DestinationTarget(string key, int index)
    {
        if (key == "shared-pre") return FxTarget.SharedPre(index);
        if (key == "shared-post") return FxTarget.SharedPost(index);

        string[] parts = key.Split('-');
        if (parts.Length == 3 && parts[0] == "lane" && int.TryParse(parts[1], out int slot) && slot >= 1)
        {
            if (parts[2] == "pre") return FxTarget.LanePre(slot, index);
            if (parts[2] == "post") return FxTarget.LanePost(slot, index);
        }

        return null;
    }

    void RebuildFxDestinations()
    {
        List<FxDestination> next = new() { new("shared-pre", "Shared input (before every amp)") };

        foreach (AmpUnitViewModel unit in Amps.OrderBy(a => a.Slot))
        {
            next.Add(new($"lane-{unit.Slot}-pre", $"{unit.Label} · before the amp"));
            next.Add(new($"lane-{unit.Slot}-post", $"{unit.Label} · after the cabinet"));
        }

        next.Add(new("shared-post", "Shared output (after the mix)"));

        if (next.SequenceEqual(FxDestinations)) return;

        FxDestinations.Clear();

        foreach (FxDestination option in next)
            FxDestinations.Add(option);

        if (!FxDestinations.Any(d => d.Key == fxDestinationKey))
            fxDestinationKey = "shared-post";

        OnPropertyChanged(nameof(SelectedFxDestination));
        OnPropertyChanged(nameof(FxDestinationLabel));
    }

    /// <summary>Adds a library effect to the chosen destination (shared chain or one side of an amp lane).</summary>
    string? AddEffectToDestination(string pluginName)
    {
        if (pluginName == "MicSim")
        {
            // Microphones keep their own slot in the CAB page: a shared effect block
            string? shared = Engine.AddFx(pluginName);
            Refresh();
            return shared;
        }

        FxTarget? target = DestinationTarget(fxDestinationKey, 0);

        if (target is { IsLane: true } lane)
        {
            string? id = Engine.AddLaneFx(lane.Slot, pluginName, lane.IsPost);
            Refresh();
            return id;
        }

        if (target is { Zone: FxZone.SharedPre })
        {
            string? id = Engine.AddFxAt(pluginName, 0);
            Refresh();
            return id;
        }

        string? post = Engine.AddFx(pluginName);
        Refresh();
        return post;
    }

    PluginCardViewModel? SelectFxCard(string? id)
    {
        if (id == null) return null;

        PluginCardViewModel? card = FxCards.FirstOrDefault(c => c.Id == id);
        if (card != null) SelectedFxCard = card;
        return card;
    }

    string chainSummary = "IN → OUT";
    string ampPairLabel = "";

    /// <summary>One-line rig summary for the collapsed dock.</summary>
    public string ChainSummary => chainSummary;

    /// <summary>Parallel / series hint for the expanded amp lane.</summary>
    public string AmpPairLabel => ampPairLabel;

    bool patchbayExpanded;

    public bool PatchbayExpanded
    {
        get => patchbayExpanded;
        set => Set(ref patchbayExpanded, value);
    }

    /// <summary>The effect plugins as cards (used for value refresh and the addables list).</summary>
    public ObservableCollection<PluginCardViewModel> FxCards { get; } = new();

    /// <summary>The FX tab is split: gates get their own deck, everything else stays in the pedalboard.</summary>
    public ObservableCollection<PluginCardViewModel> GateCards { get; } = new();
    public ObservableCollection<PluginCardViewModel> PedalCards { get; } = new();
    public bool HasGates => GateCards.Count > 0;
    public bool NoGates => GateCards.Count == 0;
    public bool NoPedal => PedalCards.Count == 0;

    // ---- amps: one complete unit per amp block (A, B, C, D in rig order) ----
    public ObservableCollection<AmpUnitViewModel> Amps { get; } = new();
    public bool HasAnyAmp => Amps.Count > 0;
    public bool HasMultipleAmps => Amps.Count > 1;

    // Mic placement on the CAB page: the selected amp's lane MicSim, or a shared MicSim block
    public PluginCardViewModel? MicSimCard { get; private set; }
    public bool HasMicSim => MicSimCard != null;
    PluginCardViewModel? sharedMicCard;

    void RefreshMicCard()
    {
        PluginCardViewModel? next = SelectedAmp?.MicCard ?? sharedMicCard;
        if (MicSimCard == next) return;

        MicSimCard = next;
        OnPropertyChanged(nameof(MicSimCard));
        OnPropertyChanged(nameof(MicScopeLabel));
        OnPropertyChanged(nameof(HasMicSim));
    }

    // ---- selected amp: one complete amp unit is edited at a time, at full width ----
    int selectedAmpSlot = 1;

    public int SelectedAmpSlot => selectedAmpSlot;
    public AmpUnitViewModel? SelectedAmp =>
        Amps.FirstOrDefault(a => a.Slot == selectedAmpSlot) ?? Amps.FirstOrDefault();

    public PluginCardViewModel? SelectedAmpCard => SelectedAmp?.AmpCard;
    public PluginCardViewModel? SelectedToneCard => SelectedAmp?.ToneCard;
    public PluginCardViewModel? SelectedCabCard => SelectedAmp?.CabCard;
    public ParameterViewModel? SelectedLevel => SelectedAmp?.Level;

    public bool HasSelectedAmp => SelectedAmpCard != null;
    public bool HasSelectedTone => SelectedToneCard != null;
    public bool HasSelectedCab => SelectedCabCard != null;
    public string SelectedAmpCaptureName => SelectedAmp?.CaptureName ?? "";
    public bool HasSelectedCapture => SelectedAmpCaptureName.Length > 0;
    public string SelectedCabIrName => SelectedAmp?.IrName ?? "";
    public bool HasSelectedCabIr => SelectedCabIrName.Length > 0;

    string micSummary = "No MicSim";
    public string MicSummary => micSummary;

    void SelectAmp(int slot)
    {
        if (!Amps.Any(a => a.Slot == slot)) return;
        if (selectedAmpSlot == slot) return;

        selectedAmpSlot = slot;
        NotifySelectedAmp();
    }

    void NotifySelectedAmp()
    {
        foreach (AmpUnitViewModel unit in Amps)
            unit.IsSelected = unit.Slot == selectedAmpSlot;

        OnPropertyChanged(nameof(SelectedAmpSlot));
        OnPropertyChanged(nameof(SelectedAmp));
        OnPropertyChanged(nameof(SelectedAmpCard));
        OnPropertyChanged(nameof(SelectedToneCard));
        OnPropertyChanged(nameof(SelectedCabCard));
        OnPropertyChanged(nameof(SelectedLevel));
        OnPropertyChanged(nameof(HasSelectedAmp));
        OnPropertyChanged(nameof(HasSelectedTone));
        OnPropertyChanged(nameof(HasSelectedCab));
        OnPropertyChanged(nameof(SelectedAmpCaptureName));
        OnPropertyChanged(nameof(HasSelectedCapture));
        OnPropertyChanged(nameof(SelectedCabIrName));
        OnPropertyChanged(nameof(HasSelectedCabIr));
        OnPropertyChanged(nameof(SelectedAmpTitle));
        RefreshMicCard();
        RefreshChainSelection();
    }

    void RefreshLevelLabels()
    {
        foreach (AmpUnitViewModel unit in Amps)
            unit.LevelLabel = Amps.Count > 1 ? "BLEND " + unit.Letter : "LEVEL";
    }

    /// <summary>Lights the chain tile that matches what the current page is editing.</summary>
    void RefreshChainSelection()
    {
        foreach (RigChipViewModel chip in RigChips)
        {
            bool selected = chip.IsAmp
                ? activeTab is "amp" or "cab" && chip.Block.AmpSlot == selectedAmpSlot
                : activeTab == "fx" && selectedFxCard != null && chip.Block.FxPluginId == selectedFxCard.Id;

            chip.IsSelected = selected;
        }
    }

    /// <summary>Band-free title for the selected amp page.</summary>
    public string SelectedAmpTitle => "Amplifier · " + (SelectedAmp?.Letter ?? "A");

    // ---- selected FX: the active effect shown in the fixed inspector ----
    PluginCardViewModel? selectedFxCard;

    public PluginCardViewModel? SelectedFxCard
    {
        get => selectedFxCard;
        set
        {
            if (!Set(ref selectedFxCard, value)) return;
            OnPropertyChanged(nameof(HasSelectedFx));
            OnPropertyChanged(nameof(SelectedEffectBlock));
            OnPropertyChanged(nameof(EffectPosition));
            OnPropertyChanged(nameof(EffectLocation));
            OnPropertyChanged(nameof(NoSelectedFx));
            RefreshChainSelection();
        }
    }

    public RigChipViewModel? SelectedEffectBlock => RigChips.FirstOrDefault(c =>
        c.IsFx && c.Block.FxPluginId == SelectedFxCard?.Id);

    /// <summary>Where the inspected effect lives and its place inside that zone (e.g. "AMP B · PRE · 2 / 3").</summary>
    public string EffectPosition => SelectedEffectBlock is { } chip
        ? $"{chip.LocationLabel} · {chip.LaneIndex + 1} / {Math.Max(1, chip.ZoneSize)}"
        : "";

    /// <summary>Where the inspected effect lives, in words (inspector header).</summary>
    public string EffectLocation => SelectedEffectBlock?.LocationLabel ?? "";

    public bool HasSelectedFx => SelectedFxCard != null;
    public bool NoSelectedFx => SelectedFxCard == null;

    public ObservableCollection<string> FilteredEffectPlugins { get; } = new();
    string effectSearch = "";

    public string EffectSearch
    {
        get => effectSearch;
        set
        {
            if (Set(ref effectSearch, value ?? ""))
                RefilterEffectPlugins();
        }
    }

    // ---- FX library category filter ----

    string fxCategory = "All";

    public string FxCategory
    {
        get => fxCategory;
        set
        {
            if (value is not ("All" or "Dynamics" or "Drive" or "Modulation" or "Time" or "Post" or "Gates" or "Captures")) return;
            if (!Set(ref fxCategory, value)) return;

            OnPropertyChanged(nameof(IsFxCategoryAll));
            OnPropertyChanged(nameof(IsFxCategoryDynamics));
            OnPropertyChanged(nameof(IsFxCategoryDrive));
            OnPropertyChanged(nameof(IsFxCategoryModulation));
            OnPropertyChanged(nameof(IsFxCategoryTime));
            OnPropertyChanged(nameof(IsFxCategoryPost));
            OnPropertyChanged(nameof(IsFxCategoryGates));
            OnPropertyChanged(nameof(IsFxCategoryCaptures));
            RefilterEffectPlugins();
        }
    }

    public bool IsFxCategoryAll => fxCategory == "All";
    public bool IsFxCategoryDynamics => fxCategory == "Dynamics";
    public bool IsFxCategoryDrive => fxCategory == "Drive";
    public bool IsFxCategoryModulation => fxCategory == "Modulation";
    public bool IsFxCategoryTime => fxCategory == "Time";
    public bool IsFxCategoryPost => fxCategory == "Post";
    public bool IsFxCategoryGates => fxCategory == "Gates";
    public bool IsFxCategoryCaptures => fxCategory == "Captures";

    public bool HasFilteredEffects => FilteredEffectPlugins.Count > 0;
    public bool NoFilteredEffects => FilteredEffectPlugins.Count == 0;

    string? PluginCategoryOf(string name) =>
        Engine.UserSelectablePlugins.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))?.Category;

    bool MatchesFxCategory(string name)
    {
        if (fxCategory == "All") return true;

        string category = PluginCategoryOf(name) ?? "";
        bool Is(params string[] values) => values.Any(v => string.Equals(v, category, StringComparison.OrdinalIgnoreCase));

        return fxCategory switch
        {
            "Captures" => Is("Amp") || name is "NAM" or "NAMMulti",
            "Dynamics" => (Is("Dynamics", "Compressor") || (category.Length == 0 && DynamicsPlugins.Contains(name)))
                && !Is("Gate") && !name.Contains("Gate", StringComparison.OrdinalIgnoreCase),
            "Drive" => Is("Drive", "Overdrive", "Distortion", "Fuzz", "Boost")
                || (PostFxPlugins.Contains(name) && name is "Boost" or "Screamer" or "Fuzz"),
            "Modulation" => Is("Modulation", "Chorus", "Flanger", "Phaser", "Tremolo", "Vibrato", "Wah", "Pitch")
                || ModulationPlugins.Contains(name),
            "Time" => Is("Time", "Delay", "Reverb")
                || TimePlugins.Contains(name),
            "Post" => Is("Post", "PostFx", "EQ", "Equalizer")
                || (PostFxPlugins.Contains(name) && name is "EQ-7" or "BEQ-7" or "HighLow"),
            "Gates" => Is("Gate", "Gates") || name.Contains("Gate", StringComparison.OrdinalIgnoreCase),
            _ => true,
        };
    }

    void RefilterEffectPlugins()
    {
        FilteredEffectPlugins.Clear();
        string needle = effectSearch.Trim();

        foreach (string name in AddablePlugins)
            if ((needle.Length == 0 || name.Contains(needle, StringComparison.OrdinalIgnoreCase)) && MatchesFxCategory(name))
                FilteredEffectPlugins.Add(name);

        OnPropertyChanged(nameof(HasFilteredEffects));
        OnPropertyChanged(nameof(NoFilteredEffects));
    }

    public int AmpCount => Engine.AmpCount;
    public bool CanAddAmp => Engine.AmpCount < EngineService.MaxAmps;

    public string AmpName => Amps.FirstOrDefault()?.Name ?? "No amp";
    public string AmpTitle => Amps.Count == 0 ? "No amp" : string.Join(" + ", Amps.Select(a => a.Name));

    // ---- selected capture / IR names: refreshed per unit, notify only on change ----

    void RefreshAssetNames()
    {
        string oldCapture = SelectedAmpCaptureName;
        string oldIr = SelectedCabIrName;
        foreach (AmpUnitViewModel unit in Amps)
        {
            unit.CaptureName = unit.AmpCard?.CaptureName ?? "";
            unit.IrName = unit.CabCard?.IrName ?? "";
        }

        if (oldCapture != SelectedAmpCaptureName)
        {
            OnPropertyChanged(nameof(SelectedAmpCaptureName));
            OnPropertyChanged(nameof(HasSelectedCapture));
        }
        if (oldIr != SelectedCabIrName)
        {
            OnPropertyChanged(nameof(SelectedCabIrName));
            OnPropertyChanged(nameof(HasSelectedCabIr));
        }

        string nextMic = MicSimCard == null
            ? "Mics off"
            : MicSimCard.Enabled != true ? "Mics bypassed"
            : $"{MicSimCard.MicAType?.SelectedChoice ?? "Mic A"} / {MicSimCard.MicBType?.SelectedChoice ?? "Mic B"}";

        if (nextMic != micSummary)
        {
            micSummary = nextMic;
            OnPropertyChanged(nameof(MicSummary));
        }
    }

    /// <summary>In one line: how the amp lanes are wired right now (single or parallel — amps are fixed in the
    /// middle of the chain and always run in parallel).</summary>
    public string AmpRouting
    {
        get
        {
            int count = AmpCount;

            if (count == 0) return "No amp in this rig — add one to start the chain.";
            if (count == 1) return "Single amp";
            return $"{count} amps in parallel";
        }
    }

    /// <summary>The plugin names the "+" can add (the engine's user-selectable definitions).</summary>
    public IReadOnlyList<string> AddablePlugins { get; private set; } = Array.Empty<string>();

    // Curated FX sections (G6) — derived from the engine's definitions, not a separate plugin list.
    public ObservableCollection<string> DynamicsPlugins { get; } = new();
    public ObservableCollection<string> ModulationPlugins { get; } = new();
    public ObservableCollection<string> TimePlugins { get; } = new();
    public ObservableCollection<string> PostFxPlugins { get; } = new();

    string? selectedAddable;

    public string? SelectedAddable
    {
        get => selectedAddable;
        set
        {
            if (!Set(ref selectedAddable, value) || value == null) return;

            AddEffectToDestination(value);

            // Clear once the combo has finished reporting the pick (it adds the same effect again next time);
            // clearing inside the setter itself can be overwritten by the combo's write-back
            Dispatcher.UIThread.Post(() => Set(ref selectedAddable, null));
        }
    }

    string audioStatus = "";

    public string AudioStatus
    {
        get => audioStatus;
        private set => Set(ref audioStatus, value);
    }

    bool showHelp;

    /// <summary>The shortcut-help / onboarding overlay (A3 / A5).</summary>
    public bool ShowHelp
    {
        get => showHelp;
        set => Set(ref showHelp, value);
    }

    // ---- UI preferences (ui.json) ----

    public UiSettings Ui => UiSettings.Instance;

    public bool SpectrumOn
    {
        get => Ui.SpectrumOn;
        set
        {
            if (Ui.SpectrumOn == value) return;
            Ui.SpectrumOn = value;
            Ui.Save();
            OnPropertyChanged();
        }
    }

    public string SpectrumMode
    {
        get => Ui.SpectrumMode;
        set
        {
            if (Ui.SpectrumMode == value) return;
            Ui.SpectrumMode = value;
            Ui.Save();
            OnPropertyChanged();
        }
    }

    public string Motion
    {
        get => Ui.Motion;
        set
        {
            if (Ui.Motion == value) return;
            Ui.Motion = value;
            Ui.Save();
            OnPropertyChanged();
            OnPropertyChanged(nameof(MotionEnabled));
        }
    }

    public bool MotionEnabled => Ui.MotionEnabled;

    public bool IsCalibrated => Ui.IsCalibrated;
    public string InputModeText => Ui.InputMode;
    public string OversamplingText => Ui.Oversampling == 1 ? "OS off" : $"OS {Ui.Oversampling}×";

    public string TrimLabel => $"Trim {Ui.InputTrim:0.##}×";
    public string InputModeChip => Ui.InputMode == "stereo" ? (Audio.InputChannels == 1 ? "Input 1 only ▾" : "Mix 1+2 ▾") : "Input 1 ▾";
    public string OversamplingChip => Ui.Oversampling <= 1 ? "Oversampling off ▾" : $"Oversampling {Ui.Oversampling}× ▾";

    void SetInputMode(string mode)
    {
        if (mode is not ("mono" or "stereo") || Ui.InputMode == mode) return;

        Ui.InputMode = mode;
        Ui.Save();
        OnPropertyChanged(nameof(InputModeText));
        OnPropertyChanged(nameof(InputModeChip));
        OnPropertyChanged(nameof(IsCalibrated));
    }

    void SetOversampling(int factor)
    {
        if (factor is not (1 or 2 or 4)) return;

        if (Ui.Oversampling != factor)
        {
            Ui.Oversampling = factor;
            Ui.Save();
        }

        if (Audio.Oversampling != factor)
        {
            Audio.SetOversampling(factor);
            Audio.Oversampling = factor;
        }

        OnPropertyChanged(nameof(OversamplingText));
        OnPropertyChanged(nameof(OversamplingChip));
        OnPropertyChanged(nameof(IsCalibrated));
    }

    string lastInputModeChip = "";
    string lastOversamplingChip = "";
    bool lastCalibrated;
    double lastTrim;

    void RefreshUiPrefs()
    {
        if (InputModeChip != lastInputModeChip)
        {
            lastInputModeChip = InputModeChip;
            OnPropertyChanged(nameof(InputModeChip));
            OnPropertyChanged(nameof(InputModeText));
        }

        if (OversamplingChip != lastOversamplingChip)
        {
            lastOversamplingChip = OversamplingChip;
            OnPropertyChanged(nameof(OversamplingChip));
            OnPropertyChanged(nameof(OversamplingText));
        }

        if (Ui.InputTrim != lastTrim)
        {
            lastTrim = Ui.InputTrim;
            OnPropertyChanged(nameof(TrimLabel));
        }
        if (IsCalibrated != lastCalibrated)
        {
            lastCalibrated = IsCalibrated;
            OnPropertyChanged(nameof(IsCalibrated));
        }
    }

    public RelayCommand PositionMicsCommand { get; private set; } = new(() => { });
    public string MicScopeLabel => MicSimCard == null ? "SPEAKER" :
        MicSimCard == sharedMicCard ? "SHARED MICS" : "AMP " + SelectedAmp?.Letter + " MICS";

    // ---- A5: first-run coach-mark tour (re-openable from the ? button / F1 help) ----

    bool showTour;
    int tourStep;

    public bool ShowTour
    {
        get => showTour;
        set => Set(ref showTour, value);
    }

    public int TourStep
    {
        get => tourStep;
        set
        {
            if (Set(ref tourStep, Math.Clamp(value, 0, 4)))
            {
                OnPropertyChanged(nameof(TourTitle));
                OnPropertyChanged(nameof(TourText));
                OnPropertyChanged(nameof(TourCounter));
            }
        }
    }

    public string TourCounter => $"{TourStep + 1} / 5";

    static readonly string[] TourTitles =
    {
        "The signal chain", "Four pages", "Amp, cab & mic", "Presets & snapshots", "Audio settings"
    };

    static readonly string[] TourTexts =
    {
        "Amps stay fixed and run in parallel. Drag a pedal into a row to affect one amp, or before the split or after the mix to affect all amps. Use the sliders to blend the lanes.",
        "AMP · CABINET · EFFECTS · TUNER. Press 1–4 to switch pages. Drag a knob up or down, hold Shift for finer changes or double-click to reset.",
        "One amp is edited at a time. Import a NAM capture or choose a model, then set the cabinet and microphones for that amp. Knobs run from 0 to 10. Double-click to reset.",
        "Press Ctrl+F to search your presets. EDITED means the sound has changes its preset doesn't: PeStal keeps them when you close it, and Save puts them in the preset. Use ⋯ for Save as, Duplicate or Rename. On Amp, use Store to save settings to a slot, then select a filled slot to preview it.",
        "Input mode and oversampling are chips on the performance strip. Ctrl+, opens the audio device settings and input calibration."
    };

    public string TourTitle => TourTitles[TourStep];
    public string TourText => TourTexts[TourStep];

    // ---- commands ----

    void RunCommands()
    {
        SelectTabCommand = new RelayCommand(parameter => SelectTab(parameter as string));

        // Clicking a tile on the signal chain opens the page that edits that block.
        ActivateBlockCommand = new RelayCommand(parameter =>
        {
            if (parameter is not RigChipViewModel chip) return;

            if (chip.IsAmp)
            {
                SelectAmp(chip.Block.AmpSlot);
                SelectTab("amp");
            }
            else if (chip.IsFx)
            {
                PluginCardViewModel? card = FxCards.FirstOrDefault(c => c.Id == chip.Block.FxPluginId);
                if (card != null) SelectedFxCard = card;
                SelectTab("fx");
            }
        });

        bool CanEditPreset() => Engine.CurrentPreset != null && !IsPreviewing;
        SavePresetCommand = new RelayCommand(async () =>
        {
            if (Engine.IsPresetLoading) { SetDropMessage("Wait for the preset to load before saving."); return; }
            if (Engine.CurrentPreset == null) { await SaveCopy("Save preset as"); return; }
            Engine.SaveCurrentPreset();
            SetDropMessage($"Saved “{Engine.CurrentPreset}”.");
        }, () => !IsPreviewing);

        SaveAsPresetCommand = new RelayCommand(async () => await SaveCopy("Save preset as"), () => !IsPreviewing);
        DuplicatePresetCommand = new RelayCommand(async () =>
            await SaveCopy("Duplicate preset", Engine.CurrentPreset + "_copy"), CanEditPreset);

        RenamePresetCommand = new RelayCommand(async () =>
        {
            string? current = Engine.CurrentPreset;
            if (current == null) return;

            string? name = await PresetDialog.AskNameAsync("Rename preset", current);
            if (name == null) return;

            string? renamed = Engine.RenamePreset(current, name, out string? error);

            if (renamed == null)
            {
                await MessageDialog.ShowAsync("Rename preset", error ?? "The preset could not be renamed.");
                return;
            }

            SyncPresetName();
            SetDropMessage($"Renamed preset to “{renamed}”.");
        }, CanEditPreset);

        DeletePresetCommand = new RelayCommand(async () =>
        {
            string? name = Engine.CurrentPreset;
            if (!await MessageDialog.ConfirmAsync("Delete preset?", $"“{name}” will be removed from disk.", "Delete")) return;
            if (Engine.CurrentPreset != name || Engine.IsPresetLoading) return;
            Engine.DeleteCurrentPreset();
            SyncPresetName();
            wasPresetLoading = Engine.IsPresetLoading;
        }, CanEditPreset);

        ShowHelpCommand = new RelayCommand(() =>
        {
            ShowTour = false;
            ShowHelp = true;
        });

        CloseHelpCommand = new RelayCommand(() => ShowHelp = false);

        SetSpectrumModeCommand = new RelayCommand(parameter =>
        {
            if (parameter is string mode)
                SpectrumMode = mode;
        });

        static int SlotOf(object? parameter) => parameter switch
        {
            int i => i,
            string s when int.TryParse(s, out int parsed) => parsed,
            _ => 0,
        };

        StoreSnapshotCommand = new RelayCommand(async p =>
        {
            int slot = SlotOf(p);
            if (Snapshots.HasSlot(slot) && !await MessageDialog.ConfirmAsync(
                "Replace snapshot?", $"Replace the settings in slot {slot} with the current settings?", "Replace")) return;
            Snapshots.Store(slot);
        });
        RecallSnapshotCommand = new RelayCommand(p => Snapshots.Recall(SlotOf(p)));
        PreviewSnapshotCommand = new RelayCommand(p => Snapshots.Preview(SlotOf(p)), p => Snapshots.HasSlot(SlotOf(p)));
        ClearSnapshotCommand = new RelayCommand(p => Snapshots.Clear(SlotOf(p)));
        CancelPreviewCommand = new RelayCommand(Snapshots.CancelPreview);
        SaveAndPlayCommand = new RelayCommand(Snapshots.SaveAndPlay);

        void FinishTour()
        {
            ShowTour = false;
            Ui.TourDone = true;
            Ui.Save();
        }

        NextTourCommand = new RelayCommand(() =>
        {
            if (TourStep >= 4) FinishTour();
            else TourStep++;
        });

        SkipTourCommand = new RelayCommand(FinishTour);

        PrevPresetCommand = new RelayCommand(() => NavigatePreset(-1));
        NextPresetCommand = new RelayCommand(() => NavigatePreset(1));

        OpenAudioSettingsCommand = new RelayCommand(() =>
        {
            _ = new AudioSettingsWindow(Audio).ShowDialog(MessageDialog.MainWindow!);
        });

        OpenBranchCabCommand = new RelayCommand(parameter =>
        {
            if (parameter is not RigChipViewModel { IsAmp: true } chip) return;
            SelectAmp(chip.Block.AmpSlot);
            SelectTab("cab");
        });

        // AMP page lane strips: the "+" on a lane side points the library at that destination and opens it
        AddLaneFxCommand = new RelayCommand(parameter =>
        {
            if (parameter is not string key) return;
            if (!FxDestinations.Any(d => d.Key == key)) return;

            SetFxDestination(key);
            EffectSearch = "";
            FxCategory = "All";
            SelectTab("fx");
        });

        TripleAmpCommand = new RelayCommand(() =>
        {
            if (!CanMakeTriple) return;
            Engine.TripleAmp();
            SelectTab("amp");
        });

        AddAmpCommand = new RelayCommand(() =>
        {
            int before = Engine.AmpCount;

            Engine.AddAmp();

            if (Engine.AmpCount > before) SelectAmp(Engine.AmpCount); // edit the amp that was just added
        });

        SelectAmpCommand = new RelayCommand(parameter =>
        {
            if (int.TryParse(parameter?.ToString(), out int slot))
                SelectAmp(slot);
        });

        SetInputModeCommand = new RelayCommand(parameter =>
        {
            if (parameter is string mode)
                SetInputMode(mode);
        });

        SetOversamplingCommand = new RelayCommand(parameter =>
        {
            if (int.TryParse(parameter?.ToString(), out int factor))
                SetOversampling(factor);
        });

        SetFxCategoryCommand = new RelayCommand(parameter =>
        {
            if (parameter is string category)
                FxCategory = category;
        });

        // Effects move with ‹ › inside their own zone; amps are fixed in the middle of the chain and never move
        MoveBlockLeftCommand = new RelayCommand(parameter =>
        {
            if (parameter is RigChipViewModel chip) MoveChip(chip, -1);
        });

        MoveBlockRightCommand = new RelayCommand(parameter =>
        {
            if (parameter is RigChipViewModel chip) MoveChip(chip, 1);
        });

        RemoveBlockCommand = new RelayCommand(parameter =>
        {
            if (parameter is not RigChipViewModel chip) return;

            if (chip.IsFx && chip.Block.FxPluginId != null)
                Engine.RemoveFx(chip.Block.FxPluginId); // searches shared chains, lanes and the lane mic slot
            else if (chip.IsAmp && chip.CanRemove)
            {
                // Slots are renumbered when an earlier lane is removed. Follow the same hardware.
                int removed = chip.Block.AmpSlot;
                int active = SelectedAmpSlot;
                FxTarget? destination = DestinationTarget(fxDestinationKey, 0);
                int before = AmpCount;
                Engine.RemoveAmp(chip.Block);
                if (AmpCount == before) return;
                if (active > removed) SelectAmp(active - 1);
                if (destination is { IsLane: true } lane && lane.Slot >= removed)
                    SetFxDestination(lane.Slot == removed ? "shared-post" :
                        $"lane-{lane.Slot - 1}-{(lane.IsPost ? "post" : "pre")}");
            }
        });

        RemoveFxCardCommand = new RelayCommand(parameter =>
        {
            if (parameter is PluginCardViewModel card)
                Engine.RemoveFx(card.Id);
        });

        // G6: the mic simulator belongs to a lane — "Add microphones" puts a MicSim in the selected amp's lane
        // (after its cabinet), so each amp can be mic'd on its own. With no amp in the rig it stays a shared block.
        PositionMicsCommand = new RelayCommand(side =>
        {
            if (side is "center" or "edge") PositionMics((string)side == "center" ? 0.15 : 0.85);
        });

        AddMicSimCommand = new RelayCommand(() =>
        {
            if (Engine.AmpCount > 0)
            {
                if (Engine.CanAddAmpMic(SelectedAmpSlot)) Engine.AddAmpMic(SelectedAmpSlot);
            }
            else
            {
                Engine.AddFx("MicSim");
            }

            Refresh();
        });

        RemoveMicSimCommand = new RelayCommand(() =>
        {
            if (MicSimCard != null) Engine.RemoveFx(MicSimCard.Id);
        });

        AddFxByNameCommand = new RelayCommand(parameter =>
        {
            if (parameter is not string name) return;

            string? id = AddEffectToDestination(name);
            if (id == null)
            {
                SetDropMessage(Engine.IsPresetLoading ? "Wait for the preset to finish loading." :
                    DestinationTarget(fxDestinationKey, 0) is { IsLane: true } lane &&
                    !Engine.CanAddLaneFx(lane.Slot, lane.IsPost)
                        ? "This lane is full. Choose another destination or remove a pedal."
                        : "Could not add that effect.");
                return;
            }
            SelectFxCard(id);
        });

        OpenCaptureLibraryCommand = new RelayCommand(() =>
        {
            _ = new CaptureLibraryWindow(this).ShowDialog(MessageDialog.MainWindow!);
        });

        OpenMidiMapCommand = new RelayCommand(() =>
        {
            _ = new MidiMapWindow(this).ShowDialog(MessageDialog.MainWindow!);
        });

        // Gates are ordinary shared blocks — these commands just place them at the classic positions.
        AddInputGateCommand = new RelayCommand(() =>
        {
            string? id = Engine.AddFxAt("SimpleGate", 0);
            Refresh();
            SelectFxCard(id);
        });

        AddPostGateCommand = new RelayCommand(() =>
        {
            string? id = Engine.AddFxAt("NoiseGate", Engine.Blocks.Count);
            Refresh();
            SelectFxCard(id);
        });

        RescanFilesCommand = new RelayCommand(() =>
        {
            foreach (PluginCardViewModel card in AllCards())
                card.RescanFiles();
            SetDropMessage("Refreshed models and cabinet responses.");
        });
    }

    void NavigatePreset(int delta)
    {
        IList<string> presets = Engine.Presets;

        if (presets.Count == 0) return;

        int index = SelectedPreset != null ? presets.IndexOf(SelectedPreset) : -1;

        if (index < 0)
            index = delta > 0 ? 0 : presets.Count - 1;
        else
            index = (index + delta + presets.Count) % presets.Count;

        _ = SwitchPreset(presets[index]);
    }

    public IEnumerable<PluginCardViewModel> GetAllCards() => AllCards();

    IEnumerable<PluginCardViewModel> AllCards()
    {
        foreach (AmpUnitViewModel unit in Amps)
        {
            if (unit.AmpCard != null) yield return unit.AmpCard;
            if (unit.ToneCard != null) yield return unit.ToneCard;
            if (unit.CabCard != null) yield return unit.CabCard;
        }

        // Every effect card — shared chains, lane PRE/POST pedals and the mic simulators (shared or lane)
        foreach (PluginCardViewModel card in FxCards)
            yield return card;
    }

    /// <summary>Moves a chip by <paramref name="delta"/> inside its own zone. Amps are fixed and ignore it.</summary>
    void MoveChip(RigChipViewModel chip, int delta)
    {
        if (chip.IsAmp) return;

        if (chip.IsLaneFx)
            Engine.MoveLaneFx(chip.LaneSlot, chip.Stage == RigChipStage.LanePost, chip.LaneIndex, delta);
        else
            Engine.MoveBlock(Engine.IndexOfBlock(chip.Block), delta);
    }

    // ---- rebuilding and refreshing ----

    void RebuildRig()
    {
        // These are the engine's pinned input and master gain stages, outside the movable rig.
        InputLevel = EndpointLevel("MasterIn", "Input", "Gain");
        OutputLevel = EndpointLevel("MasterOut", "Master", "Volume");
        InputMeter = EndpointLevel("MasterIn", "Input", "Level");
        OutputMeter = EndpointLevel("MasterOut", "Master", "Level");
        OnPropertyChanged(nameof(InputMeter));
        OnPropertyChanged(nameof(OutputMeter));
        OnPropertyChanged(nameof(InputLevel));
        OnPropertyChanged(nameof(OutputLevel));
        OnPropertyChanged(nameof(HasInputLevel));
        OnPropertyChanged(nameof(HasOutputLevel));
        string? priorFxId = selectedFxCard?.Id;

        RigChips.Clear();
        PreChips.Clear();
        AmpChips.Clear();
        PostChips.Clear();
        FxCards.Clear();
        GateCards.Clear();
        PedalCards.Clear();
        MicSimCard = null;

        // The backbone is always [shared PRE…, amps…, shared POST…]: amps are fixed in the middle
        List<RigBlock> preBlocks = new();
        List<RigBlock> ampBlocks = new();
        List<RigBlock> postBlocks = new();

        foreach (RigBlock block in Engine.Blocks)
        {
            if (block.Kind == RigBlockKind.Amp) ampBlocks.Add(block);
            else if (ampBlocks.Count == 0) preBlocks.Add(block);
            else postBlocks.Add(block);
        }

        ampBlocks = ampBlocks.OrderBy(b => b.AmpSlot).ToList();

        int chipIndex = 0;
        sharedMicCard = null;

        RigChipViewModel AddChip(RigBlock block, int laneSlot, RigChipStage stage, int laneIndex, int zoneSize)
        {
            RigChipViewModel chip = new(block, this, chipIndex++)
            {
                LaneSlot = laneSlot,
                Stage = stage,
                LaneIndex = laneIndex,
                ZoneSize = zoneSize
            };
            RigChips.Add(chip);
            return chip;
        }

        PluginCardViewModel? AddFxCard(string? pluginId)
        {
            if (pluginId == null) return null;

            IAudioPlugin? plugin = Engine.Client.PluginFactory.GetPlugin(pluginId);
            if (plugin == null) return null;

            PluginCardViewModel card = new(plugin, Engine, plugin.Name == "MicSim" ? "MicSim" : "Fx");
            FxCards.Add(card);

            // Gates have their own section on the FX tab; they keep their chip and card otherwise.
            if (plugin.Category == "Gate")
                GateCards.Add(card);
            else
                PedalCards.Add(card);

            return card;
        }

        // Shared input effects: feed every lane
        for (int i = 0; i < preBlocks.Count; i++)
        {
            RigChipViewModel chip = AddChip(preBlocks[i], 0, RigChipStage.SharedPre, i, preBlocks.Count);
            PreChips.Add(chip);
            if (AddFxCard(preBlocks[i].FxPluginId) is { } card && card.Role == "MicSim") sharedMicCard = card;
        }

        // Amp lanes: PRE pedals, the amp, POST pedals — one row per lane in the strip
        foreach (RigBlock amp in ampBlocks)
        {
            for (int i = 0; i < amp.PreFx.Count; i++)
            {
                RigChipViewModel chip = AddChip(RigBlock.Fx(amp.PreFx[i]), amp.AmpSlot, RigChipStage.LanePre, i, amp.PreFx.Count);
                AddFxCard(amp.PreFx[i]);
            }

            RigChipViewModel ampChip = AddChip(amp, amp.AmpSlot, RigChipStage.Amp, 0, 1);
            AmpChips.Add(ampChip);

            for (int i = 0; i < amp.PostFx.Count; i++)
            {
                RigChipViewModel chip = AddChip(RigBlock.Fx(amp.PostFx[i]), amp.AmpSlot, RigChipStage.LanePost, i, amp.PostFx.Count);
                AddFxCard(amp.PostFx[i]);
            }
        }

        // Shared output effects: process the summed mix
        for (int i = 0; i < postBlocks.Count; i++)
        {
            RigChipViewModel chip = AddChip(postBlocks[i], 0, RigChipStage.SharedPost, i, postBlocks.Count);
            PostChips.Add(chip);
            if (AddFxCard(postBlocks[i].FxPluginId) is { } card && card.Role == "MicSim") sharedMicCard = card;
        }

        // Collapsed summary: shared effects and the amp group (AMP A ∥ AMP B ∥ AMP C)
        List<string> parts = new();

        foreach (RigChipViewModel chip in PreChips) parts.Add(chip.Title);
        if (AmpChips.Count > 0) parts.Add(string.Join(" ∥ ", AmpChips.Select(c => c.Title)));
        foreach (RigChipViewModel chip in PostChips) parts.Add(chip.Title);

        string summary = parts.Count == 0 ? "IN → OUT" : "IN → " + string.Join(" → ", parts) + " → OUT";

        if (summary != chainSummary)
        {
            chainSummary = summary;
            OnPropertyChanged(nameof(ChainSummary));
        }

        // Amps are fixed in one parallel group: two or more lanes always read as "parallel"
        string pairLabel = Engine.AmpCount < 2 ? "" : "parallel";

        if (pairLabel != ampPairLabel)
        {
            ampPairLabel = pairLabel;
            OnPropertyChanged(nameof(AmpPairLabel));
        }

        // One unit per amp lane, in rig order (slots A, B, C, D), with its own PRE/POST pedals and mic
        Amps.Clear();

        PluginCardViewModel? CardOf(string id) => FxCards.FirstOrDefault(c => c.Id == id);

        foreach (RigBlock amp in ampBlocks)
        {
            List<PluginCardViewModel> pre = new();
            foreach (string id in amp.PreFx) if (CardOf(id) is { } card) pre.Add(card);

            List<PluginCardViewModel> post = new();
            foreach (string id in amp.PostFx) if (CardOf(id) is { } card) post.Add(card);

            PluginCardViewModel? micCard = amp.AmpMicId != null ? AddFxCard(amp.AmpMicId) : null;

            Amps.Add(new AmpUnitViewModel(
                amp.AmpSlot,
                PluginCard(amp.AmpNamId, "Amp"),
                PluginCard(amp.AmpEqId, "Tonestack"),
                PluginCard(amp.AmpCabId, "Cabinet"),
                LevelParam(amp.AmpLevelId),
                pre,
                post,
                micCard));
        }

        foreach (var chip in RigChips.Where(c => c.IsAmp))
            chip.AttachUnit(Amps.FirstOrDefault(a => a.Slot == chip.Block.AmpSlot));

        OnPropertyChanged(nameof(CanMakeTriple));

        // Keep the selected amp valid (after removing the last amp, fall back to the previous one).
        if (selectedAmpSlot > Amps.Count) selectedAmpSlot = Math.Max(1, Amps.Count);
        if (selectedAmpSlot < 1) selectedAmpSlot = 1;

        RefreshLevelLabels();

        // The CAB page edits the selected amp's mic when it has one; otherwise the shared MicSim block
        MicSimCard = SelectedAmp?.MicCard ?? sharedMicCard;

        // Keep the same effect inspected across chain reorders; otherwise inspect the first available effect.
        // A lane microphone has no movable block. Only its Cabinet page can edit it.
        var visibleIds = RigChips.Where(c => c.IsFx).Select(c => c.Block.FxPluginId).ToHashSet();
        var effects = FxCards.Where(c => visibleIds.Contains(c.Id));
        PluginCardViewModel? nextFx = effects.FirstOrDefault(c => c.Id == priorFxId) ?? effects.FirstOrDefault();
        if (selectedFxCard != nextFx)
        {
            selectedFxCard = nextFx;
            OnPropertyChanged(nameof(SelectedFxCard));
            OnPropertyChanged(nameof(HasSelectedFx));
            OnPropertyChanged(nameof(SelectedEffectBlock));
            OnPropertyChanged(nameof(EffectPosition));
            OnPropertyChanged(nameof(EffectLocation));
            OnPropertyChanged(nameof(NoSelectedFx));
        }

        RebuildFxDestinations();

        OnPropertyChanged(nameof(MicSimCard));
        OnPropertyChanged(nameof(MicScopeLabel));
        OnPropertyChanged(nameof(HasMicSim));
        OnPropertyChanged(nameof(HasGates));
        OnPropertyChanged(nameof(NoGates));
        OnPropertyChanged(nameof(NoPedal));
        OnPropertyChanged(nameof(Amps));
        OnPropertyChanged(nameof(HasAnyAmp));
        OnPropertyChanged(nameof(HasMultipleAmps));
        OnPropertyChanged(nameof(AmpCount));
        OnPropertyChanged(nameof(CanAddAmp));
        OnPropertyChanged(nameof(AmpName));
        OnPropertyChanged(nameof(AmpTitle));
        OnPropertyChanged(nameof(AmpRouting));

        NotifySelectedAmp();
        RefreshAssetNames();
        RebuildAddables();
        RefreshChainSelection();
    }

    // G7: utilities that are not offered as library effects — their own UI (MicSim on the CAB page) or internal
    // amp-unit pieces (Cabinet, Level, AmpTone). VstHost stays out until a VST editor exists.
    static readonly string[] UtilityPluginNames = { "Cabinet", "Level", "AmpTone", "MicSim", "VstHost" };

    /// <summary>
    /// Reads the pickable effect names once (the engine's definitions are fixed after start; the version changes if
    /// they are ever read again). Only notifies when the list really changed: replacing the combo's ItemsSource on
    /// every chain change would desync it from <see cref="SelectedAddable"/>.
    /// </summary>
    void RebuildAddables()
    {
        int version = Engine.Client.PluginDefinitionsVersion;

        if (version == lastDefinitionsVersion && AddablePlugins.Count > 0) return;

        lastDefinitionsVersion = version;

        // G7: utilities that have their own UI or are internal pieces stay out of the effect library
        List<string> names = Engine.UserSelectablePlugins
            .Where(p => p.IsUserSelectable)
            .Select(p => p.Name)
            .Where(n => !UtilityPluginNames.Contains(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n)
            .ToList();

        if (names.SequenceEqual(AddablePlugins)) return;

        AddablePlugins = names;
        OnPropertyChanged(nameof(AddablePlugins));
        RebuildPluginCatalogs();
    }

    void RebuildPluginCatalogs()
    {
        string[] Dynamics = { "Compressor", "NoiseGate", "SimpleGate", "MultiGate", "Level" };
        string[] Modulation = { "Chorus", "Flanger", "Phaser", "Tremolo", "Vibrato", "AutoWah", "Wah", "Octave" };
        string[] Time = { "Delay", "Reverb", "Plate", "ConvoReverb", "Shimmer", "Spring" };
        string[] PostFx = { "Boost", "Screamer", "Fuzz", "Distortion", "EQ-7", "BEQ-7", "HighLow" };

        void Fill(ObservableCollection<string> target, string[] names)
        {
            target.Clear();

            foreach (string name in names)
                if (AddablePlugins.Contains(name, StringComparer.Ordinal))
                    target.Add(name);
        }

        Fill(DynamicsPlugins, Dynamics);
        Fill(ModulationPlugins, Modulation);
        Fill(TimePlugins, Time);
        Fill(PostFxPlugins, PostFx);
        RefilterEffectPlugins();
    }

    /// <summary>A card for a plugin instance by id (the engine's live wrapper), or null when there is none.</summary>
    PluginCardViewModel? PluginCard(string? pluginId, string role)
    {
        if (pluginId == null) return null;

        IAudioPlugin? plugin = Engine.Client.PluginFactory.GetPlugin(pluginId);

        return plugin == null ? null : new PluginCardViewModel(plugin, Engine, role);
    }

    void PositionMics(double position)
    {
        PluginCardViewModel? card = MicSimCard;

        if (card == null) return;

        foreach (ParameterViewModel parameter in card.BasicParameters.Concat(card.AdvancedParameters))
        {
            if (parameter.Name is "Mic A Position" or "Mic B Position")
            {
                parameter.NormalizedValue = position;
                parameter.RefreshValue();
            }
        }
    }

    /// <summary>Sets an amp's NAM capture by file path (My Amps library / drag-and-drop).</summary>
    public bool ApplyCapture(string path, int slot)
    {
        PluginCardViewModel? card = Amps.FirstOrDefault(a => a.Slot == slot)?.AmpCard;
        if (card == null || !SelectFile(card, "Model", path)) return false;
        foreach (var other in Amps.Where(a => a.Slot != slot)) other.AmpCard?.RefreshChoices();
        RefreshAssetNames();
        return true;
    }

    /// <summary>Sets an amp's cabinet IR by file path (drag-and-drop).</summary>
    public bool ApplyIr(string path, int slot)
    {
        PluginCardViewModel? card = Amps.FirstOrDefault(a => a.Slot == slot)?.CabCard;
        if (card == null || !SelectFile(card, "Impulse", path)) return false;
        foreach (var other in Amps.Where(a => a.Slot != slot)) other.CabCard?.RefreshChoices();
        RefreshAssetNames();
        return true;
    }

    /// <summary>
    /// Imports a WAV as a convolution reverb impulse response and selects it on the ConvoReverb card (B2):
    /// the file is copied into the engine's Reverb folder, the folder is rescanned and the card's Impulse
    /// choice shows it. Returns false when the rig has no ConvoReverb or the file can't be selected.
    /// </summary>
    public bool ImportReverbIr(string path)
    {
        PluginCardViewModel? card = SelectedFxCard?.Name == "ConvoReverb"
            ? SelectedFxCard
            : FxCards.FirstOrDefault(c => c.Name == "ConvoReverb");

        if (card == null) return false;

        string imported = AssetImport.ImportReverbIr(Engine, path);
        if (!SelectFile(card, "Impulse", imported)) return false;

        Refresh();
        SetDropMessage($"Loaded reverb IR {Path.GetFileNameWithoutExtension(imported)} on ConvoReverb.");
        return true;
    }

    /// <summary>
    /// Selects a file parameter by the name the engine lists it under (filename without extension).
    /// The choice lists are rebuilt after a rescan, so indices from before an import are not reused.
    /// </summary>
    static bool SelectFile(PluginCardViewModel card, string parameterName, string path)
    {
        if (string.IsNullOrEmpty(path)) return false;

        ParameterViewModel? parameter = card.BasicParameters.Concat(card.AdvancedParameters)
            .FirstOrDefault(p => p.ParameterType == EParameterType.File && p.Name == parameterName);

        if (parameter == null) return false;

        parameter.Parameter.UpdateEnumValues();
        string[] values = parameter.Parameter.EnumValues ?? Array.Empty<string>();
        string stem = Path.GetFileNameWithoutExtension(path);

        int index = Array.FindIndex(values, v => string.Equals(v, path, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
            index = Array.FindIndex(values, v => string.Equals(v, stem, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return false;

        parameter.RefreshChoices();
        parameter.Parameter.Value = index;
        // The rescan changed the engine's choice list: rebuild the VM's cached list before reading the
        // selected name, otherwise the combo and the capture/IR tag keep showing the previous file.
        parameter.RefreshValue();
        return (int)parameter.Parameter.Value == index;
    }

    /// <summary>An amp's blend knob: the Level plugin's "Volume".</summary>
    ParameterViewModel? LevelParam(string? pluginId)
    {
        PluginParameter? parameter = pluginId == null
            ? null
            : Engine.Client.PluginFactory.GetPlugin(pluginId)?.GetParameter("Volume");

        if (parameter == null) return null;

        ParameterViewModel viewModel = new(parameter);
        viewModel.Refresh();
        return viewModel;
    }

    ParameterViewModel? EndpointLevel(string chain, string pluginId, string parameterName)
    {
        Engine.GetChain(chain);
        var parameter = Engine.Client.PluginFactory.GetPlugin(pluginId)?.GetParameter(parameterName);
        if (parameter == null) return null;
        var viewModel = new ParameterViewModel(parameter);
        viewModel.Refresh();
        return viewModel;
    }

    void ReportMissing(IReadOnlyList<string> missing)
    {
        if (missing.Count > 0)
            SetDropMessage($"Not in your library: {string.Join(", ", missing)}. " +
                (Amps.Any(a => string.IsNullOrEmpty(a.AmpCard?.CaptureName)) ? "An amp without a capture passes the clean guitar." : "Import it to get this sound back."));
    }

    /// <summary>The window is closing: the rig is written down as it is, a snapshot preview undone first.</summary>
    public void SaveSession()
    {
        Snapshots.CancelPreview();
        Engine.Session.Page = activeTab;
        Engine.Session.Save();
    }

    void Refresh()
    {
        InputLevel?.RefreshValue();
        OutputLevel?.RefreshValue();
        // The engine's plugin definitions can arrive after start: refresh the "+" list when they do
        if (Engine.Client.PluginDefinitionsVersion != lastDefinitionsVersion)
            RebuildAddables();

        // A preset finished loading: adopt its graph (and migrate a legacy one), then rebuild
        bool loading = Engine.IsPresetLoading;

        if (wasPresetLoading && !loading)
        {
            SyncPresetName();

            Engine.SyncFromEngine();
            RebuildRig();

            Engine.Session.Settle();

            // The preset replayed the tuner's Enabled flag; a loaded preset must not override the tab.
            Tuner.Reassert();

            if (Engine.CurrentPreset is { } loaded) ReportMissing(Engine.MissingFiles(loaded));
        }

        wasPresetLoading = loading;

        // A snapshot preview is not the player's rig yet
        if (!IsPreviewing)
        {
            Engine.Session.Page = activeTab;
            Engine.Session.Update();
            HasChanges = Engine.Session.HasChanges;
        }

        foreach (PluginCardViewModel? card in AllCards())
            card?.RefreshValues();

        foreach (RigChipViewModel chip in RigChips) chip.RefreshBypass();
        foreach (AmpUnitViewModel unit in Amps)
            unit.Level?.RefreshValue();

        RefreshAssetNames();

        // The FX drop hint depends on the selected effect too, which can change without a drag event
        bool reverbHint = ShowReverbDropHint;

        if (reverbHint != lastReverbHint)
        {
            lastReverbHint = reverbHint;
            OnPropertyChanged(nameof(ShowReverbDropHint));
        }

        RefreshUiPrefs();
        RememberLevels();

        if (dropMessage.Length > 0 && DateTime.UtcNow >= dropMessageUntil)
        {
            dropMessage = "";
            OnPropertyChanged(nameof(DropMessage));
        }

        AudioStatus = Audio.DescribeState();
    }
}
