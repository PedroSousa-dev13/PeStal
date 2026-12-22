using Avalonia.Controls;
using Avalonia.Platform.Storage;
using PeStalUI.Services;
using PeStalUI.ViewModels;

namespace PeStalUI.Views;

public partial class CaptureLibraryWindow : Window
{
    class CaptureItem
    {
        public string Name { get; init; } = "";
        public string Path { get; init; } = "";
    }

    readonly MainViewModel main;
    List<CaptureItem> models = new();

    public CaptureLibraryWindow(MainViewModel main)
    {
        this.main = main;
        InitializeComponent();

        ImportButton.Click += async (_, _) => await ImportAsync();
        UseSelected.Click += (_, _) => Apply(main.SelectedAmpSlot);
        CloseButton.Click += (_, _) => Close();

        UseSelected.Content = $"Use on {main.SelectedAmp?.Label ?? "AMP A"}";
        FilterBox.TextChanged += (_, _) => FilterList();
        CaptureList.SelectionChanged += (_, _) => UseSelected.IsEnabled = CaptureList.SelectedItem != null;
        CaptureList.DoubleTapped += (_, _) => Apply(main.SelectedAmpSlot);
        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape) Close();
            if (e.Key == Avalonia.Input.Key.Enter && UseSelected.IsEnabled) Apply(main.SelectedAmpSlot);
        };
        Loaded += (_, _) => FilterBox.Focus();
        RefreshList();
    }

    void RefreshList()
    {
        models = CaptureLibrary.Scan(main.Engine)
            .Select(p => new CaptureItem { Name = Path.GetFileNameWithoutExtension(p), Path = p })
            .DistinctBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        FilterList();
    }

    void FilterList()
    {
        string filter = FilterBox.Text?.Trim() ?? "";
        var matches = models.Where(item => item.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        CaptureList.ItemsSource = matches;
        CaptureList.SelectedItem = matches.FirstOrDefault(item => item.Name == main.SelectedAmpCaptureName)
            ?? (matches.Count == 1 ? matches[0] : null);
        UseSelected.IsEnabled = CaptureList.SelectedItem != null;
        StatusText.Text = models.Count == 0 ? "Import a NAM capture to get started." :
            matches.Count == 0 ? "No matching models" : matches.Count == 1 ? "1 model" : $"{matches.Count} models";
        if (CaptureList.SelectedItem != null) CaptureList.ScrollIntoView(CaptureList.SelectedItem);
    }

    async Task ImportAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } provider) return;

        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import a NAM capture",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("NAM captures") { Patterns = new[] { "*.nam", "*.json", "*.aidax" } }
            }
        });

        if (files.Count == 0) return;

        string path = CaptureLibrary.Import(main.Engine, files[0].TryGetLocalPath() ?? "");
        foreach (var amp in main.Amps) amp.AmpCard?.RefreshChoices();
        FilterBox.Text = Path.GetFileNameWithoutExtension(path);
        RefreshList();
    }

    void Apply(int slot)
    {
        if (CaptureList.SelectedItem is not CaptureItem item) return;

        // A restored library may contain a model the engine has not scanned yet.
        if (main.ApplyCapture(item.Path, slot) || main.ApplyCapture(CaptureLibrary.Import(main.Engine, item.Path), slot))
        {
            main.SetDropMessage($"Loaded {item.Name} on {main.SelectedAmp?.Label}.");
            Close();
        }
        else StatusText.Text = "Unable to load model";
    }
}