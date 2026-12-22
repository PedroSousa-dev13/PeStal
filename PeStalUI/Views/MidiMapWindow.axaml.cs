using Avalonia.Controls;
using PeStalUI.ViewModels;

namespace PeStalUI.Views;

public partial class MidiMapWindow : Window
{
    class ParameterItem
    {
        public string Display { get; init; } = "";
        public string Detail { get; init; } = "";
        public string PluginId { get; init; } = "";
        public string ParameterName { get; init; } = "";
    }

    readonly MainViewModel main;

    public MidiMapWindow(MainViewModel main)
    {
        this.main = main;
        InitializeComponent();

        var items = new List<ParameterItem>();

        foreach (PluginCardViewModel card in main.GetAllCards())
        {
            foreach (ParameterViewModel parameter in card.BasicParameters.Concat(card.AdvancedParameters))
            {
                if (parameter.IsOutput) continue;

                items.Add(new ParameterItem
                {
                    Display = parameter.Name,
                    Detail = card.Name + " · " + card.Id,
                    PluginId = card.Id,
                    ParameterName = parameter.Name,
                });
            }
        }

        ParameterList.ItemsSource = items;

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