using Avalonia.Controls;
using PeStalUI.ViewModels;

namespace PeStalUI.Views;

public partial class MidiMapWindow : Window
{
    class ParameterItem
    {
        public string Display { get; init; } = "";
        public string PluginId { get; init; } = "";
        public string ParameterName { get; init; } = "";
    }

    readonly MainViewModel main;

    public MidiMapWindow(MainViewModel main)
    {
        this.main = main;
        InitializeComponent();

        var blocks = main.GetAllCards()
            .Select(card => (Label: card.PedalTitle == card.Id ? card.Id : $"{card.PedalTitle} · {card.Id}", card.Id, Items: card.BasicParameters
                .Concat(card.AdvancedParameters)
                .Where(parameter => !parameter.IsOutput)
                .Select(parameter => new ParameterItem { Display = parameter.PanelLabel, PluginId = card.Id, ParameterName = parameter.Name })
                .ToArray()))
            .Where(block => block.Items.Length > 0)
            .ToArray();

        BlockBox.ItemsSource = blocks.Select(block => block.Label).ToArray();
        BlockBox.SelectionChanged += (_, _) =>
            ParameterList.ItemsSource = BlockBox.SelectedIndex >= 0 ? blocks[BlockBox.SelectedIndex].Items : null;

        // The effect being edited is the likely one
        string? open = main.IsFxTab ? main.SelectedFxCard?.Id : main.SelectedAmpCard?.Id;
        BlockBox.SelectedIndex = blocks.Length == 0 ? -1 : Math.Max(0, Array.FindIndex(blocks, block => block.Id == open));

        MapButton.IsEnabled = false;
        ParameterList.SelectionChanged += (_, _) => MapButton.IsEnabled = ParameterList.SelectedItem != null;
        MapButton.Click += (_, _) =>
        {
            if (ParameterList.SelectedItem is not ParameterItem item) return;

            int cc = (int)(CcBox.Value ?? 0);
            main.MapMidiController(cc, item.PluginId, item.ParameterName);
            Title = "MIDI map — mapped CC " + cc;
        };

        ClearButton.Click += async (_, _) =>
        {
            if (!await MessageDialog.ConfirmAsync("Clear MIDI mappings?", "Remove all controller assignments from this rig?", "Clear all", this)) return;
            main.ClearMidiMap();
            Title = "MIDI map — cleared";
        };
    }
}