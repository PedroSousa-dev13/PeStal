using AudioIOSharp;
using Avalonia.Controls;
using Avalonia.Interactivity;
using PeStalUI.Services;

namespace PeStalUI.Views;

public partial class AudioSettingsWindow : Window
{
    readonly AudioService audio;
    bool populating;

    public AudioSettingsWindow(AudioService audio)
    {
        this.audio = audio;
        InitializeComponent();

        DriverBox.SelectionChanged += async (_, _) => await PopulateDevicesAsync();
        DeviceBox.SelectionChanged += async (_, _) => await PopulateFormatsAsync();

        ControlPanelButton.Click += async (_, _) => await ShowControlPanelAsync();
        ApplyButton.Click += async (_, _) => await ApplyAsync();
        CancelButton.Click += (_, _) => Close();

        TrimSlider.ValueChanged += (_, _) => TrimText.Text = TrimSlider.Value.ToString("0.00") + "×";

        Loaded += async (_, _) =>
        {
            PopulateDrivers();
            PopulateExtras();
            await PopulateDevicesAsync();
        };

        StatusText.Text = audio.DescribeState();
    }

    AudioDriver? CurrentDriver()
    {
        string? name = DriverBox.SelectedItem as string;

        if (name == null) return null;

        foreach (AudioDriver driver in audio.Drivers)
        {
            if (string.Equals(driver.DriverName, name, StringComparison.OrdinalIgnoreCase))
                return driver;
        }

        return null;
    }

    void PopulateExtras()
    {
        UiSettings settings = UiSettings.Instance;

        InputModeBox.ItemsSource = new[] { "Input 1", "Inputs 1 + 2 (mono mix, if available)" };
        InputModeBox.SelectedIndex = settings.InputMode == "stereo" ? 1 : 0;

        OversamplingBox.ItemsSource = new[] { 1, 2, 4 };
        OversamplingBox.SelectedItem = settings.Oversampling;

        TrimSlider.Value = settings.InputTrim;
        TrimText.Text = settings.InputTrim.ToString("0.00") + "×";
    }

    void PopulateDrivers()
    {
        populating = true;

        DriverBox.ItemsSource = audio.Drivers.Select(d => d.DriverName).ToList();

        AudioState state = audio.State;
        string? current = state.ConfiguredDriver;

        if (current == null || !(DriverBox.ItemsSource as List<string>)?.Contains(current) == true)
            current = (DriverBox.ItemsSource as List<string>)?.FirstOrDefault();

        DriverBox.SelectedItem = current;

        populating = false;
    }

    async Task PopulateDevicesAsync()
    {
        if (populating) return;

        AudioDriver? driver = CurrentDriver();

        if (driver == null) return;

        populating = true;
        DriverBox.IsEnabled = DeviceBox.IsEnabled = ApplyButton.IsEnabled = false;
        SampleRateBox.ItemsSource = BufferSizeBox.ItemsSource = null;
        try
        {
            IReadOnlyList<string> devices = await driver.Devices();
            DeviceBox.ItemsSource = devices;

            string? current = audio.State.ConfiguredDevice;

            if (current == null || !devices.Contains(current))
                current = devices.FirstOrDefault();

            DeviceBox.SelectedItem = current;
            if (current == null) StatusText.Text = "No devices found. Choose another driver.";
        }
        catch (Exception e)
        {
            StatusText.Text = e.Message;
            DeviceBox.ItemsSource = Array.Empty<string>();
        }
        finally
        {
            DriverBox.IsEnabled = DeviceBox.IsEnabled = true;
            populating = false;
        }
        // SelectionChanged was intentionally suppressed while the device list was being built.
        await PopulateFormatsAsync();
    }

    async Task PopulateFormatsAsync()
    {
        if (populating) return;

        AudioDriver? driver = CurrentDriver();
        string? device = DeviceBox.SelectedItem as string;

        if (driver == null || device == null) return;

        populating = true;
        DriverBox.IsEnabled = DeviceBox.IsEnabled = ApplyButton.IsEnabled = false;
        SampleRateBox.ItemsSource = BufferSizeBox.ItemsSource = null;
        try
        {
            AudioDeviceInfo info = await driver.Info(device);

            StatusText.Text = audio.DescribeState();
            SampleRateBox.ItemsSource = info.SampleRates;
            BufferSizeBox.ItemsSource = info.BufferSizes;

            int? rate = audio.State.Format is { } format ? (int)format.SampleRate : null;
            SampleRateBox.SelectedItem = rate != null && info.SampleRates.Contains(rate.Value) ? rate : info.DefaultSampleRate;

            int? buffer = audio.State.BufferSize > 0 ? audio.State.BufferSize : null;
            BufferSizeBox.SelectedItem = buffer != null && info.BufferSizes.Contains(buffer.Value) ? buffer : info.DefaultBufferSize;
        }
        catch (Exception e)
        {
            StatusText.Text = e.Message;
        }
        finally
        {
            DriverBox.IsEnabled = DeviceBox.IsEnabled = ApplyButton.IsEnabled = true;
            populating = false;
        }
    }

    async Task ShowControlPanelAsync()
    {
        AudioEngine? engine = audio.Engine;

        if (engine == null) return;

        try
        {
            await engine.ShowControlPanel(DriverBox.SelectedItem as string, DeviceBox.SelectedItem as string);
        }
        catch (Exception e)
        {
            StatusText.Text = e.Message;
        }
    }

    async Task ApplyAsync()
    {
        AudioDriver? driver = CurrentDriver();
        string? device = DeviceBox.SelectedItem as string;

        if (driver == null || device == null)
        {
            StatusText.Text = "Choose a device first.";
            return;
        }

        try
        {
            AudioConfig config = new()
            {
                Driver = driver.DriverName,
                Device = device,
                SampleRate = SampleRateBox.SelectedItem as int?,
                BufferSize = BufferSizeBox.SelectedItem as int?,
            };

            await audio.ApplyConfigAsync(config);

            UiSettings settings = UiSettings.Instance;
            int oversampling = OversamplingBox.SelectedItem as int? ?? 1;

            settings.InputMode = InputModeBox.SelectedIndex == 1 ? "stereo" : "mono";
            settings.InputTrim = TrimSlider.Value;
            settings.Oversampling = oversampling;
            settings.Save();

            if (oversampling != audio.Oversampling)
            {
                audio.SetOversampling(oversampling);
                audio.Oversampling = oversampling;
            }

            StatusText.Text = audio.DescribeState();
            Close();
        }
        catch (Exception e)
        {
            StatusText.Text = e.Message;
        }
    }
}