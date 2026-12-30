using PeStalUI.ViewModels;
using Stompbox;

namespace PeStalUI.Services;

/// <summary>
/// A lightweight in-memory snapshot of the live rig. Used by the five-slot
/// recall. It never writes a preset file; Save & Play is the explicit commit path.
/// </summary>
public sealed class RigSnapshot
{
    public sealed class Entry
    {
        public string PluginId { get; init; } = "";
        public string ParameterName { get; init; } = "";
        public float Value { get; init; }

        /// <summary>File parameters: the capture or IR by name ("" for none). Its position in the list moves when
        /// files are added or removed; snapshots from before 0.8 only have the position.</summary>
        public string? File { get; init; }

        /// <summary>The part of the tempo the parameter follows, in beats. 0 when it runs free.</summary>
        public int SyncBeats { get; init; }
        public int SyncPer { get; init; }
    }

    public sealed class CardEntry
    {
        public string PluginId { get; init; } = "";
        public bool? Enabled { get; init; }
    }

    public DateTime CapturedAt { get; init; } = DateTime.Now;

    /// <summary>In BPM. Snapshots from before 0.8 have none.</summary>
    public double? Tempo { get; init; }
    public List<Entry> Parameters { get; init; } = new();
    public List<CardEntry> Cards { get; init; } = new();
}

public static class RigSnapshotService
{
    public static RigSnapshot Capture(MainViewModel vm, bool includeEffects = true)
    {
        RigSnapshot snapshot = new() { Tempo = vm.Engine.Client.BPM };

        foreach (PluginCardViewModel card in vm.GetAllCards())
        {
            if (!includeEffects && card.Role == "Fx") continue;

            snapshot.Cards.Add(new RigSnapshot.CardEntry { PluginId = card.Id, Enabled = card.Plugin.Enabled });

            foreach (ParameterViewModel parameter in card.BasicParameters.Concat(card.AdvancedParameters))
                if (!parameter.IsOutput)
                    snapshot.Parameters.Add(new RigSnapshot.Entry
                    {
                        PluginId = card.Id,
                        ParameterName = parameter.Name,
                        Value = parameter.Parameter.Value,
                        File = parameter.ParameterType == EParameterType.File ? parameter.SelectedChoice ?? "" : null,
                        SyncBeats = parameter.IsSynced ? parameter.Parameter.HostBPMSyncNumerator : 0,
                        SyncPer = parameter.IsSynced ? parameter.Parameter.HostBPMSyncDenominator : 0,
                    });
        }

        foreach (AmpUnitViewModel unit in vm.Amps)
        {
            if (unit.Level == null) continue;

            snapshot.Parameters.Add(new RigSnapshot.Entry
            {
                PluginId = "Level#" + unit.Slot,
                ParameterName = unit.Level.Name,
                Value = unit.Level.Parameter.Value,
            });
        }

        return snapshot;
    }

    /// <summary>Like a preset, a snapshot brings its tempo only when something in it follows the tempo.
    /// <paramref name="restoreTempo"/> brings it back in any case, to undo a preview.</summary>
    public static void Apply(RigSnapshot snapshot, MainViewModel vm, bool restoreTempo = false)
    {
        if (snapshot.Tempo is > 0 and var tempo && (restoreTempo || snapshot.Parameters.Any(p => p.SyncBeats > 0 && p.SyncPer > 0)))
            vm.Engine.Client.BPM = (float)tempo;

        Dictionary<string, PluginCardViewModel> cards = vm.GetAllCards()
            .GroupBy(c => c.Id)
            .ToDictionary(g => g.Key, g => g.First());

        foreach (RigSnapshot.CardEntry entry in snapshot.Cards)
            if (cards.TryGetValue(entry.PluginId, out PluginCardViewModel? card) && entry.Enabled.HasValue)
                card.Enabled = entry.Enabled.Value;

        foreach (RigSnapshot.Entry entry in snapshot.Parameters)
        {
            if (entry.PluginId.StartsWith("Level#", StringComparison.Ordinal))
            {
                int slot = int.TryParse(entry.PluginId.AsSpan(6), out int parsed) ? parsed : 0;
                ParameterViewModel? level = vm.Amps.FirstOrDefault(a => a.Slot == slot)?.Level;

                if (level != null)
                {
                    level.Parameter.Value = entry.Value;
                    level.RefreshValue();
                }

                continue;
            }

            if (!cards.TryGetValue(entry.PluginId, out PluginCardViewModel? card)) continue;

            ParameterViewModel? parameter = card.BasicParameters.Concat(card.AdvancedParameters)
                .FirstOrDefault(p => p.Name == entry.ParameterName);

            if (parameter == null) continue;

            if (parameter.CanSync) parameter.Follow(entry.SyncBeats, entry.SyncPer);

            if (parameter.IsSynced)
                continue; // Its value comes from the tempo

            if (string.IsNullOrEmpty(entry.File))
                parameter.Parameter.Value = entry.File == null ? entry.Value : parameter.Parameter.MinValue;
            else if (parameter.ChoiceValues.Contains(entry.File))
                parameter.SelectedChoice = entry.File;
            else
                vm.SetDropMessage($"Not in your library: {entry.File}. The snapshot kept the current one.");

            parameter.RefreshValue();
        }
    }
}