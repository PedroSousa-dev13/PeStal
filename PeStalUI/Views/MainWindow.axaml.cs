using System.Runtime.InteropServices;
using System.IO.Compression;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Avalonia.Threading;
using PeStalUI.Services;
using PeStalUI.Controls;
using PeStalUI.ViewModels;

namespace PeStalUI.Views;

public partial class MainWindow : Window
{
    public MainWindow(EngineService engine, AudioService audio)
    {
        InitializeComponent();

        DataContext = new MainViewModel(engine, audio);

        if (ViewModel is { } tourVm && !UiSettings.Instance.TourDone)
            tourVm.ShowTour = true;

        FitToScreen();
        SizeChanged += (_, e) =>
        {
            Classes.Set("compact", e.NewSize.Height < 740);
            Classes.Set("narrow", e.NewSize.Width < 1140);
            Classes.Set("short", e.NewSize.Height < 650);
        };
        UseDarkTitleBar();
        ApplyMotion();

        if (ViewModel is { } vm)
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.ActiveTab))
                    AmpTabPanel.FindAncestorOfType<ScrollViewer>()?.ScrollToHome();
                if (e.PropertyName == nameof(MainViewModel.Motion))
                    ApplyMotion();
                if (e.PropertyName is nameof(MainViewModel.SelectedFxCard) or nameof(MainViewModel.SelectedAmpSlot)
                    or nameof(MainViewModel.ActiveTab))
                    Dispatcher.UIThread.Post(() =>
                    {
                        var selected = vm.RigChips.FirstOrDefault(c => c.IsSelected);
                        if (selected != null) RigStrip.ContainerFromIndex(selected.Index)?.BringIntoView();
                    }, DispatcherPriority.Loaded);
            };
    }

    MainViewModel? ViewModel => DataContext as MainViewModel;

    /// <summary>A1/G5: the motion switch removes the tab crossfade when motion is off.</summary>
    void ApplyMotion()
    {
        bool enabled = UiSettings.Instance.MotionEnabled;
        Avalonia.Animation.Transitions? transitions = enabled ? null : new Avalonia.Animation.Transitions();

        foreach (Control panel in new Control[] { AmpTabPanel, CabTabPanel, FxTabPanel, TunerTabPanel })
        {
            if (enabled)
            {
                panel.Transitions = new Avalonia.Animation.Transitions
                {
                    new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(160) }
                };
            }
            else
            {
                panel.Transitions = transitions;
            }
        }
    }

    // Use the same gap calculation for files, library items and existing pedals.
    FxTarget? PedalTarget(Func<Visual, Point> position, bool scroll)
    {
        if (ChainViewport.IsEffectivelyVisible && new Rect(ChainViewport.Viewport).Contains(position(ChainViewport)))
        {
            chipPanel = RigStrip.GetVisualDescendants().OfType<RoutingPanel>().FirstOrDefault();
            if (chipPanel == null) return null;
            double x = position(ChainViewport).X, width = ChainViewport.Viewport.Width;
            if (scroll && ChainViewport.Extent.Width > width && (x < 32 || x > width - 32))
                ChainViewport.Offset = new Vector(ChainViewport.Offset.X + (x < 32 ? -12 : 12), 0);
            return chipPanel.DropTargetAt(position(chipPanel));
        }

        return null;
    }

    void ClearPedalDrag()
    {
        HideIndicators();
        chipPanel = null;
        if (ViewModel != null) ViewModel.IsFileDragOver = false;
    }

    string? libraryDrag;
    void LibraryPress(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { DataContext: string name } grip || !e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed) return;
        libraryDrag = name;
        e.Pointer.Capture(grip);
        e.Handled = true;
    }

    void LibraryMove(object? sender, PointerEventArgs e)
    {
        if (libraryDrag != null && e.Pointer.Captured == sender)
            ShowIndicator(PedalTarget(v => e.GetPosition(v), true));
    }

    void LibraryRelease(object? sender, PointerReleasedEventArgs e)
    {
        if (libraryDrag is not { } name || e.Pointer.Captured != sender) return;
        var target = PedalTarget(v => e.GetPosition(v), false);
        e.Pointer.Capture(null);
        libraryDrag = null;
        ClearPedalDrag();
        if (target is { } drop) ViewModel?.AddLibraryPedal(name, drop);
        e.Handled = true;
    }

    void LibraryCancel(object? sender, PointerCaptureLostEventArgs e)
    {
        libraryDrag = null;
        ClearPedalDrag();
    }

    void Window_DragOver(object? sender, DragEventArgs e)
    {
        bool files = e.DataTransfer.Contains(DataFormat.File);
        var target = files ? PedalTarget(v => e.GetPosition(v), true) : null;
        ShowIndicator(target);
        if (ViewModel != null) ViewModel.IsFileDragOver = files && target == null;
        e.DragEffects = files ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void Window_DragLeave(object? sender, DragEventArgs e) => ClearPedalDrag();

    async void Window_Drop(object? sender, DragEventArgs e)
    {
        var target = PedalTarget(v => e.GetPosition(v), false);
        ClearPedalDrag();

        List<string> paths = e.DataTransfer.TryGetFiles()?
            .Select(item => item.TryGetLocalPath())
            .Where(path => !string.IsNullOrEmpty(path))
            .Select(path => path!)
            .ToList() ?? new();

        if (paths.Count > 0 && ViewModel is { } vm)
        {
            bool cabinet = target == null && vm.IsCabTab && CabTabPanel.IsEffectivelyVisible &&
                new Rect(CabTabPanel.Bounds.Size).Contains(e.GetPosition(CabTabPanel)) &&
                paths.All(p => AssetImport.KindOf(p) == AssetImport.AssetKind.Ir);
            if (cabinet) vm.ImportRigFiles(paths);
            else if (paths.Any(p => AssetImport.KindOf(p) == AssetImport.AssetKind.Archive))
                await ImportPedalPathsAsync(paths, target);
            else vm.ImportDroppedFiles(paths, target);
        }
        e.Handled = true;
    }

    void ReplayTour_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm) return;
        vm.ShowHelp = false;
        vm.TourStep = 0;
        vm.ShowTour = true;
    }

    void EqBand_Reset(object? sender, TappedEventArgs e)
    {
        if (sender is Slider { DataContext: ParameterViewModel band })
        {
            band.NormalizedValue = band.DefaultNormalizedValue;
            e.Handled = true;
        }
    }

    void Chain_Wheel(object? sender, PointerWheelEventArgs e)
    {
        if (sender is not ScrollViewer scroll || scroll.Extent.Width <= scroll.Viewport.Width || e.Delta.Y == 0) return;
        scroll.Offset = new Vector(scroll.Offset.X - e.Delta.Y * 122, 0);
        e.Handled = true;
    }

    void PresetBrowser_Opened(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() => PresetSearchBox.Focus());
    }

    void PresetBrowser_Closed(object? sender, EventArgs e)
    {
        if (ViewModel != null) ViewModel.PresetSearch = "";
    }

    void PresetChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox list || list.SelectedItem is not string name || ViewModel == null) return;
        list.SelectedIndex = -1;
        if (list.Tag as string == nameof(MainViewModel.SelectedFactoryPreset)) ViewModel.SelectedFactoryPreset = name;
        else ViewModel.SelectedPreset = name;
        PresetPicker.Flyout?.Hide();
    }

    void PresetSearch_KeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm) return;
        if (e.Key == Key.Enter)
        {
            if (vm.FilteredPresets.Count > 0) vm.SelectedPreset = vm.FilteredPresets[0];
            else if (vm.FactoryPresets.Count > 0) vm.SelectedFactoryPreset = vm.FactoryPresets[0];
            else return;
        }
        else if (e.Key != Key.Escape) return;
        e.Handled = true;
        PresetPicker.Flyout?.Hide();
    }

    async void ImportPedals_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add pedal captures or reverb responses",
            AllowMultiple = true,
            FileTypeFilter = new[] { new FilePickerFileType("Pedals")
                { Patterns = new[] { "*.nam", "*.aidax", "*.json", "*.wav", "*.zip" } } }
        });
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count != 0) await ImportPedalPathsAsync(paths, null);
    }

    // A pedal archive often contains many captures of different settings. Let the player
    // choose one instead of silently adding every capture to the signal chain.
    async Task ImportPedalPathsAsync(IEnumerable<string> paths, FxTarget? target)
    {
        if (ViewModel is not { } vm) return;
        foreach (string path in paths)
        {
            if (AssetImport.KindOf(path) != AssetImport.AssetKind.Archive)
            {
                vm.ImportDroppedFiles(new[] { path }, target);
                continue;
            }
            try
            {
                using var archive = ZipFile.OpenRead(path);
                var entries = archive.Entries.Where(entry => !string.IsNullOrEmpty(entry.Name) &&
                    AssetImport.KindOf(entry.Name) is AssetImport.AssetKind.Capture or AssetImport.AssetKind.Ir &&
                    entry.Length <= 100 * 1024 * 1024).ToList();
                if (entries.Count == 0) throw new InvalidDataException("The ZIP contains no supported pedal files.");
                var list = new ListBox { ItemsSource = entries.Select(entry => entry.FullName).ToArray(), SelectedIndex = 0, MinHeight = 120, MaxHeight = 360 };
                var dialog = new Window { Title = "Choose a pedal capture", Width = 560, Height = 460,
                    MinWidth = 350, MinHeight = 280, WindowStartupLocation = WindowStartupLocation.CenterOwner };
                var select = new Button { Content = "Add pedal", IsDefault = true, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
                var cancel = new Button { Content = "Cancel", IsCancel = true };
                select.Click += (_, _) => dialog.Close(list.SelectedIndex);
                cancel.Click += (_, _) => dialog.Close(-1);
                var buttons = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Children = { cancel, select } };
                var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(16), RowSpacing = 12 };
                layout.Children.Add(new TextBlock { Text = "Choose the capture or response to add.", TextWrapping = Avalonia.Media.TextWrapping.Wrap });
                Grid.SetRow(list, 1); layout.Children.Add(list);
                Grid.SetRow(buttons, 2); layout.Children.Add(buttons);
                dialog.Content = layout;
                int? chosen = await dialog.ShowDialog<int?>(this);
                if (chosen is null || chosen < 0 || chosen >= entries.Count) continue;
                var entry = entries[chosen.Value];
                string temp = Path.Combine(Path.GetTempPath(), "PeStal-pedal-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(temp);
                try
                {
                    string extracted = Path.Combine(temp, Path.GetFileName(entry.Name));
                    using (var input = entry.Open())
                    using (var output = File.Create(extracted)) input.CopyTo(output);
                    vm.ImportDroppedFiles(new[] { extracted }, target);
                }
                finally { Directory.Delete(temp, true); }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                var error = new Window { Title = "Could not open pedal ZIP", Width = 460, Height = 150,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Content = new TextBlock { Text = ex.Message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(20) } };
                await error.ShowDialog(this);
            }
        }
    }

    async void ImportIr_Click(object? sender, RoutedEventArgs e) => await ImportAssetAsync(true);
    async void ImportAsset_Click(object? sender, RoutedEventArgs e) => await ImportAssetAsync(false);

    // B2: a reverb IR goes to the engine's Reverb folder (ConvoReverb), not the Cabinets folder
    async void ImportReverbIr_Click(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import a reverb impulse response",
            FileTypeFilter = new[] { new FilePickerFileType("WAV responses") { Patterns = new[] { "*.wav" } } }
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is string path) ViewModel?.ImportReverbIr(path);
    }

    async Task ImportAssetAsync(bool irOnly)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = irOnly ? "Import a cabinet impulse response" : "Import an amp capture, cabinet impulse response or ZIP",
            FileTypeFilter = irOnly
                ? new[] { new FilePickerFileType("WAV responses") { Patterns = new[] { "*.wav" } } }
                : new[] { new FilePickerFileType("Rig files")
                { Patterns = new[] { "*.nam", "*.json", "*.aidax", "*.wav", "*.zip" } } }
        });
        if (files.FirstOrDefault()?.TryGetLocalPath() is string path) ViewModel?.ImportRigFiles(new[] { path });
    }

    void RigChip_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source != sender || sender is not Border { DataContext: RigChipViewModel chip }) return;
        if (e.Key is not (Key.Enter or Key.Space)) return;
        ViewModel?.ActivateBlockCommand.Execute(chip);
        e.Handled = true;
    }

    // ---- A3: keyboard shortcuts ----
    //
    // Plain digits / letters / brackets are ignored while a text box or combo box has focus (the preset
    // search must keep typing). Ctrl-chords and function keys stay live. Esc closes the help overlay.

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Handled) return;

        MainViewModel? vm = ViewModel;
        if (vm == null) return;

        bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0;
        bool shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        bool typing = IsTypingFocus();

        if (e.Key == Key.Escape && (vm.ShowHelp || vm.ShowTour))
        {
            vm.ShowHelp = false;
            if (vm.ShowTour) vm.SkipTourCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (vm.ShowHelp || vm.ShowTour) return;

        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.S:
                    if (shift) vm.SaveAsPresetCommand.Execute(null);
                    else vm.SavePresetCommand.Execute(null);
                    e.Handled = true;
                    return;
                case Key.D:
                    vm.DuplicatePresetCommand.Execute(null);
                    e.Handled = true;
                    return;
                case Key.F:
                    PresetPicker.Flyout?.ShowAt(PresetPicker);
                    e.Handled = true;
                    return;
                case Key.OemComma:
                    vm.OpenAudioSettingsCommand.Execute(null);
                    e.Handled = true;
                    return;
                case Key.Left:
                    vm.PrevPresetCommand.Execute(null);
                    e.Handled = true;
                    return;
                case Key.Right:
                    vm.NextPresetCommand.Execute(null);
                    e.Handled = true;
                    return;
            }
        }

        switch (e.Key)
        {
            case Key.F1:
                vm.ShowHelpCommand.Execute(null);
                e.Handled = true;
                return;
            case Key.F2:
                vm.RenamePresetCommand.Execute(null);
                e.Handled = true;
                return;
            case Key.OemQuestion:
                if (!typing) { vm.ShowHelpCommand.Execute(null); e.Handled = true; }
                return;
        }

        if (typing) return;

        switch (e.Key)
        {
            case Key.D1: vm.SelectTabCommand.Execute("amp"); e.Handled = true; break;
            case Key.D2: vm.SelectTabCommand.Execute("cab"); e.Handled = true; break;
            case Key.D3: vm.SelectTabCommand.Execute("fx"); e.Handled = true; break;
            case Key.D4: vm.SelectTabCommand.Execute("tuner"); e.Handled = true; break;
            case Key.OemOpenBrackets: vm.PrevPresetCommand.Execute(null); e.Handled = true; break;
            case Key.OemCloseBrackets: vm.NextPresetCommand.Execute(null); e.Handled = true; break;
        }
    }

    bool IsTypingFocus()
    {
        IInputElement? focused = FocusManager?.GetFocusedElement();
        return focused is TextBox or ComboBox or NumericUpDown;
    }

    // ---- Stage 3: drag & drop reordering of the rig strip chips ----
    //
    // The chip body is the drag handle: a press captures the pointer, and once it has moved past a small
    // threshold the drag goes active — the chip dims and the red line follows the pointer, marking the gap
    // the block will land in (a shared input/output gap or one side of an amp lane). Releasing commits through
    // Engine.MoveFxTo (the same routing the ‹ › buttons use for lane pedals); a press that starts on the
    // ‹ › / ✕ buttons or the bypass LED is left to those controls. Amp chips are fixed: a press on one never
    // becomes a drag — it only opens the amp. Dropping back into the block's own gap is a no-op. No animations
    // are involved, so the plan's "honours reduce animations" holds by construction.

    const double DragThreshold = 6; // px of travel before a press becomes a drag (a click stays a click)

    Border? dragChip;      // the chip being dragged (its template root)
    RigChipViewModel? dragChipVm; // the block behind the chip: a press that stays put opens it
    bool dragLocked;       // amps are fixed: the press only opens the amp, it never drags
    FxTarget? dragTarget;  // the gap the indicator currently shows
    Point dragPressPos;    // where the press started, in strip-host coordinates
    bool dragActive;
    RoutingPanel? chipPanel;

    void RigChip_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border chip || !e.GetCurrentPoint(chip).Properties.IsLeftButtonPressed) return;
        if (dragChip != null) return;                  // one drag at a time
        if (StartedOnButton(e.Source, chip)) return;   // ‹ › / ✕ / LED keep their clicks

        RigChipViewModel? vm = chip.DataContext as RigChipViewModel;

        if (vm == null) return;

        dragChip = chip;
        dragChipVm = vm;
        dragLocked = vm.IsAmp;
        dragTarget = null;
        dragPressPos = e.GetPosition(RigStripHost);
        dragActive = false;

        e.Pointer.Capture(chip);
    }

    void RigChip_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (dragChip == null || dragLocked) return;

        if (!dragActive)
        {
            Point pos = e.GetPosition(RigStripHost);
            double dx = pos.X - dragPressPos.X, dy = pos.Y - dragPressPos.Y;

            if (dx * dx + dy * dy < DragThreshold * DragThreshold) return;

            dragActive = true;
            chipPanel = FindChipPanel(dragChip);
            dragChip.Opacity = 0.45;
        }

        if (chipPanel != null)
        {
            // Pan a long chain when a dragged block reaches either side of the viewport.
            double x = e.GetPosition(ChainViewport).X;
            double width = ChainViewport.Viewport.Width;
            if (ChainViewport.Extent.Width > width && (x < 32 || x > width - 32))
                ChainViewport.Offset = new Vector(ChainViewport.Offset.X + (x < 32 ? -12 : 12), 0);
            dragTarget = chipPanel.DropTargetAt(e.GetPosition(chipPanel));
            ShowIndicator(dragTarget);
        }
    }

    void RigChip_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (dragChip == null) return;

        bool commit = dragActive;
        Point local = e.GetPosition(ChainViewport);
        FxTarget? target = commit && chipPanel != null &&
            new Rect(ChainViewport.Viewport).Contains(local)
            ? chipPanel.DropTargetAt(e.GetPosition(chipPanel)) : null;
        RigChipViewModel? clicked = dragChipVm;
        string? pluginId = clicked?.Block.FxPluginId;

        e.Pointer.Capture(null);
        EndDrag(); // visuals first: the commit rebuilds the chips and drops this one

        if (commit && target is { } drop && pluginId != null)
        {
            if (ViewModel is { } vm && drop.IsLane && !vm.Engine.CanAddLaneFx(drop.Slot, drop.IsPost)
                && !(clicked?.IsLaneFx == true && clicked.LaneSlot == drop.Slot && clicked.Target?.IsPost == drop.IsPost))
                vm.SetDropMessage("That lane is full. Remove a pedal or drop in another lane.");
            else
                ViewModel?.Engine.MoveFxTo(pluginId, drop);
        }
        else if (!commit && clicked != null)
            (DataContext as MainViewModel)?.ActivateBlockCommand.Execute(clicked); // a click opens the block
    }

    // Capture lost without a release (the chip was detached, the window deactivated): cancel, commit nothing
    void RigChip_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) => EndDrag();

    /// <summary>Resets the drag visuals; pointer capture is already gone by the time this runs.</summary>
    void EndDrag()
    {
        if (dragChip != null) dragChip.Opacity = 1.0;

        HideIndicators();

        dragChip = null;
        dragChipVm = null;
        dragLocked = false;
        dragTarget = null;
        dragActive = false;
        chipPanel = null;
    }

    void HideIndicators()
    {
        DropIndicator.IsVisible = false;
    }

    static bool StartedOnButton(object? source, Control chip)
    {
        Visual? v = source as Visual;

        while (v != null && v != chip)
        {
            if (v is Button or Slider)
                return true;

            v = v.GetVisualParent();
        }

        return false;
    }

    static RoutingPanel? FindChipPanel(Control chip) => chip.FindAncestorOfType<RoutingPanel>();

    void ShowIndicator(FxTarget? target)
    {
        HideIndicators();
        if (chipPanel == null || chipPanel.Children.Count == 0 || target is not { } drop) return;
        Rect mark = chipPanel.DropMarker(drop);
        if (mark.Width <= 0 && mark.Height <= 0) return;
        var origin = chipPanel.TranslatePoint(mark.Position, RigStripHost);
        if (origin == null) return;
        DropIndicator.Width = mark.Width;
        DropIndicator.Height = mark.Height;
        DropIndicator.Margin = new Thickness(origin.Value.X, origin.Value.Y, 0, 0);
        DropIndicator.IsVisible = true;
    }

    /// <summary>
    /// Opens no larger than the display's work area (the preferred size includes the title bar and frame):
    /// on a 1366x768 laptop at 125% scaling the preferred size would put half the window off screen.
    /// </summary>
    void FitToScreen()
    {
        try
        {
            Screen? screen = Screens.Primary ?? (Screens.All.Count > 0 ? Screens.All[0] : null);

            if (screen != null && screen.Scaling > 0)
            {
                double maxWidth = screen.WorkingArea.Width / screen.Scaling - 20;
                double maxHeight = screen.WorkingArea.Height / screen.Scaling - 56;

                if (maxWidth > MinWidth)
                    Width = Math.Min(Width, maxWidth);

                if (maxHeight > MinHeight)
                    Height = Math.Min(Height, maxHeight);
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Window size: " + e.Message);
        }
    }

    /// <summary>The native title bar follows the dark theme instead of standing out as a white strip.</summary>
    void UseDarkTitleBar()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                IntPtr handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

                if (handle != IntPtr.Zero)
                {
                    int dark = 1;
                    DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
                }
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("Title bar: " + e.Message);
        }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
