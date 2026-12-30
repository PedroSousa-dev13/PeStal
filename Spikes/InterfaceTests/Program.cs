using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using PeStalUI;
using PeStalUI.Services;
using PeStalUI.ViewModels;
using PeStalUI.Views;

// Windows integration checks. Run with dotnet run -c Release, optionally pass a folder for PNG renders.
// SimulateAudio drives the real engine without opening an audio device. Never save a preset or settings.
internal static class Program
{
    static void Check(bool success, string label)
    {
        if (!success) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
    }

    // The plugin ids an amp lane must hold, in signal order:
    // PRE pedals, NAM, AmpTone, Level, Cabinet, optional lane mic, POST pedals
    static IEnumerable<string> LaneIds(RigBlock amp) =>
        amp.PreFx
            .Concat(new[] { amp.AmpNamId, amp.AmpEqId, amp.AmpLevelId, amp.AmpCabId, amp.AmpMicId })
            .Concat(amp.PostFx)
            .OfType<string>();

    // Run after the simulated clock has stopped. Only one thread may drive Process.
    static unsafe double Measure(EngineService engine, double hz)
    {
        const int size = 441;
        float* input = stackalloc float[size];
        float* output = stackalloc float[size];
        double sum = 0;
        for (int b = 0; b < 24; ++b)
        {
            for (int i = 0; i < size; ++i)
                input[i] = (float)(.025 * Math.Sin(2 * Math.PI * hz * (b * size + i) / 44100));
            engine.Client.Process(input, output, size);
            if (b < 16) continue;
            for (int i = 0; i < size; ++i) sum += output[i] * output[i];
        }
        double rms = Math.Sqrt(sum / (8 * size));
        if (!double.IsFinite(rms) || rms < 1e-8) throw new InvalidOperationException($"Invalid audio output at {hz} Hz, RMS {rms}");
        return 20 * Math.Log10(rms);
    }

