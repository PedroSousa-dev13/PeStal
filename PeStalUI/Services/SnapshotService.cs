using System.IO;
using System.Text.Json;
using PeStalUI.ViewModels;

namespace PeStalUI.Services;

/// <summary>
/// Five rig snapshots, one per slot, persisted outside preset files. Preview applies a snapshot
/// in memory; Save & Play is the only path that writes the live rig into the current preset.
/// </summary>
public class SnapshotService
{
    const int SlotCount = 5;
    static string StoreFile => Path.Combine(AudioService.SettingsFolder, "snapshots.json");

    readonly MainViewModel main;
    readonly RigSnapshot?[] slots = new RigSnapshot?[SlotCount];
    RigSnapshot? previewBackup;
    int activeSlot;

    public SnapshotService(MainViewModel main)
    {
        this.main = main;
        Load();
    }

    public int ActiveSlot => activeSlot;
    public bool IsPreviewing => previewBackup != null;
    public string PreviewText => IsPreviewing ? $"Previewing snapshot {activeSlot} — nothing has been saved." : "";
    public bool HasSlot(int slot) => slot is >= 1 and <= SlotCount && slots[slot - 1] != null;
    public bool HasAnySnapshot => slots.Any(s => s != null);

    public void Store(int slot, bool includeEffects = true)
    {
        if (slot is < 1 or > SlotCount) return;

        slots[slot - 1] = RigSnapshotService.Capture(main, includeEffects);
        activeSlot = slot;
        if (Save()) main.SetDropMessage($"Stored settings in snapshot {slot}.");
        Notify();
    }

    public void Recall(int slot)
    {
        if (slot is < 1 or > SlotCount || slots[slot - 1] is not { } snapshot) return;

        RigSnapshotService.Apply(snapshot, main);
        activeSlot = slot;
        Notify();
    }

    public void Clear(int slot)
    {
        if (slot is < 1 or > SlotCount) return;

        slots[slot - 1] = null;
        Save();
        Notify();
    }

    public void Preview(int slot)
    {
        if (slot is < 1 or > SlotCount || slots[slot - 1] is not { } snapshot) return;

        if (!IsPreviewing)
            previewBackup = RigSnapshotService.Capture(main);

        RigSnapshotService.Apply(snapshot, main);
        activeSlot = slot;
        Notify();
    }

    public void CancelPreview()
    {
        if (previewBackup == null) return;

        RigSnapshotService.Apply(previewBackup, main, restoreTempo: true);
        previewBackup = null;
        Notify();
    }

    public void SaveAndPlay()
    {
        if (!IsPreviewing) return;

        previewBackup = null;
        main.SaveCurrentPreset();
        Notify();
    }

    void Notify()
    {
        main.PreviewSnapshotCommand.Refresh();
        main.SavePresetCommand.Refresh();
        main.SaveAsPresetCommand.Refresh();
        main.RenamePresetCommand.Refresh();
        main.DeletePresetCommand.Refresh();
        main.DuplicatePresetCommand.Refresh();
        main.OnUiPropertyChanged("ActiveSnapshotSlot");
        main.OnUiPropertyChanged("IsPreviewing");
        main.OnUiPropertyChanged("PreviewText");
        main.OnUiPropertyChanged("HasSnapshots");
    }

    void Load()
    {
        try
        {
            if (!File.Exists(StoreFile)) return;

            Dto? dto = JsonSerializer.Deserialize<Dto>(File.ReadAllText(StoreFile));

            if (dto?.Slots == null) return;

            for (int i = 0; i < Math.Min(SlotCount, dto.Slots.Count); i++)
                slots[i] = dto.Slots[i];
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Snapshots load: " + e.Message);
        }
    }

    bool Save()
    {
        try
        {
            Directory.CreateDirectory(AudioService.SettingsFolder);
            File.WriteAllText(StoreFile, JsonSerializer.Serialize(new Dto { Slots = slots.ToList() }));
            return true;
        }
        catch (Exception e)
        {
            main.SetDropMessage("Could not save snapshots to disk. " + e.Message);
            return false;
        }
    }

    class Dto
    {
        public List<RigSnapshot?> Slots { get; set; } = new();
    }
}