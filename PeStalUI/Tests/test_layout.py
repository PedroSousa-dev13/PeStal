"""Presentation contract: python -m unittest discover -s PeStalUI/Tests."""

import unittest
import xml.etree.ElementTree as ET
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
XAML = '{https://github.com/avaloniaui}'


class RackLayoutTests(unittest.TestCase):
    def setUp(self):
        self.xaml = (ROOT / 'Views' / 'MainWindow.axaml').read_text(encoding='utf-8')
        self.window = ET.parse(ROOT / 'Views' / 'MainWindow.axaml').getroot()
        self.app = (ROOT / 'App.axaml').read_text(encoding='utf-8')
        self.vm = (ROOT / 'ViewModels' / 'MainViewModel.cs').read_text(encoding='utf-8')
        self.code = (ROOT / 'Views' / 'MainWindow.axaml.cs').read_text(encoding='utf-8')

    def panel_chunk(self, panel_name):
        start = self.xaml.index(f'x:Name="{panel_name}"')
        following = self.xaml.find('x:Name="', start + len(panel_name) + 10)
        return self.xaml[start:following] if following > 0 else self.xaml[start:]

    # ---- shell / navigation ----

    def test_four_page_top_navigation_without_sidebar(self):
        navs = [e for e in self.window.iter() if e.get('Classes') == 'nav']
        self.assertEqual(len(navs), 4)
        self.assertEqual([n.get('CommandParameter') for n in navs], ['amp', 'cab', 'fx', 'tuner'])
        self.assertNotIn('ColumnDefinitions="176,*"', self.xaml)
        self.assertNotIn('175', self.xaml)
        self.assertIn('IsAmpTab', self.xaml)
        self.assertIn('IsCabTab', self.xaml)
        self.assertIn('IsFxTab', self.xaml)
        self.assertIn('IsTunerTab', self.xaml)
        self.assertNotIn('IsPracticeTab', self.xaml)

    def test_workspace_pages_share_a_page_header(self):
        for panel in ('AmpTabPanel', 'CabTabPanel', 'FxTabPanel', 'TunerTabPanel'):
            with self.subTest(panel=panel):
                chunk = self.panel_chunk(panel)
                self.assertIn('Classes="workspace-title"', chunk)
                self.assertRegex(chunk, r'Classes="page-subtitle(?: [^"]*)?"')
                self.assertNotIn('Classes="faceplate-band"', chunk)
                self.assertNotIn('Classes="rig-shell"', chunk)
        self.assertNotIn('ToneTabPanel', self.xaml)
        self.assertNotIn('PracticeTabPanel', self.xaml)
        self.assertNotIn('Classes="faceplate-band"', self.xaml)
        for style in ('TextBlock.workspace-title', 'TextBlock.page-subtitle', 'Button.segment',
                      'TextBlock.eyebrow', 'TextBlock.section-title',
                      'Button.library-item', 'Border.chain-chip', 'Border.chain-end'):
            with self.subTest(style=style):
                self.assertIn(style, self.app)
        self.assertNotIn('Border.faceplate-band', self.app)

    def test_pages_fill_the_viewport_and_still_scroll_when_short(self):
        self.assertIn('MinHeight="{Binding $parent[ScrollViewer].Bounds.Height}"', self.xaml)
        for panel in ('AmpTabPanel', 'CabTabPanel', 'FxTabPanel', 'TunerTabPanel'):
            with self.subTest(panel=panel):
                self.assertRegex(self.panel_chunk(panel), r'RowDefinitions="[^"]*\*[^"]*"')

    def test_patchbay_is_docked_below_the_workspace(self):
        self.assertIn('RowDefinitions="Auto,Auto,*,Auto,Auto,Auto"', self.xaml)
        self.assertIn('<ScrollViewer HorizontalScrollBarVisibility="Disabled">', self.xaml)

    def test_analyzer_strip_is_above_the_rig_strip_and_hidden_by_default(self):
        settings = (ROOT / 'Services' / 'UiSettings.cs').read_text(encoding='utf-8')
        self.assertIn('public bool SpectrumOn { get; set; } = false;', settings)
        self.assertIn('ctrl:Spectrum Height="48"', self.xaml)
        self.assertIn('IsVisible="{Binding SpectrumOn}"', self.xaml)
        self.assertIn('IsChecked="{Binding SpectrumOn, Mode=TwoWay}"', self.xaml)
        analyzer = self.xaml.index('<Border Grid.Row="3" Background="{StaticResource PestalDeck}"')
        rig = self.xaml.index('<Border Grid.Row="4" Background="{StaticResource PestalDeck}"')
        self.assertLess(analyzer, rig)
        self.assertLess(analyzer, self.xaml.index('ctrl:Spectrum', analyzer))
        self.assertLess(self.xaml.index('ctrl:Spectrum', analyzer), rig)

    # ---- persistent strips ----

    def test_signal_chain_is_available_on_every_tab(self):
        chain = self.window.findall(f'.//{XAML}ItemsControl[@ItemsSource="{{Binding RigChips}}"]')
        self.assertEqual(len(chain), 1)
        parents = {child: parent for parent in self.window.iter() for child in parent}
        control = chain[0]
        while control in parents:
            self.assertNotIn('IsVisible', control.attrib, 'The signal chain must not depend on the selected tab')
            control = parents[control]

    def test_signal_chain_preserves_editing_commands(self):
        for command in ('MoveBlockLeftCommand', 'MoveBlockRightCommand', 'RemoveBlockCommand'):
            with self.subTest(command=command):
                self.assertTrue(any(command in element.get('Command', '') for element in self.window.iter()))

    def test_signal_chain_is_an_amplitube_style_dock(self):
        start = self.xaml.index('<!-- Signal chain:')
        end = self.xaml.index('<!-- Slim status bar:', start)
        chain = self.xaml[start:end]
        for token in ('Classes="chain-end"', 'Text="IN"', 'Text="OUT"', 'x:Name="RigStripHost"',
                      'ItemsSource="{Binding RigChips}"', 'RigChipTemplate', 'DropIndicator',
                      'Content="Analyzer"', '<ctrl:RoutingPanel />'):
            with self.subTest(token=token):
                self.assertIn(token, chain)
        self.assertNotIn('PatchbayExpanded', self.xaml)
        self.assertNotIn('PreLaneHost', self.xaml)
        self.assertNotIn('Patchbay overlay', self.xaml)
        # The chain is its own row below the workspace and below the analyzer strip, above the status bar
        self.assertLess(self.xaml.index('<!-- Analyzer:'), self.xaml.index('<!-- Signal chain:'))
        self.assertLess(self.xaml.index('<!-- Signal chain:'), self.xaml.index('<!-- Slim status bar:'))
        self.assertLess(self.xaml.index('<Grid Grid.Row="2">'), self.xaml.index('<!-- Signal chain:'))

    def test_signal_chain_tiles_are_hardware_tiles_with_click_to_open(self):
        start = self.xaml.index('x:Key="RigChipTemplate"')
        end = self.xaml.index('</DataTemplate>', start)
        tile = self.xaml[start:end]
        for token in ('Classes="chain-chip"', 'Classes.active="{Binding IsSelected}"', 'IsVisible="{Binding IsFx}"',
                      'IsVisible="{Binding IsAmp}"', 'KindLabel', 'Classes="chip-actions"',
                      'MoveBlockLeftCommand', 'MoveBlockRightCommand', 'RemoveBlockCommand', 'pestal-led'):
            with self.subTest(token=token):
                self.assertIn(token, tile)
        self.assertIn('ActivateBlockCommand', self.vm)
        self.assertIn('RefreshChainSelection()', self.vm)
        self.assertIn('ActivateBlockCommand.Execute', self.code)
        self.assertIn('Border.chain-chip.active', self.app)
        self.assertIn('Border.chain-chip:pointerover', self.app)

    def test_parallel_rows_bind_real_levels_and_cabinets(self):
        for token in ('TripleAmpCommand', 'OpenBranchCabCommand', 'Unit.Level.NormalizedValue, Mode=TwoWay',
                      'Unit.CaptureName', 'Unit.IrName', '<ctrl:RoutingPanel />'):
            self.assertIn(token, self.xaml)
        self.assertIn('chipPanel.DropTargetAt(e.GetPosition(chipPanel))', self.code)
        self.assertIn('chipPanel.DropMarker(drop)', self.code)
        self.assertIn('Engine.MoveFxTo(pluginId, drop)', self.code)
        self.assertIn('Button or Slider', self.code)
        panel = (ROOT / 'Controls' / 'RoutingPanel.cs').read_text(encoding='utf-8')
        for token in ('LanePre', 'LanePost', 'DropTargetAt', 'DropMarker', 'SharedPre', 'SharedPost'):
            with self.subTest(token=token):
                self.assertIn(token, panel)

    def test_patchbay_chip_actions_hide_until_hover(self):
        self.assertIn('StackPanel.chip-actions', self.app)
        self.assertIn('Border.chain-chip:pointerover StackPanel.chip-actions', self.app)
        self.assertIn('Classes="chip-actions"', self.xaml)

    def test_patchbay_viewmodel_builds_lanes_and_parallel_summary(self):
        for token in ('PreChips.Add(chip)', 'AmpChips.Add(ampChip)', 'PostChips.Add(chip)',
                      'RigChipStage.LanePre', 'RigChipStage.LanePost', 'RigChipStage.SharedPre', 'RigChipStage.SharedPost',
                      'AMP A ∥ AMP B', 'parallel', 'ChainSummary'):
            with self.subTest(token=token):
                self.assertIn(token, self.vm)
        self.assertIn('HideIndicators()', self.code)
        self.assertNotIn('AmpLaneHost', self.code)

    def test_performance_strip_is_persistent_and_owns_global_controls(self):
        start = self.xaml.index('<Border Grid.Row="1"')
        end = self.xaml.index('<Grid Grid.Row="2">', start)
        strip = self.xaml[start:end]
        for token in ('PrevPresetCommand', 'NextPresetCommand', 'SelectedPreset', 'FactoryPresets', 'SelectedFactoryPreset',
                      'PresetSearchBox', 'SavePresetCommand', 'SaveAsPresetCommand', 'DuplicatePresetCommand',
                      'RenamePresetCommand', 'DeletePresetCommand', 'InputModeChip', 'OversamplingChip',
                      'SetInputModeCommand', 'SetOversamplingCommand'):
            with self.subTest(token=token):
                self.assertIn(token, strip)
        self.assertNotIn('PreviewSnapshotCommand', strip)
        self.assertNotIn('StoreSnapshotCommand', strip)
        self.assertEqual(self.xaml.count('PreviewSnapshotCommand'), 5)
        self.assertEqual(self.xaml.count('Command="{Binding StoreSnapshotCommand}"'), 5)
        for token in ('SaveAsPresetCommand', 'DuplicatePresetCommand', 'RenamePresetCommand', 'DeletePresetCommand'):
            self.assertEqual(self.xaml.count(token), 1, f'{token} must live once in the preset menu')

    def test_snapshots_are_accessible_from_the_amp_toolbar(self):
        chunk = self.panel_chunk('AmpTabPanel')
        self.assertEqual(chunk.count('PreviewSnapshotCommand'), 5)
        self.assertEqual(chunk.count('StoreSnapshotCommand'), 5)
        self.assertIn('Content="Snapshots ▾"', chunk)
        self.assertIn('Header="Store snapshot"', chunk)
        self.assertNotIn('Classes="pestal-card summary"', chunk)

    def test_snapshot_strip_uses_existing_snapshot_semantics_not_knob_dots(self):
        for token in ('IsPreviewing', 'CancelPreviewCommand', 'SaveAndPlayCommand', 'StoreSnapshotCommand'):
            with self.subTest(token=token):
                self.assertIn(token, self.xaml)
        self.assertNotIn('RecallSlots=', self.xaml)
        self.assertNotIn('ActiveRecallSlot', self.xaml)
        knob = (ROOT / 'Controls' / 'Knob.cs').read_text(encoding='utf-8')
        self.assertIn('RecallSlotsProperty', knob)
        self.assertIn('ActiveRecallSlotProperty', knob)
        self.assertIn('Register<Knob, int>(nameof(RecallSlots), 0)', knob)
        service = (ROOT / 'Services' / 'SnapshotService.cs').read_text(encoding='utf-8')
        self.assertIn('void Preview(int slot)', service)
        self.assertIn('void SaveAndPlay()', service)

    def test_input_mode_and_oversampling_chips_are_in_the_performance_strip(self):
        start = self.xaml.index('<Border Grid.Row="1"')
        end = self.xaml.index('<Grid Grid.Row="2">', start)
        strip = self.xaml[start:end]
        self.assertIn('Content="{Binding InputModeChip}"', strip)
        self.assertIn('Content="{Binding OversamplingChip}"', strip)
        self.assertIn('OpenAudioSettingsCommand', strip)
        self.assertIn('IsCalibrated', strip)
        self.assertEqual(self.xaml.count('Content="{Binding InputModeChip}"'), 1)
        self.assertEqual(self.xaml.count('Content="{Binding OversamplingChip}"'), 1)

    # ---- AMP / CAB ----

    def test_amp_uses_one_editor_with_a_unit_per_amp(self):
        chunk = self.panel_chunk('AmpTabPanel')
        for token in ('SelectedAmpCard', 'SelectedToneCard', 'SelectAmpCommand', 'CommandParameter="{Binding Slot}"',
                      'HasMultipleAmps', 'ItemsSource="{Binding Amps}"', 'Label', 'Name', 'CaptureName', 'HasCapture',
                      'HasSelectedAmp', 'HasSelectedTone',
                      'SelectedAmp.Gain', 'SelectedAmp.Bass', 'SelectedAmp.Middle', 'SelectedAmp.Treble', 'SelectedAmp.Presence', 'SelectedAmp.Master'):
            with self.subTest(token=token):
                self.assertIn(token, chunk)
        self.assertIn('IsVisible="{Binding HasMultipleAmps}"', chunk)
        for token in ('public PluginCardViewModel? SelectedAmpCard => SelectedAmp?.AmpCard',
                      'public PluginCardViewModel? SelectedToneCard => SelectedAmp?.ToneCard',
                      'public ObservableCollection<AmpUnitViewModel> Amps'):
            with self.subTest(token=token):
                self.assertIn(token, self.vm)
        self.assertNotIn('AmpACard', self.vm)
        self.assertNotIn('AmpBCard', self.vm)

    def test_amps_are_added_as_individual_blocks_up_to_four(self):
        commands = [element.get('Command', '') for element in self.window.iter()]
        self.assertTrue(any('AddAmpCommand' in command for command in commands))
        self.assertFalse(any('DualAmp' in command or 'SetDualAmp' in command for command in commands))
        self.assertIn('SelectAmp(Engine.AmpCount)', self.vm)
        engine = (ROOT / 'Services' / 'EngineService.cs').read_text(encoding='utf-8')
        self.assertIn('public const int MaxAmps = 4', engine)
        self.assertIn('AmpCount >= MaxAmps', engine)
        self.assertIn('CanAddAmp => Engine.AmpCount < EngineService.MaxAmps', self.vm)

    def test_three_or_more_amps_can_run_in_parallel(self):
        engine = (ROOT / 'Services' / 'EngineService.cs').read_text(encoding='utf-8')
        for token in ('BranchChainFor', 'SoloAmpChain', 'IsBranchChainName', 'IsSoloAmpChainName',
                      'command.Append(" BranchChain ")', '" BranchChain " + parts[1]', 'branchIndex'):
            with self.subTest(token=token):
                self.assertIn(token, engine)
        header = (ROOT.parent / 'Stompbox' / 'stompbox-core' / 'PluginProcessor.h').read_text(encoding='utf-8')
        self.assertIn('bool IsBranch = false', header)
        self.assertIn('branchBuffer', header)
        cpp = (ROOT.parent / 'Stompbox' / 'stompbox-core' / 'PluginProcessor.cpp').read_text(encoding='utf-8')
        for token in ('"BranchChain"', 'IsBranch', 'branchBuffer'):
            with self.subTest(token=token):
                self.assertIn(token, cpp)

    def test_cab_is_one_screen_selected_amp_editor(self):
        chunk = self.panel_chunk('CabTabPanel')
        for token in ('SelectedCabCard', 'HasSelectedCab', 'CommandParameter="{Binding Slot}"', 'HasMultipleAmps',
                      'MicSimCard.MicAPosition.NormalizedValue', 'MicSimCard.MicBPosition.NormalizedValue',
                      'MicSimCard.MicAType.SelectedChoice', 'MicSimCard.MicBType.SelectedChoice',
                      'MicSimCard.MicAAngle.NormalizedValue', 'MicSimCard.MicBAngle.NormalizedValue',
                      'MicSimCard.MicADistance.NormalizedValue', 'MicSimCard.MicBDistance.NormalizedValue',
                      'MicSimCard.MicAPhase.BoolValue', 'MicSimCard.MicBPhase.BoolValue',
                      'MicSimCard.MicBlend.NormalizedValue', 'PositionMicsCommand', 'CommandParameter="center"', 'CommandParameter="edge"',
                      'AddMicSimCommand'):
            with self.subTest(token=token):
                self.assertIn(token, chunk)
        self.assertIn('ctrl:MicPlacement Width="256" Height="256"', chunk)
        self.assertIn('ColumnDefinitions="340,*"', chunk)
        self.assertIn('ColumnDefinitions="*,*"', chunk)
        self.assertNotIn('MinHeight="300"', chunk)
        self.assertNotIn('Classes="rig-shell"', chunk)
        self.assertIn('void PositionMics(double position)', self.vm)

    def test_faceplate_control_keeps_its_procedural_fallback(self):
        faceplate = (ROOT / 'Controls' / 'Faceplate.cs').read_text(encoding='utf-8')
        self.assertIn('VariantProperty', faceplate)
        self.assertIn('default: DrawAmp(context, inner)', faceplate)
        self.assertIn('BrushCache', faceplate, 'A7: brushes must be cached, not allocated per Render')
        self.assertNotIn('ctrl:Faceplate', self.xaml, 'Page headers are plain title rows, not decorative bands')
        self.assertNotIn('duffull', self.xaml.lower())

    # ---- FX ----

    def test_fx_has_inspector_and_always_visible_library_without_a_second_chain(self):
        chunk = self.panel_chunk('FxTabPanel')
        for token in ('Content="{Binding SelectedFxCard}"', 'HasSelectedFx', 'NoSelectedFx',
                      'FilteredEffectPlugins', 'EffectSearch', 'AddFxByNameCommand', 'SetFxCategoryCommand'):
            with self.subTest(token=token):
                self.assertIn(token, chunk)
        # There is exactly one signal chain in the app: the bottom icon dock. The FX page must not repeat it.
        self.assertNotIn('fx-chain', chunk)
        self.assertNotIn('ItemsSource="{Binding FxCards}"', chunk)
        self.assertNotIn('ItemsSource="{Binding FxCards}"', self.xaml)
        self.assertNotIn('ListBox', chunk)
        self.assertEqual(self.xaml.count('ItemsSource="{Binding RigChips}"'), 1)
        self.assertNotIn('ShowEffectLibrary', chunk, 'The library is a permanent panel, not a hidden drawer')
        self.assertNotIn('ShowEffectLibrary', self.vm)
        self.assertIn('EFFECT LIBRARY', chunk)
        self.assertIn('priorFxId', self.vm)

    def test_fx_gates_are_reachable_without_stacked_gate_cards(self):
        chunk = self.panel_chunk('FxTabPanel')
        for token in ('AddInputGateCommand', 'AddPostGateCommand'):
            with self.subTest(token=token):
                self.assertIn(token, chunk)
        for category in ('All', 'Dynamics', 'Drive', 'Modulation', 'Time', 'Post', 'Gates'):
            with self.subTest(category=category):
                self.assertIn(f'CommandParameter="{category}"', chunk)
        self.assertIn('SetFxCategoryCommand', chunk)
        self.assertNotIn('ItemsSource="{Binding GateCards}"', chunk)
        self.assertNotIn('ItemsSource="{Binding PedalCards}"', chunk)

    def test_fx_library_category_filter_is_wired_in_viewmodel(self):
        for token in ('SetFxCategoryCommand', 'FxCategory', 'MatchesFxCategory', 'FilteredEffectPlugins',
                      'IsFxCategoryGates', 'NoFilteredEffects'):
            with self.subTest(token=token):
                self.assertIn(token, self.vm)
        for token in ('DynamicsPlugins', 'ModulationPlugins', 'TimePlugins', 'PostFxPlugins', 'RebuildPluginCatalogs'):
            with self.subTest(token=token):
                self.assertIn(token, self.vm)

    # ---- drag-and-drop file import ----

    def test_dropped_files_load_a_capture_or_ir_on_the_selected_amp(self):
        root = self.window
        for attr in ('DragDrop.AllowDrop', 'DragDrop.DragOver', 'DragDrop.DragLeave', 'DragDrop.Drop'):
            with self.subTest(attr=attr):
                self.assertIn(attr, root.attrib)
        self.assertEqual(root.get('DragDrop.AllowDrop'), 'True')
        for token in ('Window_DragOver', 'Window_DragLeave', 'Window_Drop',
                      'e.DataTransfer.TryGetFiles()', 'TryGetLocalPath()', 'ImportDroppedFiles(paths, target)'):
            with self.subTest(token=token):
                self.assertIn(token, self.code)
        for token in ('ImportDroppedFiles', 'ApplyIr', 'IsFileDragOver', 'DropMessage',
                      'SetDropMessage', 'AssetImport.KindOf', 'AssetKind.Archive',
                      'AssetImport.ImportArchive(Engine, path)', 'AddAmpCommand.Execute(null)'):
            with self.subTest(token=token):
                self.assertIn(token, self.vm)
        importer = (ROOT / 'Services' / 'AssetImport.cs').read_text(encoding='utf-8')
        for token in ('CaptureExtensions', 'IrExtensions', 'ArchiveExtensions', 'ImportIr',
                      'ImportArchive', 'ZipArchive', 'CopyOnce', 'CopyStreamOnce',
                      'engine.RescanFiles("Cabinets")', 'engine.RescanFiles("NAM")',
                      'Path.GetFileNameWithoutExtension'):
            with self.subTest(token=token):
                self.assertIn(token, importer)
        for panel, hint in (('AmpTabPanel', 'amp model'), ('CabTabPanel', "amp's cabinet")):
            with self.subTest(panel=panel):
                chunk = self.panel_chunk(panel)
                self.assertIn('IsVisible="{Binding IsFileDragOver}"', chunk)
                self.assertIn('DROP TO LOAD', chunk)
                self.assertIn(hint, chunk)
        self.assertIn('Text="{Binding DropMessage}"', self.xaml)

    # ---- PRACTICE ----

    def test_tuner_page_owns_the_whole_page(self):
        chunk = self.panel_chunk('TunerTabPanel')
        for token in ('ctrl:TunerDisplay', 'TunerState.NoteName', 'TunerState.Octave', 'TunerState.Cents',
                      'TunerState.InTune', 'TunerState.HasSignal', 'TunerState.StrobeHistory'):
            with self.subTest(token=token):
                self.assertIn(token, chunk)
        for gone in ('Metronome', 'Recorder', 'RecordButtonLabel', 'RecorderTime', 'RecorderState',
                     'ToggleRecordCommand', 'SaveRecordingCommand'):
            with self.subTest(gone=gone):
                self.assertNotIn(gone, chunk)
                self.assertNotIn(gone, self.xaml)
        self.assertEqual(self.xaml.count('Command="{Binding ToggleRecordCommand}"'), 0)
        self.assertEqual(self.xaml.count('Command="{Binding Metronome.StartStopCommand}"'), 0)
        self.assertFalse((ROOT / 'Services' / 'RecorderService.cs').exists())
        self.assertFalse((ROOT / 'ViewModels' / 'MetronomeViewModel.cs').exists())
        for token in ('RecorderService', 'MetronomeViewModel', 'ToggleRecordCommand', 'RecorderTime'):
            with self.subTest(vm_token=token):
                self.assertNotIn(token, self.vm)
        # Status bar is a read-only audio summary only
        status_bar = self.window.find(f'.//{XAML}Border[@Grid.Row="5"]')
        self.assertIsNotNone(status_bar)
        status = ET.tostring(status_bar, encoding='unicode')
        self.assertIn('AudioStatus', status)
        self.assertNotIn('Metronome', status)
        self.assertNotIn('RecorderTime', status)
        self.assertNotIn('METRONOME', status)
        self.assertNotIn('REC', status)

    # ---- keyboard / shortcuts ----

    def test_phase4_keyboard_bindings(self):
        for token in ('Key.D1', 'Key.D2', 'Key.D3', 'Key.D4', 'Key.S', 'Key.D', 'Key.F2', 'Key.F1',
                      'Key.OemComma', 'Key.Left', 'Key.OemOpenBrackets'):
            with self.subTest(token=token):
                self.assertIn(token, self.code)
        self.assertNotIn('Key.D5', self.code)
        self.assertIn('IsTypingFocus', self.code, 'Plain keys must be guarded while typing')
        self.assertIn('TunerTabPanel', self.code)
        self.assertNotIn('ToneTabPanel', self.code)
        self.assertNotIn('PracticeTabPanel', self.code)

    def test_tab_aliases_and_tour_follow_four_page_map(self):
        self.assertIn('if (tab == "tone") tab = "amp"', self.vm)
        self.assertIn('if (tab == "practice") tab = "tuner"', self.vm)
        for token in ('AMP · CABINET · EFFECTS · TUNER', 'Press 1–4', 'One amp is edited at a time'):
            with self.subTest(token=token):
                self.assertIn(token, self.vm)
        self.assertIn('1 … 4', self.xaml)
        self.assertIn('Amp / Cabinet / Effects / Tuner', self.xaml)

    def test_phase4_spectrum_is_wired_and_visibility_gated(self):
        for token in ('ctrl:Spectrum', 'Audio="{Binding Audio}"', 'Mode="{Binding SpectrumMode}"',
                      'IsOn="{Binding SpectrumOn}"', 'SetSpectrumModeCommand'):
            with self.subTest(token=token):
                self.assertIn(token, self.xaml)
        spectrum = (ROOT / 'Controls' / 'Spectrum.cs').read_text(encoding='utf-8')
        self.assertIn('IsVisibleProperty', spectrum)
        self.assertIn('timer.Stop()', spectrum)
        tap = (ROOT / 'Services' / 'PeStalAudioClient.cs').read_text(encoding='utf-8')
        self.assertIn('ReadLatest', tap)
        self.assertIn('Volatile.Write', tap)

    # ---- existing feature contracts ----

    def test_compact_parameter_template_keeps_schema_controls(self):
        knob = self.window.find(f'.//{XAML}DataTemplate[@x:Key="ParameterTemplate"]', namespaces={'x': 'http://schemas.microsoft.com/winfx/2006/xaml'})
        # ElementTree drops namespaced attribute keys for x:Key; find by iterating templates
        templates = {e.get('{http://schemas.microsoft.com/winfx/2006/xaml}Key'): e
                     for e in self.window.iter(f'{XAML}DataTemplate')}
        self.assertIn('ParameterTemplate', templates)
        knob_nodes = [e for e in templates['ParameterTemplate'].iter() if e.tag.endswith('Knob')]
        self.assertEqual(len(knob_nodes), 1)
        self.assertLessEqual(float(knob_nodes[0].get('Width')), 84)
        self.assertLessEqual(float(knob_nodes[0].get('Height')), 100)
        self.assertEqual(knob_nodes[0].get('NormalizedValue'), '{Binding NormalizedValue, Mode=TwoWay}')
        combo = [e for e in templates['ParameterTemplate'].iter(f'{XAML}ComboBox')]
        self.assertEqual(len(combo), 1)
        self.assertLessEqual(float(combo[0].get('Width')), 240)
        self.assertIn('IsKnob', self.xaml)
        self.assertIn('IsChoice', self.xaml)
        self.assertIn('IsBool', self.xaml)
        self.assertNotIn('RecallSlots', ET.tostring(templates['ParameterTemplate'], encoding='unicode'))

    def test_phase4_asset_name_tags_are_bound(self):
        for token in ('SelectedAmpCaptureName', 'SelectedCabIrName', 'CaptureName', 'IrName', 'HasCapture'):
            with self.subTest(token=token):
                self.assertIn(token, self.xaml)
        unit = (ROOT / 'ViewModels' / 'AmpUnitViewModel.cs').read_text(encoding='utf-8')
        for token in ('CaptureName', 'IrName', 'HasCapture', 'HasIr', 'LevelLabel'):
            with self.subTest(token=token):
                self.assertIn(token, unit)

    def test_phase4_rename_and_duplicate_are_wired_safely(self):
        for command in ('DuplicatePresetCommand', 'RenamePresetCommand'):
            with self.subTest(command=command):
                self.assertIn(command, self.xaml)
        engine = (ROOT / 'Services' / 'EngineService.cs').read_text(encoding='utf-8')
        self.assertIn('File.Move(oldPath, newPath)', engine)
        self.assertIn('A preset named', engine, 'Collisions need a clear message')

    def test_phase4_ui_settings_persist_motion_and_tour(self):
        settings = (ROOT / 'Services' / 'UiSettings.cs').read_text(encoding='utf-8')
        for token in ('ui.json', 'Motion', 'SpectrumOn', 'SpectrumMode', 'TourDone'):
            with self.subTest(token=token):
                self.assertIn(token, settings)

    def test_gap_plan_phase1_factory_presets(self):
        for token in ('FactoryPresets', 'SelectedFactoryPreset'):
            with self.subTest(token=token):
                self.assertIn(token, self.xaml)
        engine = (ROOT / 'Services' / 'EngineService.cs').read_text(encoding='utf-8')
        self.assertIn('InstallFactoryPresets()', engine)
        self.assertIn('if (!File.Exists(target))', engine)
        self.assertEqual(len(list((ROOT / 'Assets' / 'FactoryPresets').glob('Factory_*'))), 23)
        self.assertNotIn('AudioFileRecorder', engine, 'No recorder in the master chain')
        self.assertNotIn('Metronome', engine, 'No metronome in the master chain')

    def test_legacy_amps_feature_is_removed(self):
        for gone in ('Legacy amps', 'OpenAmpLibraryCommand', 'IrWarning', 'OverrideAmpIrCommand',
                     'DismissIrWarningCommand', 'IrConflictGuard', 'ApplyLegacyAmp'):
            with self.subTest(gone=gone):
                self.assertNotIn(gone, self.xaml)
                self.assertNotIn(gone, self.vm)
        self.assertFalse((ROOT / 'Views' / 'AmpLibraryWindow.axaml').exists())
        self.assertFalse((ROOT / 'Views' / 'AmpLibraryWindow.axaml.cs').exists())
        self.assertFalse((ROOT / 'Services' / 'AmpModelCatalog.cs').exists())
        self.assertFalse((ROOT / 'Services' / 'IrConflictGuard.cs').exists())
        snapshots = (ROOT / 'Services' / 'SnapshotService.cs').read_text(encoding='utf-8')
        self.assertNotIn('IrConflictGuard', snapshots)
        # The factory tones stay reachable through the factory preset picker
        self.assertIn('FactoryPresets', self.xaml)

    def test_gap_plan_phase3_snapshots_and_preview(self):
        for token in ('PreviewSnapshotCommand', 'StoreSnapshotCommand', 'IsPreviewing', 'SaveAndPlayCommand'):
            with self.subTest(token=token):
                self.assertIn(token, self.xaml)
        knob = (ROOT / 'Controls' / 'Knob.cs').read_text(encoding='utf-8')
        self.assertIn('RecallSlotsProperty', knob)
        self.assertIn('ActiveRecallSlotProperty', knob)
        service = (ROOT / 'Services' / 'SnapshotService.cs').read_text(encoding='utf-8')
        self.assertIn('void Preview(int slot)', service)
        self.assertIn('void SaveAndPlay()', service)

    def test_gap_plan_phase4_curated_fx_sections(self):
        for token in ('DynamicsPlugins', 'ModulationPlugins', 'TimePlugins', 'PostFxPlugins', 'AddFxByNameCommand'):
            with self.subTest(token=token):
                self.assertIn(token, self.vm)
        self.assertIn('AddFxByNameCommand', self.xaml)
        self.assertIn('SetFxCategoryCommand', self.xaml)

    def test_gap_plan_phase5_input_calibration_and_oversampling(self):
        settings = (ROOT / 'Services' / 'UiSettings.cs').read_text(encoding='utf-8')
        for token in ('InputMode', 'InputTrim', 'Oversampling', 'IsCalibrated'):
            with self.subTest(token=token):
                self.assertIn(token, settings)
        client = (ROOT / 'Services' / 'PeStalAudioClient.cs').read_text(encoding='utf-8')
        self.assertIn('SetOversampling(int factor)', client)
        self.assertIn('InputTrim', client)
        self.assertIn('stereo', client)
        self.assertIn('buffers.Output(0).CopyTo(buffers.Output(1))', client)
        audio_settings = (ROOT / 'Views' / 'AudioSettingsWindow.axaml').read_text(encoding='utf-8')
        for token in ('InputModeBox', 'OversamplingBox', 'TrimSlider'):
            with self.subTest(token=token):
                self.assertIn(token, audio_settings)
        for token in ('InputModeChip', 'OversamplingChip', 'SetInputModeCommand', 'SetOversamplingCommand'):
            with self.subTest(token=token):
                self.assertIn(token, self.xaml)

    def test_gap_plan_phase5_midi_map(self):
        self.assertIn('OpenMidiMapCommand', self.xaml)
        self.assertIn('MapController {cc} {pluginId} {parameterName}', self.vm)
        self.assertIn('ClearControllerMap', self.vm)
        self.assertTrue((ROOT / 'Views' / 'MidiMapWindow.axaml').exists())

    def test_red_is_reserved_for_the_primary_action_and_the_chain_selection(self):
        for selector in ('Button.segment.active /template/ ContentPresenter#PART_ContentPresenter',
                         'ToggleButton.pestal-switch:checked /template/ ContentPresenter#PART_ContentPresenter'):
            with self.subTest(selector=selector):
                start = self.app.index(f'<Style Selector="{selector}">')
                block = self.app[start:self.app.index('</Style>', start)]
                self.assertNotIn('PestalRedGradient', block, 'No solid red blocks for active/checked states')
        start = self.app.index('<Style Selector="Border.chain-chip.active">')
        self.assertIn('PestalAccent', self.app[start:self.app.index('</Style>', start)])

    def test_deck_parameter_clusters_are_centred_in_their_cards(self):
        start = self.xaml.index('x:Key="PluginDeckTemplate"')
        end = self.xaml.index('</DataTemplate>', start)
        deck = self.xaml[start:end]
        self.assertGreaterEqual(deck.count('HorizontalAlignment="Center"'), 2)

    # ---- shared theme / dialogs / preset chrome ----

    def test_all_windows_use_the_shared_mockup_theme(self):
        views = sorted((ROOT / 'Views').glob('*.axaml'))
        self.assertGreaterEqual(len(views), 7)
        for view in views:
            with self.subTest(view=view.name):
                root = ET.parse(view).getroot()
                self.assertIn('app-window', root.get('Classes', '').split())

    def test_shared_theme_uses_metal_palette(self):
        for token in ('#0B0B0D', '#141416', '#232326', '#38383B', '#F2F2F1', '#B3B3B7', '#FF3942', '#FF8387'):
            with self.subTest(color=token):
                self.assertIn(token, self.app.upper())
        self.assertIn('Border.dialog-surface', self.app)
        self.assertIn('TextBlock.dialog-title', self.app)

    def test_dialog_pages_share_the_mockup_surface_and_heading(self):
        dialog_names = ('AudioSettingsWindow.axaml',
                        'CaptureLibraryWindow.axaml', 'MessageDialog.axaml',
                        'MidiMapWindow.axaml', 'PresetDialog.axaml')
        for name in dialog_names:
            with self.subTest(view=name):
                root = ET.parse(ROOT / 'Views' / name).getroot()
                self.assertIn('app-window', root.get('Classes', '').split())
                self.assertTrue(root.findall(f'.//{XAML}Border[@Classes="dialog-surface"]'),
                                'Dialog content should live on the shared PeStal surface')
                self.assertTrue(root.findall(f'.//{XAML}TextBlock[@Classes="dialog-title"]'),
                                'Dialog should use the shared title hierarchy')

    def test_top_bar_keeps_secondary_preset_actions_in_a_menu(self):
        start = self.xaml.index('<MenuFlyout', self.xaml.index('More preset actions'))
        menu = self.xaml[start:self.xaml.index('</MenuFlyout>', start)]
        for command in ('SaveAsPresetCommand', 'DuplicatePresetCommand', 'RenamePresetCommand',
                        'DeletePresetCommand'):
            with self.subTest(command=command):
                self.assertIn(command, menu)
        self.assertIn('<Button Classes="pestal-accent" Content="Save" Command="{Binding SavePresetCommand}"', self.xaml)
        self.assertIn('FactoryPresets', self.xaml)
        self.assertIn('SelectedFactoryPreset', self.xaml)

    def test_keyboard_and_preset_search_survive_the_reorganization(self):
        self.assertIn('x:Name="PresetSearchBox"', self.xaml)
        self.assertIn('Command="{Binding PrevPresetCommand}"', self.xaml)
        self.assertIn('Command="{Binding NextPresetCommand}"', self.xaml)
        self.assertNotIn('Content="Legacy amps"', self.xaml)
        self.assertNotIn('Content="DuFFuL amps"', self.xaml)


    def test_inactive_pages_do_not_drive_scroll_height(self):
        for page in ("Amp", "Cab", "Fx", "Tuner"):
            chunk = self.panel_chunk(page + "TabPanel")
            self.assertIn('IsVisible="{Binding Is' + page + 'Tab}"', chunk)
        self.assertIn('Classes.Set("compact"', self.code)
        self.assertIn('ScrollToHome()', self.code)

    def test_signal_chain_controls_do_not_cover_bypass(self):
        actions = self.window.find(f'.//{XAML}StackPanel[@Classes="chip-actions"]')
        self.assertEqual(actions.get("Grid.Row"), "1")
        self.assertIsNone(actions.get("Grid.RowSpan"))
        self.assertIn('RigChip_KeyDown', self.code)
        self.assertIn('RefreshBypass()', self.vm)

    def test_preset_browser_and_snapshot_guards(self):
        self.assertIn('PresetPicker.Flyout?.ShowAt(PresetPicker)', self.code)
        self.assertIn('PresetBrowser_Closed', self.code)
        self.assertIn('Snapshots.HasSlot', self.vm)
        self.assertIn('ConfirmAsync("Delete preset?', self.vm)
        self.assertIn('ConfirmAsync("Replace preset?', self.vm)
        self.assertNotIn('ToggleCompareCommand', self.vm)

    def test_cabinet_file_picker_and_library_filter(self):
        self.assertIn('Click="ImportIr_Click"', self.xaml)
        self.assertIn('ImportDroppedFiles', self.code)
        library = (ROOT / 'Views' / 'CaptureLibraryWindow.axaml.cs').read_text(encoding='utf-8')
        self.assertIn('FilterBox.TextChanged', library)
        self.assertIn('UseSelected.IsEnabled', library)

    # ---- amp lanes: fixed amps, per-amp PRE/POST pedals ----

    def test_amps_are_fixed_and_fx_are_draggable(self):
        chip = (ROOT / 'ViewModels' / 'RigChipViewModel.cs').read_text(encoding='utf-8')
        for token in ('public bool CanMoveLeft => IsFx && LaneIndex > 0',
                      'public bool CanMoveRight => IsFx && LaneIndex < ZoneSize - 1',
                      'public bool IsLaneFx', 'public FxTarget? Target', 'LocationLabel'):
            with self.subTest(token=token):
                self.assertIn(token, chip)
        # The amp menu has no move items any more — only Remove
        self.assertNotIn('Header="Move earlier"', self.xaml)
        self.assertNotIn('Header="Move later"', self.xaml)
        self.assertIn('Header="Remove amp"', self.xaml)
        # Amps never start a drag; the press only opens the amp
        self.assertIn('dragLocked = vm.IsAmp', self.code)
        self.assertIn('if (dragChip == null || dragLocked) return;', self.code)
        # Engine refuses to move an amp block
        engine = (ROOT / 'Services' / 'EngineService.cs').read_text(encoding='utf-8')
        self.assertIn('if (blocks[index].Kind != RigBlockKind.Fx) return;', engine)
        self.assertIn('if (blocks[fromIndex].Kind != RigBlockKind.Fx) return;', engine)
        self.assertIn('void MoveChip(RigChipViewModel chip, int delta)', self.vm)
        self.assertIn('if (chip.IsAmp) return;', self.vm)

    def test_lane_fx_emit_inside_amp_setchain(self):
        engine = (ROOT / 'Services' / 'EngineService.cs').read_text(encoding='utf-8')
        for token in ('public const int MaxLaneFx = 4', 'public string? AddLaneFx(', 'public void RemoveLaneFx(',
                      'public void MoveLaneFx(', 'public void MoveFxTo(', 'public FxTarget? TargetOf(',
                      'static string LaneIds(RigBlock amp)', 'amp.AmpLaneSignature == signature',
                      'ids.AddRange(amp.PreFx)', 'ids.AddRange(amp.PostFx)'):
            with self.subTest(token=token):
                self.assertIn(token, engine)
        block = (ROOT / 'Services' / 'RigBlock.cs').read_text(encoding='utf-8')
        for token in ('public List<string> PreFx', 'public List<string> PostFx', 'public string? AmpMicId',
                      'AmpLaneSignature', 'OwnedPluginIds'):
            with self.subTest(token=token):
                self.assertIn(token, block)
        routing = (ROOT / 'Services' / 'FxRouting.cs').read_text(encoding='utf-8')
        for token in ('enum FxZone', 'SharedPre', 'SharedPost', 'LanePre', 'LanePost'):
            with self.subTest(token=token):
                self.assertIn(token, routing)
        self.assertNotIn('BranchPedalId', engine)
        self.assertNotIn('MoveBranchPedalToOutput', engine)

    def test_sync_parser_anchors_on_amptune(self):
        engine = (ROOT / 'Services' / 'EngineService.cs').read_text(encoding='utf-8')
        for token in ('static AmpLaneParts ParseAmpLane(', 'plugins.FindIndex(p => p.Name == "AmpTone")',
                      'parts.PreIds.Add(plugins[i].ID)', 'parts.PostIds.Add(plugins[i].ID)',
                      'parts.StrayIds.Add(plugins[i].ID)', 'strayByAmp', 'plugins[cab + 1].Name == "MicSim"'):
            with self.subTest(token=token):
                self.assertIn(token, engine)
        self.assertNotIn('IsCanonicalAmpChain', engine)

    def test_amp_page_avoids_duplicate_lane_strips_and_fx_has_destination(self):
        chunk = self.panel_chunk('AmpTabPanel')
        for token in ('BEFORE THE AMP', 'AFTER THE CABINET', 'SelectedAmp.PrePedals', 'SelectedAmp.PostPedals', 'LanePedalTemplate'):
            with self.subTest(token=token):
                self.assertNotIn(token, chunk)
        self.assertIn('Command="{Binding DataContext.RemoveBlockCommand', self.xaml)
        fx = self.panel_chunk('FxTabPanel')
        for token in ('FxDestinations', 'SelectedFxDestination', 'IsFxCategoryCaptures',
                      'AddFxByNameCommand'):
            with self.subTest(token=token):
                self.assertIn(token, fx)
        vm = self.vm
        for token in ('AddEffectToDestination', 'AddLaneFxCommand', 'RebuildFxDestinations', 'lane-{unit.Slot}-pre',
                      'shared-pre', 'shared-post'):
            with self.subTest(token=token):
                self.assertIn(token, vm)
        unit = (ROOT / 'ViewModels' / 'AmpUnitViewModel.cs').read_text(encoding='utf-8')
        for token in ('PrePedals', 'PostPedals', 'PreDestinationKey', 'CanAddPre', 'MicCard'):
            with self.subTest(token=token):
                self.assertIn(token, unit)

    def test_library_hides_utility_plugins(self):
        self.assertIn('UtilityPluginNames', self.vm)
        for name in ('"Cabinet"', '"Level"', '"AmpTone"', '"MicSim"', '"VstHost"'):
            with self.subTest(name=name):
                self.assertIn(name, self.vm)
        self.assertIn('"Captures" => Is("Amp") || name is "NAM" or "NAMMulti"', self.vm)
        self.assertIn('IsFxCategoryCaptures', self.vm)

    # ---- Phase B/C: new SymDsp effects, reverb IR import, per-amp mic, write-back guards ----

    def test_phase_b_new_effects_are_generated_and_registered(self):
        plugins = (ROOT.parent / 'Stompbox' / 'stompbox-stomps' / 'DefaultPlugins.cpp').read_text(encoding='utf-8')
        program = (ROOT.parent / 'Stompbox' / 'stompbox-symdsp' / 'Program.cs').read_text(encoding='utf-8')
        headers = ROOT.parent / 'Stompbox' / 'stompbox-stomps' / 'SymDsp'
        effects = ROOT.parent / 'Stompbox' / 'stompbox-symdsp' / 'Effects'
        for name in ('Shimmer', 'Spring', 'Distortion', 'Octave'):
            with self.subTest(name=name):
                self.assertIn(f'factory.AddPlugin("{name}", &Create{name}Plugin)', plugins)
                self.assertIn(f'SymDsp/{name}Dsp.h', plugins)
                self.assertIn(f'Generate<{name}>(outputDir)', program)
                self.assertTrue((headers / f'{name}Dsp.h').exists())
                self.assertTrue((effects / f'{name}.cs').exists())

    def test_phase_b_reverb_ir_import_is_wired(self):
        asset = (ROOT / 'Services' / 'AssetImport.cs').read_text(encoding='utf-8')
        for token in ('public static string ImportReverbIr(EngineService engine, string source)',
                      'ReverbIRs', 'Path.Combine(engineFolder', 'wav ? "Reverb" : "NAM"'):
            with self.subTest(token=token):
                self.assertIn(token, asset)
        for token in ('public bool ImportReverbIr(string path)', 'ShowReverbDropHint',
                      'AssetImport.ImportPedalFile(Engine, path)', 'SelectFile(card, "Impulse", imported)',
                      'Engine.AddPedal(wav ? "ConvoReverb" : "NAM", destination)'):
            with self.subTest(token=token):
                self.assertIn(token, self.vm)
        card = (ROOT / 'ViewModels' / 'PluginCardViewModel.cs').read_text(encoding='utf-8')
        self.assertIn('public bool IsConvoReverb => Name == "ConvoReverb";', card)
        for token in ('Click="ImportReverbIr_Click"', 'IsVisible="{Binding SelectedFxCard.IsConvoReverb}"',
                      'IsVisible="{Binding ShowReverbDropHint}"', 'AutomationProperties.Name="Import reverb IR"'):
            with self.subTest(xaml=token):
                self.assertIn(token, self.xaml)
        for token in ('ImportReverbIr_Click', 'ViewModel?.ImportReverbIr(path)'):
            with self.subTest(code=token):
                self.assertIn(token, self.code)

    def test_phase_b_per_amp_mic_slot(self):
        engine = (ROOT / 'Services' / 'EngineService.cs').read_text(encoding='utf-8')
        for token in ('public bool CanAddAmpMic(int slot) => AmpBlock(slot) is { AmpMicId: null };',
                      'public string? AddAmpMic(int slot)', 'amp.AmpMicId = plugin.ID',
                      'b.AmpMicId == null && b.AmpEqId != null'):
            with self.subTest(token=token):
                self.assertIn(token, engine)
        for token in ('RemoveMicSimCommand', 'Engine.CanAddAmpMic(SelectedAmpSlot)'):
            with self.subTest(vm=token):
                self.assertIn(token, self.vm)
        for token in ('Command="{Binding RemoveMicSimCommand}"', 'AutomationProperties.Name="Remove microphones"'):
            with self.subTest(xaml=token):
                self.assertIn(token, self.xaml)

    def test_phase_c_catalogs_and_factory_tones(self):
        for token in ('"Octave"', '"Shimmer", "Spring"', '"Distortion"'):
            with self.subTest(catalog=token):
                self.assertIn(token, self.vm)
        presets = ROOT / 'Assets' / 'FactoryPresets'
        expected = {
            'Factory_DISTORT': 'SetChain Amp1 Distortion NAM AmpTone Level Cabinet',
            'Factory_LEADAMBIENT': 'SetChain Shimmer Shimmer',
            'Factory_SPRING': 'SetChain Spring Spring',
            'Factory_OCTAVE': 'SetChain Octave Octave',
        }
        for name, token in expected.items():
            with self.subTest(preset=name):
                self.assertIn(token, (presets / name).read_text(encoding='utf-8'))

    def test_parameter_writeback_is_limited_to_its_control_kind(self):
        # The knob and switch templates exist for every parameter (hidden for the others); their two-way
        # bindings must not write a file/enum parameter back through a stale range.
        parameter = (ROOT / 'ViewModels' / 'ParameterViewModel.cs').read_text(encoding='utf-8')
        for token in ('if (!IsKnob) return;', 'if (!IsBool) return;',
                      'Parameter.MaxValue = Math.Max(Parameter.MinValue, (Parameter.EnumValues?.Length ?? 0) - 1);'):
            with self.subTest(token=token):
                self.assertIn(token, parameter)

    def test_master_input_and_output_have_gain_controls(self):
        for token in ('InputLevel.NormalizedValue', 'OutputLevel.NormalizedValue',
                      'AutomationProperties.Name="Input gain"', 'AutomationProperties.Name="Output level"'):
            with self.subTest(token=token): self.assertIn(token, self.xaml)
        for token in ('EndpointLevel("MasterIn", "Input", "Gain")',
                      'EndpointLevel("MasterOut", "Master", "Volume")'):
            with self.subTest(token=token): self.assertIn(token, self.vm)

    def test_rotary_controls_all_use_the_dial_scale(self):
        knob = (ROOT / 'Controls' / 'Knob.cs').read_text(encoding='utf-8')
        self.assertIn('DialValue => NormalizedValue * 10;', knob)
        self.assertIn('SetCurrentValue(NormalizedValueProperty, Clamp01(value))', knob)
        self.assertIn('arcRadius, 0, value, ValueGlowBrush', knob)
        dials = [e for e in self.window.iter() if e.tag.endswith('}Knob')]
        self.assertEqual(len([d for d in dials if d.get('Classes') == 'head-knob']), 6)
        for dial in dials:
            self.assertIn('Mode=TwoWay', dial.get('NormalizedValue', ''))
            self.assertNotIn('Origin', dial.attrib)
            self.assertNotIn('ValueText', dial.attrib)
        self.assertIn('Unit.Level.DisplayValue', self.xaml)

    def test_shared_pedals_use_horizontal_gaps(self):
        panel = (ROOT / 'Controls' / 'RoutingPanel.cs').read_text(encoding='utf-8')
        for side in ('pre', 'post'):
            self.assertIn(f'HorizontalGap({side}Items, point.X)', panel)
        self.assertIn('groupRight + Lead / 2', panel)
        self.assertNotIn('VerticalGap(', panel)

    def test_single_actions_and_current_guidance(self):
        self.assertNotIn('ToggleCompareCommand', self.xaml)
        self.assertNotIn('Content="+ EQ-7"', self.xaml)
        self.assertNotIn('Content="+  Effect"', self.xaml)
        self.assertNotIn('run the groups in series', self.vm)
        self.assertNotIn('Mic placement applies to the whole rig', self.xaml)
        self.assertIn('IsVisible="{Binding CanRemove}" AutomationProperties.Name="Amp actions"', self.xaml)


    def test_release_metadata(self):
        project = ET.parse(ROOT / "PeStalUI.csproj").getroot()
        self.assertEqual(project.findtext(".//ApplicationIcon"), "Assets/PeStal.ico")
        self.assertIn('Value="/Assets/PeStal.png"', self.app)
        version = project.findtext(".//Version")
        package = ET.parse(ROOT / "Installer/PeStal.wxs").getroot()[0]
        bundle = ET.parse(ROOT / "Installer/Setup.wxs").getroot()[0]
        self.assertEqual(package.get("Version"), version)
        self.assertEqual(bundle.get("Version"), version + ".0")
        self.assertTrue(bundle.get("IconSourceFile").endswith("PeStal.ico"))


    def test_pedal_drops_are_separate_from_rig_imports(self):
        handler = self.vm.split("public void ImportDroppedFiles", 1)[1].split("public void ImportRigFiles", 1)[0]
        for forbidden in ('ApplyCapture(', 'AddAmpCommand', 'ApplyIr(', 'ImportRigFiles(', 'ImportArchive('):
            self.assertNotIn(forbidden, handler)
        for required in ('Engine.CanAddLaneFx(', 'pending = Engine.AddPedal(', 'Engine.RemoveFx(pending)',
                         'placed.Index + 1', 'wav ? "Impulse" : "Model"', 'FxTarget.SharedPre', 'FxTarget.SharedPost'):
            self.assertIn(required, handler)
        self.assertIn('paths.All(p => AssetImport.KindOf(p) == AssetImport.AssetKind.Ir)', self.code)
        self.assertIn('if (cabinet) vm.ImportRigFiles(paths);', self.code)
        self.assertIn('Click="ImportPedals_Click"', self.xaml)
        self.assertIn('Click="ImportAsset_Click"', self.xaml)
        self.assertIn('SelectedAmpCard.Model.AmpChoices', self.xaml)
        self.assertIn('PointerReleased="LibraryRelease"', self.xaml)
        self.assertIn('chipPanel.DropTargetAt(position(chipPanel))', self.code)

    def test_pedal_file_identity(self):
        asset = (ROOT / 'Services' / 'AssetImport.cs').read_text(encoding='utf-8')
        for token in ('".aidax"', '".nam"', '".json"', '".wav"', 'BinaryReader', 'JsonDocument.Parse',
                      'FileMode.CreateNew', 'existing[stem].Any(p => !Same(p))', 'PedalPrefix', 'engine.RescanFiles(folder)'):
            self.assertIn(token, asset)
        lib = (ROOT / 'Services' / 'CaptureLibrary.cs').read_text(encoding='utf-8')
        self.assertIn('!AssetImport.IsPedalModel(file)', lib)
        card = (ROOT / 'ViewModels' / 'PluginCardViewModel.cs').read_text(encoding='utf-8')
        self.assertIn('IsCapturePedal ? "Pedal"', card)


if __name__ == '__main__':
    unittest.main()