    // Seed ordinary named rigs only in the isolated release test profile.
    static void SeedTestRigs()
    {
        if (Environment.GetEnvironmentVariable("PESTAL_TEST_MODELS") == null) return;
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "stompbox", "Presets");
        Directory.CreateDirectory(folder);
        // Unity impulse capture keeps the routing measurements linear without bypassing the amp.
        string models = Path.Combine(Path.GetDirectoryName(folder)!, "NAM");
        Directory.CreateDirectory(models);
        File.WriteAllText(Path.Combine(models, "Unity.nam"),
            """{"version":"0.5.4","architecture":"Linear","sample_rate":44100,"config":{"receptive_field":1,"bias":false},"weights":[1.0],"metadata":{}}""");
        File.WriteAllText(Path.Combine(folder, "Test_Base"),
            "SetPreset Test_Base\nSetChain Input \nSetChain Amp1 NAM AmpTone Level Cabinet \nSetChain Output \nEndProgram\n");
        foreach (string tone in new[] { "METAL", "DISTORT", "LEADAMBIENT", "SPRING", "OCTAVE" })
        {
            using var reader = new StreamReader(typeof(EngineService).Assembly.GetManifestResourceStream("FactoryPresets/Factory_" + tone)!);
            string rig = reader.ReadToEnd();
            File.WriteAllText(Path.Combine(folder, "Test_" + tone), rig.Replace("SetPreset Factory_", "SetPreset Test_"));
            File.WriteAllText(Path.Combine(folder, "Factory_" + tone), rig);
        }
    }

    // A tiny valid mono 16-bit WAV (a single click then silence) for the reverb IR import check.
    static void WriteTestWav(string path)
    {
        const int rate = 44100, samples = 2048;
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + samples * 2);
        writer.Write("WAVE"u8.ToArray());
        writer.Write("fmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8.ToArray());
        writer.Write(samples * 2);
        for (int i = 0; i < samples; i++)
            writer.Write((short)(i == 0 ? 16000 : 0));
    }

    /// <summary>Closing and opening again brings the rig back as it was, saved or not. Only in the isolated test profile.</summary>
    static unsafe void CheckSession()
    {
        if (Environment.GetEnvironmentVariable("PESTAL_TEST_MODELS") == null) return;

        static unsafe void Play(EngineService engine, int blocks = 200)
        {
            float* input = stackalloc float[256];
            float* output = stackalloc float[256];
            new Span<float>(input, 256).Clear();
            for (int b = 0; b < blocks || engine.IsPresetLoading; b++)
            {
                engine.Process(input, output, 256);
                if (b % 20 == 0) Thread.Sleep(2);
            }
            engine.Client.UpdateProgram();
            engine.SyncFromEngine();
        }
        static float Value(EngineService engine, string? id, string name) =>
            engine.Client.PluginFactory.GetPlugin(id!)!.GetParameter(name)!.Value;

        string file = Path.Combine(AudioService.SettingsFolder, "session.json");
        if (File.Exists(file)) File.Delete(file);

        var first = new EngineService();
        first.Init(48000);
        Play(first);
        first.SavePresetAs("Test_Alpha"); // The one it would open on by name
        Play(first);
        first.SavePresetAs("Test_Zulu");
        Play(first);
        Check(first.CurrentPreset == "Test_Zulu" && !first.Session.HasChanges, "a preset just saved has no changes");
        first.AddAmp();
        string micId = first.AddAmpMic(2)!;
        string delayId = first.AddLaneFx(1, "Delay", post: true)!;
        first.Client.PluginFactory.GetPlugin(first.AmpBlock(1)!.AmpNamId!)!.GetParameter("Gain")!.Value = 9;
        first.Client.PluginFactory.GetPlugin(micId)!.GetParameter("Mic A Position")!.Value = .85f;
        first.Client.PluginFactory.GetPlugin(delayId)!.GetParameter("Delay")!.Value = 431;
        first.Session.Page = "cab";
        first.Session.Save();
        Check(first.Session.HasChanges, "a changed rig knows it");
        string left = first.Client.GetProgram();

        var second = new EngineService();
        second.Init(48000);
        Play(second);
        Check(second.CurrentPreset == "Test_Zulu" && second.Session.HasChanges && second.Session.Page == "cab", "opens on the last preset, still marked as changed");
        Check(SessionService.SameRig(left, second.Client.GetProgram()), "every setting of the unsaved rig is back");
        Check(second.AmpCount == 2 && second.AmpBlock(2)!.AmpMicId == micId && Math.Abs(Value(second, micId, "Mic A Position") - .85) < 1e-4 &&
              second.AmpBlock(1)!.PostFx.SequenceEqual(new[] { delayId }) && Math.Abs(Value(second, delayId, "Delay") - 431) < .01 &&
              Math.Abs(Value(second, second.AmpBlock(1)!.AmpNamId, "Gain") - 9) < 1e-4, "amps, mics and lane pedals are in their places");
        second.LoadPreset("Test_Alpha");
        Play(second);
        Check(second.CurrentPreset == "Test_Alpha" && second.AmpCount == 1, "another preset still loads after that");
        second.Session.Settle();
        second.Session.Save();
        Check(!second.Session.HasChanges, "and has no changes");

        // Replaced on disk while the app was closed: the preset wins over a session with nothing of its own
        string presets = Path.Combine(second.Client.PluginPath, "Presets");
        File.WriteAllText(Path.Combine(presets, "Test_Alpha"), File.ReadAllText(Path.Combine(presets, "Test_Alpha")).Replace("Bass 0.0", "Bass 3.0"));
        File.SetLastWriteTimeUtc(Path.Combine(presets, "Test_Alpha"), DateTime.UtcNow.AddMinutes(1));
        var third = new EngineService();
        third.Init(48000);
        Play(third);
        Check(third.CurrentPreset == "Test_Alpha" && Math.Abs(Value(third, third.AmpBlock(1)!.AmpEqId, "Bass") - 3) < .01, "a preset replaced meanwhile is read again");

        // A rig that took the app down as it was put back is not tried twice
        File.Move(file, file + ".restoring", true);
        var fourth = new EngineService();
        Check(!fourth.Session.HasChanges && !File.Exists(file), "a rig that crashed the start is left alone");
        File.WriteAllText(file, "{ not json");
        _ = new EngineService();
        File.WriteAllText(file, "{\"Program\":null}");
        _ = new EngineService();
        Console.WriteLine("PASS an unreadable session does not stop the start");

        foreach (string name in new[] { "Test_Alpha", "Test_Zulu" }) File.Delete(Path.Combine(presets, name));
        foreach (string left2 in new[] { file, file + ".restoring" }) File.Delete(left2);
    }

    static unsafe void ProbeAudio(EngineService engine)
    {
        var client = new PeStalAudioClient(engine);
        var settings = UiSettings.Instance;
        settings.Oversampling = 1;
        settings.InputTrim = 1;
        client.Prepare(new AudioIOSharp.AudioFormat(48000, 480, new[] {"L","R"}, new[] {"L","R"}));
        float* left = stackalloc float[480];
        float* right = stackalloc float[480];
        float* output = stackalloc float[480];
        for (int i=0; i<480; i++)
        {
            left[i] = 0;
            right[i] = .02f * (float)Math.Sin(2*Math.PI*i/120);
        }
        double Run(int count)
        {
            var buffers = new AudioIOSharp.AudioBuffers(new IntPtr[] {(IntPtr)left,(IntPtr)right}.AsSpan(0,count),
                new IntPtr[] {(IntPtr)output},480,0,0,default);
            for (int b=0;b<30;b++) client.Process(buffers);
            double sum=0;
            for (int i=0;i<480;i++) sum += output[i]*output[i];
            return sum;
        }
        settings.InputMode = "mono";
        double single = Run(2);
        settings.InputMode = "stereo";
        double mix = Run(2);
        // Without a device there are no channels, and the rig has to load all the same
        engine.Client.SendCommand("LoadPreset Test_Base");
        for (int b = 0; b < 2000 && (b < 20 || engine.IsPresetLoading); b++)
        {
            client.Process(new AudioIOSharp.AudioBuffers(Array.Empty<IntPtr>(), Array.Empty<IntPtr>(), 480, 0, 0, default));
            Thread.Sleep(1);
        }
        Check(!engine.IsPresetLoading, "a preset loads without an audio device");
        Check(mix > 1e-6 && single < mix*.01 && Run(1) < mix*.01, "input 2 enters mix only with two inputs");
        foreach (int factor in new[]{2,4,1})
        {
            var change = Task.Run(() => client.SetOversampling(factor));
            do
            {
                if (!double.IsFinite(Run(2))) throw new InvalidOperationException("Non-finite audio during rate change");
            } while (!change.IsCompleted);
            change.GetAwaiter().GetResult();
            double energy = Run(2);
            Check(double.IsFinite(energy) && energy > 1e-6, "oversampling audio " + factor);
        }
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--profiles-only"))
        {
            foreach (var family in PedalProfile.Choices.Where(c => c != "Auto"))
                Check(PedalProfile.Detect("PeStalFX-" + family + " (2)") == family, family + " profile");
            using var metadata = JsonDocument.Parse("""{"gear_type":"pedal","gear_model":"Plate Reverb"}""");
            Check(PedalProfile.Detect("fuzz", metadata.RootElement) == "Plate", "metadata before filename");
            Check(PedalProfile.Detect("Metal_DIST_7") == "Distortion" && PedalProfile.Detect("DS-1") == "Distortion", "distortion aliases");
            Check(PedalProfile.Detect("dist fuzz") == "Capture" && PedalProfile.Detect("Distance") == "Capture", "ambiguous or partial matches");
            return;
        }
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().SetupWithoutStarting();
        UiSettings.Instance.SpectrumOn = false;
        CheckSession();
        SeedTestRigs();
        var engine = new EngineService();
        using var audio = new AudioService(engine);
        var window = new MainWindow(engine, audio)
        {
            ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = new PixelPoint(-5000, -5000)
        };
        var vm = (MainViewModel)window.DataContext!;
        vm.ShowTour = false;
        window.Show();
        var clock = new Thread(engine.Client.SimulateAudio) { IsBackground = true };
        clock.Start();
        try
        {
            void Pump(int ms = 250)
            {
                using var token = new CancellationTokenSource(ms);
                Dispatcher.UIThread.MainLoop(token.Token);
            }
            var overflow = new List<string>();
            // Everything on screen is there in full: nothing cut by an edge, and nothing left to scroll to.
            // Lists inside boxes that open (presets, files) are the exception.
            List<string> Cut()
            {
                var found = new List<string>();
                var placed = new List<(Control Control, Rect Rect)>();
                foreach (var c in window.GetVisualDescendants().OfType<Control>())
                {
                    if (!c.IsEffectivelyVisible || c.Bounds.Width < 1 || c.Bounds.Height < 1) continue;
                    if (c is ScrollViewer inner)
                    {
                        if (inner.FindAncestorOfType<TextBox>() == null && inner.FindAncestorOfType<ListBox>() == null &&
                            (inner.Extent.Height > inner.Viewport.Height + 1 || inner.Extent.Width > inner.Viewport.Width + 1)) found.Add("scrolls: " + inner.Name);
                        continue;
                    }
                    if (c is not (PeStalUI.Controls.Knob or Button or ComboBox or Slider or TextBox or TextBlock or PeStalUI.Controls.MicPlacement)) continue;
                    if (c.TemplatedParent is not null and not ContentPresenter) continue; // A part of another control
                    if (c.TransformToVisual(window) is not { } toWindow) continue;
                    Rect whole = new Rect(c.Bounds.Size).TransformToAABB(toWindow), seen = whole.Intersect(new Rect(window.ClientSize));
                    foreach (var a in c.GetVisualAncestors().OfType<Control>())
                        if (a.ClipToBounds && a != window && a.TransformToVisual(window) is { } m)
                            seen = seen.Intersect(new Rect(a.Bounds.Size).TransformToAABB(m));
                    if (seen.Width < whole.Width - 1.5 || seen.Height < whole.Height - 1.5)
                        found.Add($"-{whole.Width - seen.Width:F1},{whole.Height - seen.Height:F1} {c.GetType().Name} '{(c as TextBlock)?.Text ?? (c as PeStalUI.Controls.Knob)?.Label ?? Avalonia.Automation.AutomationProperties.GetName(c) ?? (c as ContentControl)?.Content}'");
                    // Controls don't lie on top of each other (a pedal's ♪ button does, on the corner of its knob)
                    if (c is TextBlock || c.Classes.Contains("sync") || c.FindAncestorOfType<PeStalUI.Controls.RoutingPanel>() != null) continue;
                    foreach (var (other, rect) in placed)
                    {
                        Rect shared = rect.Intersect(whole);
                        if (shared.Width > 3 && shared.Height > 3 && !c.GetVisualAncestors().Contains(other))
                            found.Add($"{c.GetType().Name} on {other.GetType().Name} at {shared.Position}");
                    }
                    placed.Add((c, whole));
                }
                return found;
            }
            void Render(string name)
            {
                Pump();
                var cut = Cut();
                if (vm.ShowHelp) cut.RemoveAll(c => c.Contains(" on ")); // It lies over the page on purpose
                double smallest = window.GetVisualDescendants().OfType<PeStalUI.Controls.FitBox>().Where(b => b.IsEffectivelyVisible).Select(b => b.Scale).DefaultIfEmpty(1).Min();
                Console.WriteLine($"SCREEN {name} {window.ClientSize} smallest scale {smallest} cut {cut.Count} {string.Join("; ", cut.Take(6))}");
                if (cut.Count > 0) overflow.Add($"{name} ({cut[0]})");
                if (args.Length == 0) return;
                Directory.CreateDirectory(args[0]);
                var size = PixelSize.FromSize(window.ClientSize, 1);
                using var bmp = new RenderTargetBitmap(size);
                bmp.Render(window);
                bmp.Save(Path.Combine(args[0], name + ".png"));
            }

            Pump(1300);
            for (int i = 0; i < 40 && (engine.IsPresetLoading || !vm.HasSelectedAmp); i++) Pump(); // A busy machine takes longer
            Check(!engine.IsPresetLoading && vm.HasSelectedAmp, "initial amp loaded");
            Check(vm.InputLevel != null && vm.OutputLevel != null, "input and output gain controls available");
            double oldInput = vm.InputLevel!.NormalizedValue, oldOutput = vm.OutputLevel!.NormalizedValue;
            vm.InputLevel.NormalizedValue = 0.45;
            vm.OutputLevel.NormalizedValue = 0.4;
            Check(Math.Abs(engine.Client.PluginFactory.GetPlugin("Input")!.GetParameter("Gain")!.NormalizedValue - 0.45) < 0.01 &&
                  Math.Abs(engine.Client.PluginFactory.GetPlugin("Master")!.GetParameter("Volume")!.NormalizedValue - 0.4) < 0.01,
                  "input and output controls change engine gain");
            vm.InputLevel.NormalizedValue = oldInput;
            vm.OutputLevel.NormalizedValue = oldOutput;
            Render("amp");
            Check(window.GetVisualDescendants().OfType<PeStalUI.Controls.AmpGrille>()
                .Any(g => g.IsEffectivelyVisible && g.Source != null), "amp artwork loaded");
            var thumbnails = Avalonia.Platform.AssetLoader.GetAssets(
                new Uri("avares://PeStal/Assets/reaproveitar/pedais/"), null).ToList();
            Check(thumbnails.Count == 25 && thumbnails.All(uri => PedalArtwork.Instance.Convert(
                Path.GetFileNameWithoutExtension(uri.AbsolutePath), typeof(Bitmap), null,
                System.Globalization.CultureInfo.InvariantCulture) is Bitmap), "25 pedal thumbnails load");
            vm.TripleAmpCommand.Execute(null);
            Pump();
            string graph = engine.Client.GetGlobalChain();
            Console.WriteLine("SCREEN graph " + graph);
            Check(vm.AmpCount == 3 && !vm.CanMakeTriple && graph.Contains("SplitChain Split1 BranchChain Branch1 BranchChain Branch2"), "triple parallel routing");
            var lanes = vm.RigChips.Where(c => c.IsAmp).ToArray();
            foreach (var lane in lanes)
            {
                var block = lane.Block;
                Check(engine.GetChain(block.AmpChainName!).Select(p => p.ID).SequenceEqual(LaneIds(block)), "independent amp path " + lane.Title);
            }
            var panel = window.GetVisualDescendants().OfType<PeStalUI.Controls.RoutingPanel>().Single();
            var rows = lanes.Select(c => panel.Children[c.Index].Bounds).ToArray();
            Check(rows.All(r => r.X == rows[0].X) && rows[0].Bottom < rows[1].Top && rows[1].Bottom < rows[2].Top, "three stacked lanes");
            Check(panel.DropTargetAt(rows[1].TopLeft + new Vector(30, 2)) == FxTarget.LanePre(2, 0) &&
                  panel.DropTargetAt(rows[1].BottomRight - new Vector(30, 2)) == FxTarget.LanePost(2, 0) &&
                  panel.DropTargetAt(new Point(10, rows[1].Center.Y)) == FxTarget.SharedPre(0) &&
                  panel.DropTargetAt(new Point(panel.Bounds.Width - 10, rows[1].Center.Y)) == FxTarget.SharedPost(0),
                  "parallel drop targets");
            Check(panel.DropMarker(FxTarget.SharedPost(0)).Center.X > rows[0].Right,
                "empty shared output marker follows the amp group");
            vm.OpenBranchCabCommand.Execute(lanes[2]);
            Check(vm.SelectedAmpSlot == lanes[2].Block.AmpSlot && vm.IsCabTab, "branch cabinet shortcut");
            vm.ActivateBlockCommand.Execute(lanes[0]);
            var models = new[] { "BE100 (Amp DI)", "Tim R Jet City G6", "Helga B 6534+ OD808" };
            for (int i = 0; i < lanes.Length; i++)
            {
                var model = lanes[i].Unit?.AmpCard?.Model;
                if (model == null || !model.ChoiceValues.Contains(models[i])) continue;
                model.SelectedChoice = models[i];
                Pump();
                Check(lanes[i].Unit!.CaptureName == models[i], "NAM selection " + lanes[i].Title);
            }
            var sliders = panel.GetVisualDescendants().OfType<Slider>().Where(s => s.IsEffectivelyVisible).ToArray();
            Check(sliders.Length == 3, "one blend slider per path");
            double originalA = lanes[0].Unit!.Level!.NormalizedValue;
            sliders[1].SetCurrentValue(RangeBase.ValueProperty, 0.44);
            Pump();
            Check(Math.Abs(lanes[1].Unit!.Level!.NormalizedValue - 0.44) < 0.001 &&
                Math.Abs(lanes[0].Unit!.Level!.NormalizedValue - originalA) < 0.001, "slider changes only path B");

            // ---- shared effects and amp lanes ----
            Render("triple");
            string? boostId = engine.AddFx("Boost");
            Pump();
            var boost = vm.RigChips.Single(c => c.Block.FxPluginId == boostId);
            Check(boost.Stage == RigChipStage.SharedPost && vm.PostChips.Contains(boost), "new effect lands in shared output");
            engine.MoveFxTo(boostId!, FxTarget.SharedPre(0));
            Pump();
            string movedGraph = engine.Client.GetGlobalChain();
            Check(movedGraph.IndexOf("Chain " + boostId) >= 0 && movedGraph.IndexOf("Chain " + boostId) < movedGraph.IndexOf("SplitChain Split1") &&
                  vm.RigChips.First().Block.FxPluginId == boostId, "shared effect moved before the amp group");
            var ampChip = vm.RigChips.First(c => c.IsAmp);
            vm.MoveBlockLeftCommand.Execute(ampChip);
            vm.MoveBlockRightCommand.Execute(ampChip);
            engine.MoveBlockTo(engine.IndexOfBlock(ampChip.Block), 0);
            Pump();
            Check(vm.RigChips.Where(c => c.IsAmp).Select(c => c.Block).SequenceEqual(lanes.Select(c => c.Block)) &&
                  vm.RigChips.First().Block.FxPluginId == boostId, "amps are fixed in the chain");

            // Start the lane tests from empty lanes (the startup preset may carry migrated lane pedals)
            foreach (var ampBlock in vm.RigChips.Where(c => c.IsAmp).Select(c => c.Block).ToArray())
                foreach (string id in ampBlock.PreFx.Concat(ampBlock.PostFx).ToArray())
                    engine.RemoveFx(id);
            Pump();
            Check(vm.RigChips.Where(c => c.IsAmp).All(c => c.Block.PreFx.Count == 0 && c.Block.PostFx.Count == 0), "lanes start empty");

            // Per-lane pedals: Amp A gets a boost before its capture, Amp B a delay after its cabinet
            string? screamerId = engine.AddLaneFx(1, "Screamer", post: false);
            string? delayId = engine.AddLaneFx(2, "Delay", post: true);
            Pump();
            var laneA = vm.RigChips.First(c => c.IsAmp && c.Block.AmpSlot == 1);
            var laneB = vm.RigChips.First(c => c.IsAmp && c.Block.AmpSlot == 2);
            Check(screamerId != null && delayId != null &&
                  laneA.Block.PreFx.SequenceEqual(new[] { screamerId! }) && laneA.Block.PostFx.Count == 0 &&
                  laneB.Block.PreFx.Count == 0 && laneB.Block.PostFx.SequenceEqual(new[] { delayId! }),
                  "lane pedals belong to one amp");
            Check(engine.GetChain(laneA.Block.AmpChainName!).Select(p => p.ID).SequenceEqual(LaneIds(laneA.Block)) &&
                  engine.GetChain(laneB.Block.AmpChainName!).Select(p => p.ID).SequenceEqual(LaneIds(laneB.Block)) &&
                  engine.GetChain(laneA.Block.AmpChainName!).First().ID == screamerId &&
                  engine.GetChain(laneB.Block.AmpChainName!).Last().ID == delayId, "lane pedals emitted inside the amp SetChain");
            Check(engine.GetChain(laneA.Block.AmpChainName!).All(p => p.ID != delayId) &&
                  engine.GetChain(laneB.Block.AmpChainName!).All(p => p.ID != screamerId), "lanes stay isolated");
            var preChip = vm.RigChips.Single(c => c.Block.FxPluginId == screamerId);
            var postChip = vm.RigChips.Single(c => c.Block.FxPluginId == delayId);
            Check(preChip.Stage == RigChipStage.LanePre && preChip.LaneSlot == 1 && preChip.LocationLabel == "AMP A · PRE" && preChip.KindLabel == "EFFECT" &&
                  postChip.Stage == RigChipStage.LanePost && postChip.LaneSlot == 2 && postChip.LocationLabel == "AMP B · POST" &&
                  vm.RigChips.IndexOf(preChip) < vm.RigChips.IndexOf(laneA) && vm.RigChips.IndexOf(postChip) > vm.RigChips.IndexOf(laneB),
                  "lane chips sit beside their amp");
            Check(vm.Amps.First(a => a.Slot == 1).PrePedals.Select(c => c.Id).SequenceEqual(new[] { screamerId! }) &&
                  vm.Amps.First(a => a.Slot == 1).HasPrePedals && vm.Amps.First(a => a.Slot == 1).NoPostPedals &&
                  vm.Amps.First(a => a.Slot == 2).PostPedals.Select(c => c.Id).SequenceEqual(new[] { delayId! }),
                  "amp pages show their own pedals");

            // Lane gaps are drop targets; over an amp the drop snaps to the nearer side of that lane
            var preBounds = panel.Children[preChip.Index].Bounds;
            var ampARect = panel.Children[laneA.Index].Bounds;
            var ampBRect = panel.Children[laneB.Index].Bounds;
            var ampCRect = panel.Children[vm.RigChips.First(c => c.IsAmp && c.Block.AmpSlot == 3).Index].Bounds;
            Check(panel.DropTargetAt(new Point(preBounds.Left + 4, preBounds.Center.Y)) == FxTarget.LanePre(1, 0) &&
                  panel.DropTargetAt(new Point(preBounds.Right + 3, preBounds.Center.Y)) == FxTarget.LanePre(1, 1) &&
                  panel.DropTargetAt(new Point(ampBRect.Right + 3, ampBRect.Center.Y)) == FxTarget.LanePost(2, 0) &&
                  panel.DropTargetAt(new Point(ampCRect.Left + 4, ampCRect.Center.Y)) == FxTarget.LanePre(3, 0) &&
                  panel.DropTargetAt(new Point(ampCRect.Right - 4, ampCRect.Center.Y)) == FxTarget.LanePost(3, 0),
                  "lane gaps are drop targets");
            Rect preMark = panel.DropMarker(FxTarget.LanePre(1, 0));
            Rect postMark = panel.DropMarker(FxTarget.LanePost(2, 0));
            Check(preMark.Width == 3 && preMark.Height > 20 && preMark.Center.X < ampARect.Left &&
                  postMark.Width == 3 && postMark.Center.X > ampBRect.Right, "lane drop markers sit in the gap");

            // Library adds go to the chosen lane side
            vm.SelectedFxDestination = vm.FxDestinations.Single(d => d.Key == "lane-1-pre");
            Check(vm.FxDestinations.Count == 2 * vm.AmpCount + 2 && vm.FxDestinationLabel == "AMP A · before the amp", "destination selector offers lane sides");
            vm.AddFxByNameCommand.Execute("Phaser");
            Pump();
            string? phaserId = vm.SelectedFxCard?.Id;
            Check(phaserId != null && vm.SelectedFxCard!.Name == "Phaser" &&
                  vm.Amps.First(a => a.Slot == 1).PrePedals.Select(c => c.Id).SequenceEqual(new[] { screamerId!, phaserId }), "library adds to the chosen lane side");
            vm.MoveBlockLeftCommand.Execute(vm.RigChips.Single(c => c.Block.FxPluginId == phaserId));
            Pump();
            Check(vm.Amps.First(a => a.Slot == 1).PrePedals.Select(c => c.Id).SequenceEqual(new[] { phaserId, screamerId! }) &&
                  engine.GetChain("Split1").First().ID == phaserId, "lane pedal moves inside its own side");

            // Drag a lane pedal to another lane and to the shared output
            engine.MoveFxTo(phaserId!, FxTarget.LanePost(2, 0));
            Pump();
            Check(vm.Amps.First(a => a.Slot == 1).PrePedals.Select(c => c.Id).SequenceEqual(new[] { screamerId! }) &&
                  vm.Amps.First(a => a.Slot == 2).PostPedals.Select(c => c.Id).SequenceEqual(new[] { phaserId, delayId! }) &&
                  engine.GetChain("Branch1").Select(p => p.ID).SequenceEqual(LaneIds(vm.RigChips.First(c => c.IsAmp && c.Block.AmpSlot == 2).Block)) &&
                  engine.GetChain("Split1").All(p => p.ID != phaserId), "lane pedal dragged to another lane");
            engine.MoveFxTo(delayId!, FxTarget.SharedPost(0));
            Pump();
            var delayChip = vm.RigChips.Single(c => c.Block.FxPluginId == delayId);
            Check(delayChip.Stage == RigChipStage.SharedPost && delayChip.LaneSlot == 0 && vm.PostChips.Contains(delayChip) &&
                  engine.GetChain(delayId!).Select(p => p.ID).SequenceEqual(new[] { delayId }) &&
                  engine.GetChain("Branch1").All(p => p.ID != delayId), "lane pedal dragged to the shared output");

            // Moving across the amp group must preserve the exact output insertion gap.
            engine.MoveFxTo(boostId!, FxTarget.SharedPost(0));
            Pump();
            Check(engine.TargetOf(boostId!) == FxTarget.SharedPost(0) &&
                engine.TargetOf(delayId!) == FxTarget.SharedPost(1), "input to first output gap");
            var outA = panel.Children[vm.PostChips[0].Index].Bounds;
            var outB = panel.Children[vm.PostChips[1].Index].Bounds;
            var between = (outA.Right + outB.Left) / 2;
            Check(panel.DropTargetAt(new Point(between, outA.Top + 2)) == FxTarget.SharedPost(1) &&
                  panel.DropTargetAt(new Point(between, outA.Bottom - 2)) == FxTarget.SharedPost(1),
                  "shared gaps follow horizontal position");
            engine.MoveFxTo(boostId!, FxTarget.SharedPre(0));
            Pump();

            // A lane side holds at most four pedals; a full lane refuses a drop
            var fullLane = new List<string>();
            for (int i = 0; i < 4; i++) fullLane.Add(engine.AddLaneFx(3, "Boost", post: true)!);
            Pump();
            Check(!engine.CanAddLaneFx(3, true) && engine.AddLaneFx(3, "Boost", true) == null &&
                  !vm.Amps.First(a => a.Slot == 3).CanAddPost, "lane side holds four pedals");
            engine.MoveFxTo(boostId!, FxTarget.LanePost(3, 0));
            Pump();
            Check(vm.RigChips.First().Block.FxPluginId == boostId, "a full lane refuses a drop");

            // Removing an amp releases its lane pedals and keeps the other lanes intact
            var ampC = vm.RigChips.First(c => c.IsAmp && c.Block.AmpSlot == 3);
            vm.RemoveBlockCommand.Execute(ampC);
            Pump();
            Check(vm.AmpCount == 2 && vm.RigChips.Where(c => c.IsAmp).Select(c => c.Block.AmpSlot).SequenceEqual(new[] { 1, 2 }) &&
                  fullLane.All(id => engine.Client.PluginFactory.GetPlugin(id) == null) &&
                  !engine.Client.GetGlobalChain().Contains("Branch2") &&
                  engine.GetChain("Split1").Select(p => p.ID).SequenceEqual(LaneIds(vm.RigChips.First(c => c.IsAmp && c.Block.AmpSlot == 1).Block)) &&
                  vm.RigChips.Any(c => c.Block.FxPluginId == screamerId), "removing an amp releases its lane pedals and keeps the others");

            var activeHead = vm.SelectedAmp!;
            Check(activeHead.Bass != null && activeHead.Middle != null && activeHead.Presence != null &&
                activeHead.Gain != null && activeHead.Master != null && activeHead.Treble != null, "six physical amp controls");
            var bassDial = window.GetVisualDescendants().OfType<PeStalUI.Controls.Knob>().Single(k => k.Label == "Bass");
            foreach (var (position, expected) in new[] { (-1d, 0d), (0d, 0d), (.5, 5d), (1d, 10d), (2d, 10d) })
            {
                bassDial.NormalizedValue = position;
                Pump(50);
                Check(double.Parse(bassDial.ValueText) == expected &&
                      Math.Abs(activeHead.Bass!.NormalizedValue * 10 - expected) < .001,
                      $"dial clamps {position} to {expected} and keeps its binding");
            }
            bassDial.SetCurrentValue(PeStalUI.Controls.Knob.NormalizedValueProperty, .65);
            Pump();
            Check(Math.Abs(activeHead.Bass!.NormalizedValue - .65) < .001 && Math.Abs(vm.Amps[1].Bass!.NormalizedValue - .5) < .001, "Bass only changes A");
            activeHead.Middle!.NormalizedValue = .40;
            activeHead.Treble!.NormalizedValue = .58;
            activeHead.Presence!.NormalizedValue = .56;
            activeHead.Master!.Parameter.Value = -4;
            Pump();
            Check(engine.Client.GetProgramState().Contains("SetParam " + activeHead.ToneCard!.Id + " Bass 3."), "tone saved in native program");
            string saved = engine.Client.GetProgramState();
            Check(saved.Contains("SetParam " + activeHead.AmpCard!.Id + " Volume -4.") &&
                  saved.Contains("SetParam " + activeHead.AmpCard.Id + " Gain "), "per-amp Gain and Master serialized to correct instance");
            Check(typeof(EngineService).Assembly.GetManifestResourceNames().Count(n => n.StartsWith("FactoryPresets/Factory_")) == 23, "embedded factory tones");
            Render("parallel");

            // Amp menu: only removal is offered (amps are fixed in the chain)
            var branchMenu = panel.GetVisualDescendants().OfType<Button>().First(b =>
                b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) == "Amp actions");
            var flyout = (MenuFlyout)branchMenu.Flyout!;
            flyout.ShowAt(branchMenu);
            Pump();
            var remove = flyout.Items.OfType<MenuItem>().Single(i => i.Header?.ToString() == "Remove amp");
            Check(remove.Command == vm.RemoveBlockCommand && remove.CommandParameter == branchMenu.DataContext &&
                  flyout.Items.OfType<MenuItem>().All(i => i.Header?.ToString() is not ("Move earlier" or "Move later")),
                  "amp menu targets its own lane and has no move commands");
            flyout.Hide();

            var picker = window.FindControl<Button>("PresetPicker")!;
            picker.Flyout!.ShowAt(picker);
            Pump();
            Check(picker.Flyout.IsOpen, "preset picker opens");
            var browser = (Grid)((Flyout)picker.Flyout).Content!;
            var search = browser.GetVisualDescendants().OfType<TextBox>().First();
            search.Text = "METAL";
            Pump();
            var factory = browser.GetVisualDescendants().OfType<ListBox>().Single();
            Check(factory.ItemCount == 1 && vm.FilteredPresets.Contains("Test_METAL"), "user-only search");
            if (args.Length > 0)
            {
                using var bmp = new RenderTargetBitmap(PixelSize.FromSize(browser.Bounds.Size, 1));
                bmp.Render(browser);
                bmp.Save(Path.Combine(args[0], "browser.png"));
            }
            picker.Flyout.Hide();
            Pump();
            Check(vm.PresetSearch.Length == 0, "search reset on close");
            var snapshot = RigSnapshotService.Capture(vm);
            var copy = JsonSerializer.Deserialize<RigSnapshot>(JsonSerializer.Serialize(snapshot))!;
            Check(copy.Cards.Count > 0 && copy.Parameters.Count == snapshot.Parameters.Count && copy.Parameters.Count > 0, "snapshot round trip");
            vm.SelectTabCommand.Execute("cab");
            Render("cab");
            if (!vm.HasMicSim) vm.AddMicSimCommand.Execute(null);
            Check(vm.HasMicSim, "mic module added");
            var distance = vm.MicSimCard!.MicADistance!;
            distance.NormalizedValue = 0.25;
            Check(distance.Parameter.Value == 0.75f && distance.PedalReading == "25%", "nearer means more proximity");
            distance.NormalizedValue = distance.DefaultNormalizedValue;
            Check(distance.Parameter.Value == 0 && distance.PedalReading == "100%", "reset to native distance default");
            // B4/G6: the mic simulator is a lane slot — "Add microphones" puts it in the selected amp's lane
            var micLaneA = vm.RigChips.First(c => c.IsAmp && c.Block.AmpSlot == 1).Block;
            Check(micLaneA.AmpMicId != null && vm.Amps.First(a => a.Slot == 1).MicCard != null &&
                  vm.MicSimCard == vm.Amps.First(a => a.Slot == 1).MicCard &&
                  vm.Amps.First(a => a.Slot == 2).MicCard == null, "mic module added to the selected amp lane");
            Check(engine.GetChain(micLaneA.AmpChainName!).Select(p => p.ID).SequenceEqual(LaneIds(micLaneA)) &&
                  engine.GetChain("Split1").Any(p => p.Name == "MicSim") &&
                  engine.GetChain("Branch1").All(p => p.Name != "MicSim"), "lane mic lives inside its own amp chain");
            vm.SelectAmpCommand.Execute(2);
            Pump();
            Check(vm.SelectedAmpSlot == 2 && !vm.HasMicSim && vm.MicSimCard == null, "each amp shows its own mic");
            vm.SelectAmpCommand.Execute(1);
            Pump();
            Check(vm.HasMicSim && vm.MicSimCard == vm.Amps.First(a => a.Slot == 1).MicCard, "amp A keeps its mic");
            Render("mics");
            vm.RemoveMicSimCommand.Execute(null);
            Pump();
            Check(!vm.HasMicSim && micLaneA.AmpMicId == null && vm.Amps.First(a => a.Slot == 1).MicCard == null &&
                  engine.GetChain("Split1").All(p => p.Name != "MicSim"), "removing the lane mic restores the dry cabinet");
            vm.SelectTabCommand.Execute("fx");
            vm.SelectedFxDestination = vm.FxDestinations.Single(d => d.Key == "shared-post");
            vm.AddFxByNameCommand.Execute("Reverb");
            Pump();
            var room = vm.SelectedFxCard!;
            Check(room.BasicParameters.Any(p => p.PanelLabel == "Decay" && p.PedalReading!.EndsWith(" s")) &&
                  room.BasicParameters.Any(p => p.PanelLabel == "Mix" && p.PedalReading!.EndsWith("%")) &&
                  room.BasicParameters.Any(p => p.PanelLabel == "Pre-Delay" && p.PedalReading!.EndsWith(" ms")) &&
                  room.AdvancedParameters.Any(p => p.PanelLabel == "Low Cut"), "reverb labels and units");
            Render("reverb060");
            engine.RemoveFx(room.Id);
            Pump();
            vm.AddFxByNameCommand.Execute("Chorus");
            Pump();
            Check(vm.SelectedFxCard?.Name == "Chorus", "new effect selected");
            Render("effects");
            var chip = vm.RigChips.Single(c => c.IsSelected);
            var footswitch = window.GetVisualDescendants().OfType<ToggleButton>()
                .Single(b => b.IsEffectivelyVisible && b.Classes.Contains("footswitch"));
            footswitch.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
            Pump();
            Check(vm.SelectedFxCard!.Enabled == false && chip.Enabled == false && chip.KindLabel == "BYPASSED",
                "footswitch bypasses the selected effect and updates the signal strip");
            vm.MoveBlockLeftCommand.Execute(chip);
            Pump();
            Check(vm.SelectedFxCard!.Name == "Chorus" && vm.RigChips[chip.Index - 1].IsSelected, "selection follows move");
            vm.RemoveBlockCommand.Execute(vm.RigChips[chip.Index - 1]);
            Pump();
            Check(vm.RigChips.All(c => c.Title != "Chorus") && vm.FxCards.All(c => c.Name != "Chorus"), "shared effect removed");
            vm.SelectTabCommand.Execute("tuner");
            vm.TunerState.TuningIndex = Array.IndexOf(vm.TunerState.Tunings, "Drop D");
            var tune = vm.TunerState;
            engine.Client.SimulateFrequency = 109; // A2, 16 cents flat
            Pump(800); // the simulated audio runs at half speed
            Render("tuner");
            Check(vm.Tuner.IsActive, "tuner activated");
            Check(tune.HasSignal && tune.Strings[1].IsTarget && !tune.InTune && Math.Abs(tune.Cents + 15.8) < 1.5,
                $"tuner hears the flat A string ({tune.NoteName}{tune.Octave} {tune.Cents:F1})");
            engine.Client.SimulateFrequency = 110;
            var wait = System.Diagnostics.Stopwatch.StartNew();
            while (!tune.InTune && wait.ElapsedMilliseconds < 2000) Pump(10);
            Check(wait.ElapsedMilliseconds < 600, $"needle reaches the new pitch in {wait.ElapsedMilliseconds} ms");
            Pump(700);
            Render("tuner-in-tune");
            Check(tune.Strings[1].IsTuned && tune.Strings.Count(s => s.IsTuned) == 1, "a string that stays in tune is marked");
            tune.Strings[0].SelectCommand.Execute(null);
            Pump(300);
            Check(!tune.IsAuto && tune.NoteName == "D" && tune.Cents == 50, "a locked string ignores its neighbours");
            tune.AutoCommand.Execute(null);
            engine.Client.SimulateFrequency = 0;
            Pump(600);
            Check(!tune.HasSignal && !tune.InTune, "silence is not a note");
            Pump(1700);
            Check(!tune.IsHolding, "the last reading clears");
            Render("tuner-idle");
            engine.Client.SimulateFrequency = 440;
            tune.TuningIndex = 0;
            window.Width = 1900; window.Height = 1000;
            // Resizing redraws the whole window, slowly on a machine without a GPU: timed apart from the note itself
            wait.Restart();
            long longest = 0;
            while (!tune.HasSignal && wait.ElapsedMilliseconds < 3000)
            {
                long before = wait.ElapsedMilliseconds;
                Pump(10);
                longest = Math.Max(longest, wait.ElapsedMilliseconds - before);
            }
            Console.WriteLine($"TIMING note after resize {wait.ElapsedMilliseconds} ms, longest UI pause {longest} ms");
            Render("tuner-large");
            Check(!tune.HasStrings && tune.NoteName == "A" && tune.Octave == 4,
                $"chromatic has no string buttons ({tune.NoteName}{tune.Octave}, strings {tune.HasStrings})");
            engine.Client.SimulateFrequency = 0;
            Pump(600);
            Check(!tune.HasSignal, "silence in a large window");
            engine.Client.SimulateFrequency = 440;
            wait.Restart();
            while (!tune.HasSignal && wait.ElapsedMilliseconds < 2000) Pump(10);
            Check(wait.ElapsedMilliseconds < 600, $"a large window shows a new note in {wait.ElapsedMilliseconds} ms");
            window.Width = 1320; window.Height = 780;
            tune.TuningIndex = Array.IndexOf(tune.Tunings, "Drop D");
            Pump();
            vm.SelectTabCommand.Execute("amp");
            while (vm.CanAddAmp)
            {
                var count = vm.AmpCount;
                vm.AddAmpCommand.Execute(null);
                Check(vm.AmpCount == count + 1 && vm.SelectedAmpSlot == vm.AmpCount, "add and select amp");
            }
            Pump();
            var four = vm.RigChips.Where(c => c.IsAmp).ToArray();
            Check(four.Length == 4 && four.Select(c => c.Block.AmpSlot).SequenceEqual(new[] { 1, 2, 3, 4 }) &&
                  engine.Client.GetGlobalChain().Contains("SplitChain Split1 BranchChain Branch1 BranchChain Branch2 BranchChain Branch3"),
                  "four parallel lanes");
            Check(engine.GetChain("Branch2").Select(p => p.ID).SequenceEqual(LaneIds(four[2].Block)) &&
                  engine.GetChain("Branch3").Select(p => p.ID).SequenceEqual(LaneIds(four[3].Block)) &&
                  four[2].Block.PreFx.Count == 0 && four[3].Block.PostFx.Count == 0, "each lane keeps its own chain");
            Check(four.All(c => c.CanMoveLeft == false && c.CanMoveRight == false && c.CanRemove), "amp chips have no move arrows");
            window.Width = 980;
            window.Height = 560;
            Render("small");
            var amp = vm.SelectedAmp!;
            vm.SelectAmpCommand.Execute(1);
            Check(vm.SelectedAmpSlot == 1 && vm.RigChips.Single(c => c.IsSelected).Block.AmpSlot == 1, "amp selector and dock agree");
            vm.ActivateBlockCommand.Execute(vm.RigChips.Single(c => c.IsAmp && c.Block.AmpSlot == amp.Slot));
            Check(vm.SelectedAmp == amp, "chain opens correct amp");
            Check(!window.FindControl<Grid>("CabTabPanel")!.IsVisible, "inactive workspaces collapsed");
            vm.SelectTabCommand.Execute("fx");
            Render("smallfx");
            vm.SelectTabCommand.Execute("cab");
            Render("smallcab");
            vm.SelectTabCommand.Execute("tuner");
            engine.Client.SimulateFrequency = 148; // D3, 14 cents sharp
            Pump(800); // the simulated audio runs at half speed
            Render("smalltuner");
            engine.Client.SimulateFrequency = 440;
            vm.SelectTabCommand.Execute("amp");
            window.Width = 1320;
            window.Height = 700;
            Render("compact");
            vm.SelectAmpCommand.Execute(1);
            Render("compact-a");
            vm.SelectTabCommand.Execute("fx");
            Render("compactfx");
            vm.SelectTabCommand.Execute("amp");
            window.Width = 1320;
            window.Height = 640;
            Render("short");
            // Worst case: a lane side full of pedals (chips stay on one line at the default width)
            var fillIds = new List<string>();
            for (int i = 0; i < 4; i++) fillIds.Add(engine.AddLaneFx(1, "Compressor", post: true)!);
            Pump();
            window.Width = 1320;
            window.Height = 760;
            Render("lanefull");
            window.Height = 1000;
            Render("tall");
            foreach (string id in fillIds) engine.RemoveFx(id);
            Pump();
            window.Width = 980;
            window.Height = 560;
            picker.Flyout.ShowAt(picker);
            Pump();
            // The rig was changed a lot since its preset: another one has to ask first
            Pump(500);
            Check(vm.HasChanges, "a changed rig is marked");
            string kept = vm.SelectedPreset!;
            void Answer(string button)
            {
                picker.Flyout.ShowAt(picker);
                Pump();
                factory.SelectedItem = "Test_METAL";
                Pump(400);
                var ask = window.OwnedWindows.OfType<MessageDialog>().Single();
                Check(!engine.IsPresetLoading && vm.SelectedPreset == kept, "asks before replacing changes");
                ask.FindControl<Button>(button)!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Pump(1200);
            }
            Answer("CancelButton");
            Check(vm.SelectedPreset == kept && vm.HasChanges, "cancel keeps the changed rig");
            Answer("DiscardButton");
            Check(vm.SelectedPreset == "Test_METAL" && !engine.IsPresetLoading, "factory load");
            Pump(600);
            Check(!vm.HasChanges, "a preset opens without changes");
            vm.SelectedAmp!.Bass!.NormalizedValue = .8;
            Pump(600);
            Check(vm.HasChanges, "one knob is a change");
            vm.SelectedAmp.Bass.NormalizedValue = .5;
            Pump(600);
            Check(!vm.HasChanges, "putting it back is not");
            vm.SelectTabCommand.Execute("amp");
            Render("single");
            Check(vm.AmpCount == 1 && vm.AmpRouting == "Single amp" &&
                  engine.GetChain("Amp1").Select(p => p.ID).SequenceEqual(LaneIds(vm.RigChips.First(c => c.IsAmp).Block)) &&
                  vm.RigChips.Where(c => c.IsAmp).All(c => c.Title == "AMP" && c.KindLabel == "AMPLIFIER"), "single amp lane");
            var deck = window.FindControl<Grid>("AmpTabPanel")!;
            var dial = deck.GetVisualDescendants().OfType<PeStalUI.Controls.Knob>().First(k => k.Label == "Gain" && k.IsEffectivelyVisible);
            var activeGain = vm.SelectedAmpCard!.AmpControls.First(p => p.Name == "Gain");
            dial.NormalizedValue = 0.62;
            Pump();
            Check(Math.Abs(activeGain.NormalizedValue - 0.62) < 0.01, "dial writes to active amp");
            var eqPower = deck.GetVisualDescendants().OfType<ToggleButton>()
                .First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Tone enabled");
            eqPower.IsChecked = false;
            Pump();
            Check(vm.SelectedToneCard!.Enabled == false && vm.SelectedToneCard.PowerLabel == "Bypassed", "Tone bypass");
            vm.SelectedToneCard.Enabled = true;
            var pedal = vm.RigChips.Single(c => c.IsFx && c.Title == "EQ-7");
            Check(pedal.Stage == RigChipStage.SharedPost, "legacy EQ-7 migrated to the shared output");
            vm.ActivateBlockCommand.Execute(pedal);
            Render("eq-small");
            var bands = window.GetVisualDescendants().OfType<Slider>().Where(s => s.IsEffectivelyVisible && s.Classes.Contains("eq-band")).ToArray();
            Check(bands.Length == 8 && Math.Abs(vm.SelectedFxCard!.BasicParameters[0].Parameter.Value - 7) < .01, "factory EQ migrated with seven bands plus volume");
            bands[0].SetCurrentValue(RangeBase.ValueProperty, .8);
            Pump();
            Check(Math.Abs(vm.SelectedFxCard!.BasicParameters[0].Parameter.Value - 9) < .01, "pedal fader writeback");
            vm.MoveBlockLeftCommand.Execute(vm.RigChips.Single(c => c.Block.FxPluginId == pedal.Block.FxPluginId));
            Pump();
            Check(vm.RigChips.First().IsAmp && vm.RigChips.Single(c => c.Block.FxPluginId == pedal.Block.FxPluginId).Stage == RigChipStage.SharedPost,
                "shared pedal does not cross into the amp group");
            engine.MoveFxTo(pedal.Block.FxPluginId!, FxTarget.SharedPre(0));
            Pump();
            Check(vm.RigChips.First().Title == "EQ-7" && vm.RigChips.First().Stage == RigChipStage.SharedPre, "pedal dragged to the shared input");
            window.Width = 1320;
            window.Height = 780;
            Render("eq");
            vm.SetFxCategoryCommand.Execute("Captures");
            vm.EffectSearch = "";
            Check(vm.FilteredEffectPlugins.Contains("NAM") && vm.FilteredEffectPlugins.Contains("NAMMulti") &&
                  vm.FilteredEffectPlugins.All(n => n is "NAM" or "NAMMulti"), "captures category");
            vm.SetFxCategoryCommand.Execute("All");
            Check(vm.FilteredEffectPlugins.Contains("NAM") && vm.FilteredEffectPlugins.Contains("Delay") &&
                  !vm.FilteredEffectPlugins.Contains("Cabinet") && !vm.FilteredEffectPlugins.Contains("AmpTone") &&
                  !vm.FilteredEffectPlugins.Contains("Level") && !vm.FilteredEffectPlugins.Contains("MicSim") &&
                  !vm.FilteredEffectPlugins.Contains("VstHost"), "library hides rig-internal plugins");
            vm.SetFxCategoryCommand.Execute("Time");
            vm.EffectSearch = "";
            Check(vm.FilteredEffectPlugins.Contains("Shimmer") && vm.FilteredEffectPlugins.Contains("Spring") &&
                  vm.FilteredEffectPlugins.Contains("ConvoReverb"), "time category has Shimmer, Spring and ConvoReverb");
            vm.SetFxCategoryCommand.Execute("Drive");
            Check(vm.FilteredEffectPlugins.Contains("Distortion"), "drive category has Distortion");
            vm.SetFxCategoryCommand.Execute("Modulation");
            Check(vm.FilteredEffectPlugins.Contains("Octave"), "modulation category has Octave");
            string? shimmerId = engine.AddFx("Shimmer");
            string? springId = engine.AddFx("Spring");
            string? distortId = engine.AddFx("Distortion");
            string? octaveId = engine.AddFx("Octave");
            Pump();
            Check(shimmerId != null && springId != null && distortId != null && octaveId != null &&
                  vm.FxCards.Any(c => c.Name == "Shimmer") && vm.FxCards.Any(c => c.Name == "Spring") &&
                  vm.FxCards.Any(c => c.Name == "Distortion") && vm.FxCards.Any(c => c.Name == "Octave"),
                  "Shimmer, Spring, Distortion and Octave instantiate");
            foreach (string? added in new[] { shimmerId, springId, distortId, octaveId })
                if (added != null) engine.RemoveFx(added);
            Pump();
            Check(vm.FxCards.All(c => c.Name is not ("Shimmer" or "Spring" or "Distortion" or "Octave")), "new effects removed cleanly");

            // A file drop always owns a new effect. Verify every amp by id and selected capture.
            var ampState = vm.Amps.Select(a => (a.AmpCard?.Id, a.AmpCard?.CaptureName, a.CabCard?.IrName)).ToArray();
            foreach (string effect in new[] { "Fuzz", "Distortion", "SimpleGate", "NoiseGate", "Reverb" })
            {
                vm.AddLibraryPedal(effect, FxTarget.SharedPre(0));
                var addedCard = vm.SelectedFxCard!;
                Check(addedCard.Name == effect && addedCard.Role == "Fx" && engine.TargetOf(addedCard.Id) ==
                      FxTarget.SharedPre(0), effect + " library drag creates a movable effect");
                engine.RemoveFx(addedCard.Id);
            }
            if (Environment.GetEnvironmentVariable("PESTAL_TEST_MODELS") is { } testModels)
            {
                string namTest = Path.Combine(testModels, "Drive.nam");
                string aidaTest = Path.Combine(testModels, "Fuzz.aidax");
                string otherTest = Path.Combine(testModels, "other", "Drive.nam");
                string badTest = Path.Combine(testModels, "broken.json");
                int cleanCount = vm.FxCards.Count;
                int laneSlot = vm.SelectedAmpSlot;
                vm.SelectTabCommand.Execute("amp");
                vm.ImportDroppedFiles(new[] { namTest, badTest, aidaTest }, FxTarget.LanePre(laneSlot, 0));
                Pump(300);
                var captured = vm.FxCards.Where(c => c.Role == "Fx" && c.Category == "Pedal" &&
                    c.CaptureName?.StartsWith(AssetImport.PedalPrefix) == true)
                    .OrderBy(c => engine.TargetOf(c.Id)?.Index).ToArray();
                Check(vm.FxCards.Count == cleanCount + 2 && captured.Length == 2 &&
                      captured[0].PedalTitle == "Drive" && captured[1].PedalTitle == "Fuzz" &&
                      engine.TargetOf(captured[0].Id) == FxTarget.LanePre(laneSlot, 0) &&
                      engine.TargetOf(captured[1].Id) == FxTarget.LanePre(laneSlot, 1),
                      "NAM and AIDA-X stay in drop order and broken JSON leaves no block");
                vm.ImportDroppedFiles(new[] { namTest, otherTest }, FxTarget.SharedPost(0));
                Pump(300);
                var copies = vm.FxCards.Where(c => c.Category == "Pedal" && engine.TargetOf(c.Id)?.Zone == FxZone.SharedPost).ToArray();
                Check(copies.Length == 2 && copies.Any(c => c.CaptureName == AssetImport.PedalPrefix + "Drive" && c.Id != captured[0].Id) &&
                      copies.Any(c => c.PedalTitle == "Drive (2)"), "identical copies reuse files and different contents get unique names");
                Check(vm.SelectedAmpCard!.Model!.AmpChoices.All(s => !AssetImport.IsPedalModel(s)), "pedal models hidden from amp list");
                engine.MoveFxTo(captured[0].Id, FxTarget.LanePost(laneSlot, 0));
                Check(engine.TargetOf(captured[0].Id) == FxTarget.LanePost(laneSlot, 0), "capture pedal moves to POST");
                foreach (var c in captured.Concat(copies)) engine.RemoveFx(c.Id);
                Check(vm.FxCards.Count == cleanCount, "imported pedals removed cleanly");
            }
            vm.SelectTabCommand.Execute("fx");
            vm.SelectedFxDestination = vm.FxDestinations.Single(d => d.Key == "shared-post");
            int beforeReverb = vm.FxCards.Count;
            string? cabIrBefore = vm.SelectedAmp!.CabCard!.IrName;
            string reverbWav = Path.Combine(Path.GetTempPath(), "PeStalHarnessRevIR.wav");
            WriteTestWav(reverbWav);
            vm.IsFileDragOver = true;
            Check(vm.ShowReverbDropHint, "ConvoReverb shows the reverb drop hint");
            vm.ImportDroppedFiles(new[] { reverbWav });
            Pump(300);
            Check(vm.SelectedFxCard?.IsConvoReverb == true && vm.FxCards.Count == beforeReverb + 1 &&
                  engine.TargetOf(vm.SelectedFxCard.Id)?.Zone == FxZone.SharedPost, "WAV drop adds a convolution pedal");
            Check(vm.Amps.Select(a => (a.AmpCard?.Id, a.AmpCard?.CaptureName, a.CabCard?.IrName)).SequenceEqual(ampState),
                  "all amp identities, models and cabs survived pedal imports");
            string engineReverbFile = Path.Combine(engine.Client.PluginPath, "Reverb", "PeStalHarnessRevIR.wav");
            string userReverbFile = Path.Combine(AudioService.SettingsFolder, "ReverbIRs", "PeStalHarnessRevIR.wav");
            Check(File.Exists(engineReverbFile) && File.Exists(userReverbFile), "reverb IR copied into the engine Reverb folder");
            string reverbIrName = Path.GetFileNameWithoutExtension(reverbWav);
            Check(vm.SelectedFxCard!.IrName == reverbIrName &&
                  vm.SelectedFxCard.Impulse?.SelectedChoice == reverbIrName &&
                  vm.DropMessage.Contains(reverbIrName),
                  $"reverb IR selected on the ConvoReverb card (card={vm.SelectedFxCard?.Name} ir='{vm.SelectedFxCard?.IrName}' " +
                  $"sel='{vm.SelectedFxCard?.Impulse?.SelectedChoice}' n={vm.SelectedFxCard?.Impulse?.ChoiceValues.Count} msg='{vm.DropMessage}')");
            Check(vm.SelectedAmp!.CabCard!.IrName == cabIrBefore, "cabinet IR untouched by a reverb IR drop");
            vm.IsFileDragOver = false;
            Check(!vm.ShowReverbDropHint, "reverb drop hint clears");
            string? convoId = vm.SelectedFxCard!.Id;
            File.Delete(engineReverbFile);
            File.Delete(userReverbFile);
            File.Delete(reverbWav);
            engine.RescanFiles("Reverb");
            engine.RemoveFx(convoId);
            Pump();
            vm.SelectTabCommand.Execute("fx");
            vm.SetFxCategoryCommand.Execute("Time");
            vm.EffectSearch = "delay";
            Check(vm.FilteredEffectPlugins.Contains("Delay"), "category and search");
            vm.EffectSearch = "no such pedal";
            Check(vm.NoFilteredEffects, "empty effect search");
            var library = new CaptureLibraryWindow(vm)
            {
                ShowInTaskbar = false, ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Position = new PixelPoint(-5000, -5000)
            };
            library.Show();
            Pump();
            library.FindControl<TextBox>("FilterBox")!.Text = "definitely no such model";
            Pump();
            Check(library.FindControl<ListBox>("CaptureList")!.ItemCount == 0 &&
                  !library.FindControl<Button>("UseSelected")!.IsEnabled, "capture library search");
            library.Close();

            // The other windows show all they have too
            foreach (var (name, other) in new (string, Window)[] { ("midi", new MidiMapWindow(vm)), ("audio", new AudioSettingsWindow(audio)) })
            {
                (other.ShowInTaskbar, other.ShowActivated) = (false, false);
                (other.WindowStartupLocation, other.Position) = (WindowStartupLocation.Manual, new PixelPoint(-5000, -5000));
                other.Show();
                Pump();
                var blocks = other.FindControl<ComboBox>("BlockBox");
                for (int i = 0; i < Math.Max(1, blocks?.ItemCount ?? 0); i++)
                {
                    if (blocks != null) blocks.SelectedIndex = i;
                    Pump(60);
                    foreach (var scroll in other.GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.FindAncestorOfType<TextBox>() == null))
                        Check(scroll.Extent.Height <= scroll.Viewport.Height + 1 && scroll.Extent.Width <= scroll.Viewport.Width + 1, $"{name} window fits {i}");
                }
                if (args.Length > 0)
                {
                    using var bmp = new RenderTargetBitmap(PixelSize.FromSize(other.ClientSize, 1));
                    bmp.Render(other);
                    bmp.Save(Path.Combine(args[0], name + ".png"));
                }
                other.Close();
            }
            vm.ShowHelpCommand.Execute(null);
            Render("help");
            vm.CloseHelpCommand.Execute(null);

            // ---- Phase B/C factory tones: new-format presets with lane pedals and the new effects ----
            void LoadFactoryTone(string tone)
            {
                picker.Flyout.ShowAt(picker);
                Pump();
                engine.Session.Settle(); // Nothing to keep: don't ask
                factory.SelectedItem = "Test_" + tone;
                Pump(1200);
                Check(vm.SelectedPreset == "Test_" + tone && !engine.IsPresetLoading, "factory tone " + tone + " loads");
            }
            LoadFactoryTone("DISTORT");
            var distortLane = vm.RigChips.First(c => c.IsAmp).Block;
            Check(distortLane.PreFx.Count == 1 &&
                  engine.Client.PluginFactory.GetPlugin(distortLane.PreFx[0])?.Name == "Distortion" &&
                  engine.GetChain("Amp1").Select(p => p.ID).SequenceEqual(LaneIds(distortLane)) &&
                  vm.Amps.First().PrePedals.Any(c => c.Name == "Distortion"),
                  "DISTORT runs Distortion before the amp inside its lane");
            LoadFactoryTone("LEADAMBIENT");
            Check(vm.RigChips.Any(c => c.IsFx && c.Title == "Shimmer") && vm.RigChips.Any(c => c.IsFx && c.Title == "Delay") &&
                  vm.RigChips.Where(c => c.IsFx).All(c => c.Stage == RigChipStage.SharedPost),
                  "LEADAMBIENT has Delay and Shimmer after the amp");
            LoadFactoryTone("SPRING");
            Check(vm.RigChips.Any(c => c.IsFx && c.Title == "Spring"), "SPRING adds the spring tank");
            LoadFactoryTone("OCTAVE");
            Check(vm.RigChips.Any(c => c.IsFx && c.Title == "Octave" && c.Stage == RigChipStage.SharedPre) &&
                  vm.RigChips.Any(c => c.IsFx && c.Title == "Delay" && c.Stage == RigChipStage.SharedPost),
                  "OCTAVE puts the octave pedal before the amp");
            LoadFactoryTone("METAL"); // restore the single-amp rig the measurements below expect
            Check(!vm.Tuner.IsActive, "detector stops on leaving tuner");
            var tuner = new TunerViewModel();
            tuner.Update(440);
            Check(tuner.NoteName == "A" && tuner.Octave == 4 && tuner.InTune && tuner.CentsText == "0 cents", "A4 readout");
            tuner.Update(0);
            Check(!tuner.HasSignal, "tuner silence");

            tuner.TuningIndex = Array.IndexOf(tuner.Tunings, "Drop D");
            tuner.Update(82.407f);
            Check(tuner.NoteName == "D" && !tuner.InTune && tuner.CentsText.StartsWith("+200"), "drop D guides E2 down");
            tuner.Update(73.416f);
            Check(tuner.InTune && tuner.Octave == 2, "drop D recognizes D2");
            tuner.TuningIndex = Array.IndexOf(tuner.Tunings, "E Standard");
            tuner.Update(82.407f);
            Check(tuner.InTune && tuner.NoteName == "E", "standard recognizes E2");
            tuner.TuningIndex = 0;
            tuner.Update(440, .016);
            for (int i = 0; i < 8; i++) tuner.Update(446, .016); // +23.4 cents
            Check(Math.Abs(tuner.Cents - 23.4) < 2, $"needle follows within 130 ms ({tuner.Cents:F1})");
            tuner.Update(453.5f, .016); // +52 cents: between A and Bb
            Check(tuner.NoteName == "A", "a note between two does not flicker");
            tuner.Update(466.2f, .016);
            Check(tuner.NoteName == "Bb" && tuner.InTune, "a new note shows at once");

            // ---- offline measurements on the real engine ----
            engine.Client.StopSimulateAudio = true;
            Check(clock.Join(2000), "exclusive offline audio driver");
            var ampUnit = vm.SelectedAmp!;
            var fx = vm.FxCards.Single(c => c.Name == "EQ-7");
            fx.Enabled = false;
            ampUnit.CabCard!.Enabled = false;
            ampUnit.Gain!.Parameter.Value = 0;
            ampUnit.Master!.Parameter.Value = 0;
            ampUnit.Level!.Parameter.Value = 0;
            double emptyReference = Measure(engine, 440);
            ampUnit.Gain.Parameter.Value = 24;
            Check(Math.Abs(Measure(engine, 440) - emptyReference) < .01, "empty single amp cannot boost dry audio");
            ampUnit.Gain.Parameter.Value = 0;
            ampUnit.AmpCard!.Model!.SelectedChoice = "Unity";
            ampUnit.AmpCard.Enabled = true;
            Pump(100);
            var controls = new[] { ampUnit.Gain!, ampUnit.Bass!, ampUnit.Middle!, ampUnit.Treble!, ampUnit.Presence!, ampUnit.Master! };
            double[] frequencies = { 440, 60, 700, 2400, 9000, 440 };
            for (int i = 0; i < controls.Length; i++)
            {
                var control = controls[i];
                double baseline = Measure(engine, frequencies[i]);
                control.Parameter.Value = 6;
                double change = Measure(engine, frequencies[i]) - baseline;
                control.Parameter.Value = 0;
                Check(change > 5 && change < 7, $"{control.Name} at {frequencies[i]} Hz measured {change:F2} dB");
            }
            double dry = Measure(engine, 100);
            vm.Tuner.SetActive(true);
            Check(Math.Abs(Measure(engine, 100) - dry) < .05, "tuning keeps audio audible");
            vm.Tuner.SetActive(false);
            foreach (var band in fx.BasicParameters) band.Parameter.Value = 0;
            fx.BasicParameters[0].Parameter.Value = 6;
            fx.Enabled = true;
            double boostAt100 = Measure(engine, 100) - dry;
            Check(boostAt100 > 5 && boostAt100 < 7, $"EQ-7 100 Hz measured {boostAt100:F2} dB");
            fx.Enabled = false;
            Check(Math.Abs(Measure(engine, 100) - dry) < .05, "pedal bypass restores reference");
            var namModel = ampUnit.AmpCard!.Model!;
            if (namModel.ChoiceValues.Contains("BE100 (Amp DI)"))
            {
                ampUnit.AmpCard.Enabled = false;
                double clean = Measure(engine, 440);
                namModel.SelectedChoice = "BE100 (Amp DI)";
                ampUnit.AmpCard.Enabled = true;
                Pump(800);
                double loaded = Measure(engine, 440);
                Check(Math.Abs(loaded - clean) > .1, $"BE100 signal differs from bypass by {loaded-clean:F2} dB");
                ampUnit.Master!.Parameter.Value = -6;
                double attenuated = Measure(engine, 440);
                Check(Math.Abs(attenuated - loaded + 6) < .25, "Master attenuates a loaded capture by 6 dB");
            }

            // ---- per-lane routing on the real engine ----
            // Two identical linear lanes (unity captures and cabinets bypassed): shared input feeds both, a lane pedal
            // only its own lane, shared output processes the mix once.
            ampUnit.AmpCard.Model!.SelectedChoice = "Unity";
            ampUnit.AmpCard.Enabled = true;
            ampUnit.CabCard.Enabled = false;
            ampUnit.Gain!.Parameter.Value = 18;
            ampUnit.Master!.Parameter.Value = -12;
            vm.AddAmpCommand.Execute(null);
            Pump(800); // the simulated audio runs at half speed
            Check(vm.AmpCount == 2, "second lane for the audio checks");
            var unitA = vm.Amps.First(a => a.Slot == 1);
            var unitB = vm.Amps.First(a => a.Slot == 2);
            Check(Math.Abs(unitB.Gain!.Parameter.Value - 18) < .01 && Math.Abs(unitB.Master!.Parameter.Value + 12) < .01,
                  "new parallel capture keeps the driven amp's input and output gain");
            unitA.Gain!.Parameter.Value = unitB.Gain!.Parameter.Value = 0;
            unitA.Master!.Parameter.Value = unitB.Master!.Parameter.Value = 0;
            unitA.AmpCard!.Model!.SelectedChoice = "Unity";
            unitB.AmpCard!.Model!.SelectedChoice = "Unity";
            unitA.AmpCard.Enabled = true;
            unitB.AmpCard.Enabled = true;
            unitB.CabCard!.Enabled = false;
            unitB.Bass!.NormalizedValue = unitA.Bass!.NormalizedValue;
            unitB.Middle!.NormalizedValue = unitA.Middle!.NormalizedValue;
            unitB.Treble!.NormalizedValue = unitA.Treble!.NormalizedValue;
            unitB.Presence!.NormalizedValue = unitA.Presence!.NormalizedValue;
            unitA.Level!.Parameter.Value = 0;
            unitB.Level!.Parameter.Value = 0;
            double bothLanes = Measure(engine, 440);
            unitB.AmpCard.Enabled = false;
            double onlyA = Measure(engine, 440);
            Check(Math.Abs(bothLanes - onlyA - 6.0206) < .05, "disabled parallel amp contributes no dry signal");
            unitB.AmpCard.Enabled = true;
            unitB.Level.Parameter.Value = -40;
            double mutedB = Measure(engine, 440);
            double laneSum = bothLanes - mutedB;
            Check(Math.Abs(laneSum - 20 * Math.Log10(2.0 / 1.01)) < 0.2, $"two equal lanes sum {laneSum:F2} dB over one");
            string? boostB = engine.AddLaneFx(2, "Boost", post: false);
            var boostGain = boostB == null ? null : engine.Client.PluginFactory.GetPlugin(boostB)?.GetParameter("Gain");
            Check(boostGain != null, "lane boost created");
            boostGain!.Value = 20;
            double mutedWithLaneBEffect = Measure(engine, 440);
            double leak = mutedWithLaneBEffect - mutedB;
            Check(Math.Abs(leak) < 1.0, $"lane B pedal leaves muted lane B alone ({leak:F2} dB)");
            unitB.Level.Parameter.Value = 0;
            double boostedB = Measure(engine, 440);
            double laneBGain = boostedB - bothLanes;
            Check(Math.Abs(laneBGain - 20 * Math.Log10(11.0 / 2.0)) < 0.3, $"lane B pedal boosts lane B by {laneBGain:F2} dB");
            engine.MoveFxTo(boostB!, FxTarget.SharedPre(0));
            Pump(200);
            double sharedPre = Measure(engine, 440);
            double preGain = sharedPre - bothLanes;
            Check(Math.Abs(preGain - 20) < 0.3, $"shared input pedal boosts every lane once ({preGain:F2} dB)");
            engine.MoveFxTo(boostB!, FxTarget.SharedPost(0));
            Pump(200);
            double sharedPost = Measure(engine, 440);
            Check(Math.Abs(sharedPost - sharedPre) < 0.05, "shared output pedal processes the mix once");
            engine.MoveFxTo(boostB!, FxTarget.LanePost(1, 0));
            Pump(200);
            double laneAPost = Measure(engine, 440);
            double laneAGain = laneAPost - bothLanes;
            Check(Math.Abs(laneAGain - 20 * Math.Log10(11.0 / 2.0)) < 0.3, $"lane A pedal boosts lane A only ({laneAGain:F2} dB)");
            engine.RemoveFx(boostB!);
            Pump(200);
            Check(Math.Abs(Measure(engine, 440) - bothLanes) < 0.05, "removing the lane pedal restores the mix");

            // B4/G6: a lane mic (MicSim inside the lane chain, after the cabinet) colours that lane only
            string? micA = engine.AddAmpMic(1);
            Pump(200);
            Check(micA != null && !engine.CanAddAmpMic(1) && engine.AddAmpMic(1) == null, "one mic per lane");
            Check(engine.GetChain("Split1").Any(p => p.ID == micA) &&
                  engine.GetChain("Branch1").All(p => p.ID != micA), "lane mic emitted inside its own chain");
            var micPlugin = engine.Client.PluginFactory.GetPlugin(micA!);
            Check(micPlugin != null, "lane mic instance exists");
            double withMic = Measure(engine, 440);
            micPlugin!.Enabled = false;
            double micOff = Measure(engine, 440);
            Check(Math.Abs(micOff - bothLanes) < 0.05, "bypassed lane mic is the dry cabinet");
            Check(Math.Abs(withMic - micOff) > 0.05, $"lane A mic colours lane A ({withMic - micOff:F2} dB)");
            unitA.Level!.Parameter.Value = -40;
            double laneBAlone = Measure(engine, 440);
            micPlugin.Enabled = true;
            double laneBWithMicA = Measure(engine, 440);
            Check(Math.Abs(laneBWithMicA - laneBAlone) < 0.05, $"lane A mic leaves lane B alone ({laneBWithMicA - laneBAlone:F2} dB)");
            unitA.Level.Parameter.Value = 0;
            micPlugin.Enabled = false;
            engine.RemoveFx(micA!);
            Pump(200);
            Check(engine.Client.PluginFactory.GetPlugin(micA!) == null && Math.Abs(Measure(engine, 440) - bothLanes) < 0.05,
                  "removing the lane mic restores the mix");

            foreach (string pedalName in vm.AddablePlugins.Where(name => name is not "NAM" and not "NAMMulti" and not "Cabinet" and not "Level" and not "AmpTone" and not "Input" and not "Master" and not "Tuner" and not "Metronome" and not "VstHost" and not "AudioFilePlayer" and not "AudioFileRecorder" and not "MicSim"))
            {
                string? pedalId = engine.AddPedal(pedalName, FxTarget.SharedPre(int.MaxValue));
                var card = pedalId == null ? null : vm.FxCards.FirstOrDefault(c => c.Id == pedalId);
                Check(card != null && card.BasicParameters.Count + card.AdvancedParameters.Count > 0, pedalName + " exposes controls");
                if (card == null) continue;
                foreach (var parameter in card.BasicParameters.Concat(card.AdvancedParameters).Where(p => p.IsKnob && !p.IsOutput))
                {
                    float originalValue = parameter.Parameter.Value;
                    string opening = parameter.PedalReading!;
                    parameter.NormalizedValue = 0;
                    string lowest = parameter.PedalReading!;
                    parameter.NormalizedValue = 1;
                    Console.WriteLine($"SCALE {pedalName} | {parameter.PanelLabel} | {lowest} .. {parameter.PedalReading} | {opening}");
                    parameter.Parameter.Value = originalValue;
                    if (pedalName is "Screamer" or "Distortion" or "Fuzz" && parameter.Name == "Level")
                        Check((lowest, opening, parameter.PedalReading) == ("0", "5", "5"), pedalName + " level opens at noon on a 0-10 scale");
                    if (parameter.Name == "Tone")
                    {
                        parameter.NormalizedValue = 0.5;
                        Check(parameter.PedalReading == "5", pedalName + " tone uses the pedal scale");
                        if (pedalName == "Screamer")
                            Check(Math.Abs(parameter.Parameter.Value - 1000) < 50 && parameter.Description.Contains($"{parameter.Parameter.Value:0} Hz"), "Screamer tone at noon is the original cutoff");
                    }
                    if (parameter.Name == "FBack" || (pedalName == "Delay" && parameter.Name == "Mix"))
                    {
                        parameter.NormalizedValue = 1;
                        Check(parameter.PedalReading == (parameter.Name == "FBack" ? "95%" : "10"), pedalName + " coefficient ceiling");
                    }
                    if (card.IsGraphicPedal)
                        Check(parameter.PedalReading!.EndsWith(" dB"), pedalName + " band and volume units");
                    double changed = originalValue < (parameter.Parameter.MinValue + parameter.Parameter.MaxValue) / 2f ? 0.72 : 0.28;
                    parameter.NormalizedValue = changed;
                    parameter.RefreshValue();
                    Check(Math.Abs(parameter.NormalizedValue - changed) < 0.015, pedalName + " " + parameter.Name + " responds");
                    parameter.Parameter.Value = originalValue;
                    parameter.RefreshValue();
                }
                engine.RemoveFx(pedalId);
                Check(!vm.FxCards.Any(c => c.Id == pedalId), pedalName + " removes cleanly after parameter check");
            }
            // IN and OUT sit against the chain, which gets smaller once it no longer fits between them
            var dock = window.FindControl<PeStalUI.Controls.ChainDock>("ChainDock")!;
            var viewport = window.FindControl<Viewbox>("ChainViewport")!;
            foreach (var old in vm.RigChips.Where(c => c.IsFx).ToList()) engine.RemoveFx(old.Block.FxPluginId!);
            while (vm.AmpCount > 1) engine.RemoveAmp(vm.RigChips.Last(c => c.IsAmp).Block);
            for (int blocks = 0; blocks <= 12; blocks++)
            {
                if (blocks > 0) engine.AddPedal(blocks % 2 == 0 ? "Boost" : "Delay", blocks % 3 == 0 ? FxTarget.SharedPre(0) : FxTarget.SharedPost(99));
                Pump(120);
                panel = window.GetVisualDescendants().OfType<PeStalUI.Controls.RoutingPanel>().Single();
                Rect In(Visual v) => new Rect(v.Bounds.Size).TransformToAABB(v.TransformToVisual(dock)!.Value);
                Rect start = In(dock.Children[0]), end = In(dock.Children[2]);
                bool smaller = viewport.Bounds.Width < panel.Bounds.Width - 1;
                double before = panel.Children.Min(c => In(c).Left) - start.Right, after = end.Left - panel.Children.Max(c => In(c).Right);
                Check(start.Left >= -1 && end.Right <= dock.Bounds.Width + 1 && start.Right <= end.Left, $"IN and OUT on screen with {blocks} pedals");
                Check((smaller && before > -1 && after > -1) || (Math.Abs(before - 20) < 2 && Math.Abs(after - 20) < 2), $"IN and OUT against the chain with {blocks} pedals");
            }
            Render("long-chain");
            foreach (var old in vm.RigChips.Where(c => c.IsFx).ToList()) engine.RemoveFx(old.Block.FxPluginId!);

            // Every page at every window size, with one amp and with four, and the pedals with the most to show
            bool all = args.Contains("--all-pedals");
            var pedals = vm.AddablePlugins.Where(n => all || n is "Delay" or "ConvoReverb" or "BEQ-7" or "NAMMulti" or "AutoWah" or "Boost").ToArray();
            vm.EffectSearch = "";
            vm.SetFxCategoryCommand.Execute("All");
            foreach (int amps in new[] { 1, 4 })
            {
                while (vm.AmpCount < amps) vm.AddAmpCommand.Execute(null);
                vm.SelectAmpCommand.Execute(1);
                foreach (var (width, height) in new[] { (980, 560), (1260, 620), (1346, 672), (1320, 780), (1900, 980) })
                {
                    (window.Width, window.Height) = (width, height);
                    string at = $"fit-{amps}-{width}x{height}-";
                    vm.SelectTabCommand.Execute("amp");
                    Render(at + "amp");
                    vm.SelectTabCommand.Execute("cab");
                    Render(at + "cab");
                    if (!vm.HasMicSim) vm.AddMicSimCommand.Execute(null);
                    Render(at + "mics");
                    vm.RemoveMicSimCommand.Execute(null);
                    vm.SelectTabCommand.Execute("tuner");
                    Render(at + "tuner");
                    vm.SelectTabCommand.Execute("fx");
                    foreach (string name in pedals)
                    {
                        string id = engine.AddPedal(name, FxTarget.SharedPost(0))!;
                        Pump(50);
                        vm.ActivateBlockCommand.Execute(vm.RigChips.Single(c => c.Block.FxPluginId == id));
                        Render(at + name);
                        engine.RemoveFx(id);
                    }
                }
            }
            while (vm.AmpCount > 1) engine.RemoveAmp(vm.RigChips.Last(c => c.IsAmp).Block);
            (window.Width, window.Height) = (1320, 780);

            // Tempo
            var tap = new TapTempo();
            Check(tap.Tap(10) == null && Math.Abs(tap.Tap(10.5)!.Value - 120) < .01 && Math.Abs(tap.Tap(11.1)!.Value - 109.09) < .01 &&
                  tap.Tap(20) == null, "tap tempo averages and starts again after a pause");
            vm.Tempo = 100;
            string delayPedal = engine.AddPedal("Delay", FxTarget.SharedPost(0))!;
            var time = vm.FxCards.Single(c => c.Id == delayPedal).BasicParameters.Single(p => p.Name == "Delay");
            Check(time.CanSync && !time.IsSynced && time.SyncLabel == "♪", "delay time can follow the tempo");
            time.SyncCommand.Execute("1/8.");
            Check(time.IsSynced && time.SyncLabel == "1/8." && Math.Abs(time.Parameter.Value - 450) < .1, "dotted eighth at 100 BPM");
            vm.Tempo = 120;
            Pump(300);
            Check(time.IsSynced && Math.Abs(time.Parameter.Value - 375) < .1 && time.PedalReading == "375 ms", "a tempo change moves the synced time, not the sync");
            time.NormalizedValue = .5;
            Check(!time.IsSynced && Math.Abs(time.NormalizedValue - .5) < .01, "turning the knob leaves the tempo");

            // Snapshots keep what follows the tempo, and the tempo with it
            float freeTime = time.Parameter.Value;
            var free = RigSnapshotService.Capture(vm);
            vm.Tempo = 100;
            time.SyncCommand.Execute("1/8.");
            var synced = JsonSerializer.Deserialize<RigSnapshot>(JsonSerializer.Serialize(RigSnapshotService.Capture(vm)))!;
            vm.Tempo = 140;
            RigSnapshotService.Apply(free, vm);
            Check(!time.IsSynced && Math.Abs(time.Parameter.Value - freeTime) < .1 && vm.Tempo == 140, "a snapshot with a free time leaves the tempo alone");
            vm.Tempo = 90;
            Check(Math.Abs(time.Parameter.Value - freeTime) < .1, "a time recalled as free stays free when the tempo changes");
            RigSnapshotService.Apply(synced, vm);
            Check(time.IsSynced && time.SyncLabel == "1/8." && vm.Tempo == 100 && Math.Abs(time.Parameter.Value - 450) < .1, "a snapshot recalls the note value and its tempo");
            vm.Tempo = 120;
            Check(Math.Abs(time.Parameter.Value - 375) < .1, "a recalled note value still follows the tempo");
            RigSnapshotService.Apply(free, vm, restoreTempo: true);
            Check(!time.IsSynced && vm.Tempo == 120, "undoing a preview brings back the tempo");
            engine.RemoveFx(delayPedal);

            if (Environment.GetEnvironmentVariable("PESTAL_TEST_MODELS") != null)
            {
                // Files are remembered by name: adding one moves every position after it
                string namFolder = Path.Combine(engine.Client.PluginPath, "NAM");
                var head = vm.Amps[0].AmpCard!;
                File.Copy(Path.Combine(namFolder, "Unity.nam"), Path.Combine(namFolder, "Mine.nam"), true);
                head.RescanFiles();
                head.Model!.SelectedChoice = "Mine";
                Pump();
                var remembered = RigSnapshotService.Capture(vm);
                File.Copy(Path.Combine(namFolder, "Unity.nam"), Path.Combine(namFolder, "Before.nam"), true);
                head.RescanFiles();
                head.Model.SelectedChoice = "Unity";
                RigSnapshotService.Apply(remembered, vm);
                Check(head.CaptureName == "Mine", "a snapshot finds its capture after the library changes");

                string presets = Path.Combine(engine.Client.PluginPath, "Presets");
                File.WriteAllText(Path.Combine(presets, "Test_Missing"), File.ReadAllText(Path.Combine(presets, "Test_Base"))
                    .Replace("EndProgram", "SetParam NAM Model \"Gone\"\nEndProgram"));
                Check(engine.MissingFiles("Test_Missing").Count == 0, "a capture is not missing while the amp has one");
                head.Model.Parameter.Value = -1;
                Check(engine.MissingFiles("Test_Missing").SequenceEqual(new[] { "Gone" }), "a preset names the capture it could not load");
            }

            Check(overflow.Count == 0, "every screen fits " + string.Join(", ", overflow));
            ProbeAudio(engine);
            Console.WriteLine("PASS interface checks complete");
        }
        finally
        {
            engine.Client.StopSimulateAudio = true;
            clock.Join(1000);
            window.Close();
        }
    }
}
