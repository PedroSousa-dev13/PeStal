"""O motor real, sem placa de som: o que se ouve quando se mexe nos controlos.

Precisa do motor compilado (README, passo 1); sem ele estes testes são saltados. Só usa a biblioteca padrão."""
import array
import ctypes as c
import json
import math
import os
import shutil
import struct
import sys
import tempfile
import threading
import time
import unittest
import wave
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
BUILD = ROOT / 'Stompbox/build/stompbox-capi'
LIBRARY = BUILD / 'Release/stompbox-capi.dll' if os.name == 'nt' else BUILD / 'libstompbox-capi.so'
MODELS = ROOT / 'Stompbox/Dependencies/NeuralAudio/Utils/Models'
CAPTURES = ('BossWN-standard.nam', 'BossWN-a2.nam', 'BossLSTM-1x16.nam')
RATE = 48000
BLOCK = 480

P, F, S, N = c.c_void_p, c.c_float, c.c_char_p, c.c_size_t


def db(value):
    return 20 * math.log10(max(value, 1e-12))


def rms(samples):
    return math.sqrt(sum(v * v for v in samples) / len(samples))


def tone(hz, seconds, level=.1):
    return array.array('f', (level * math.sin(2 * math.pi * hz * i / RATE) for i in range(int(seconds * RATE))))


def silence(seconds):
    return array.array('f', bytes(4 * int(seconds * RATE)))


def partial(samples, hz):
    """Amplitude of one frequency, with a Hann window so its neighbours stay out."""
    n = len(samples)
    step, turn = 2 * math.pi * hz / RATE, 2 * math.pi / n
    re = im = 0.0
    for i, v in enumerate(samples):
        w = v * (1 - math.cos(turn * i))
        re += w * math.cos(step * i)
        im += w * math.sin(step * i)
    return 2 * math.hypot(re, im) / n


def distortion(samples, hz):
    """Everything that is not the note, over the whole signal."""
    mean = sum(samples) / len(samples)
    whole = rms([v - mean for v in samples])
    note = partial(samples, hz) / math.sqrt(2)
    return math.sqrt(max(0, whole ** 2 - note ** 2)) / whole


@unittest.skipUnless(LIBRARY.is_file(), 'motor por compilar')
class Engine(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lib = lib = c.CDLL(str(LIBRARY))
        path = c.c_wchar_p if os.name == 'nt' else c.c_char_p
        for name, result, *arguments in (
                ('CreateProcessor', P, path), ('InitProcessor', None, P, F), ('SetMaxAudioBufferSize', None, P, N),
                ('HandleCommand', None, P, S), ('Process', None, P, P, P, N), ('DeleteProcessor', None, P),
                ('CreatePlugin', P, P, S), ('GetPluginNumParameters', N, P), ('GetPluginParameter', P, P, N),
                ('GetParameterName', S, P), ('GetParameterValue', F, P), ('SetParameterValue', None, P, F),
                ('GetParameterMinValue', F, P), ('GetParameterMaxValue', F, P), ('GetParameterDefaultValue', F, P),
                ('GetParameterRangePower', F, P), ('GetParameterIsOutput', c.c_bool, P), ('GetBPM', F, P),
                ('IsPresetLoading', c.c_bool, P)):
            function = getattr(lib, name)
            function.restype, function.argtypes = result, arguments
        cls.pedals = json.loads((ROOT / 'PeStalUI/Tests/pedal-catalog.json').read_text(encoding='utf-8'))

    def setUp(self):
        self.folder = tempfile.mkdtemp()
        for name in ('NAM', 'Reverb', 'Cabinets', 'Presets'):
            os.mkdir(os.path.join(self.folder, name))
        for name in CAPTURES:
            shutil.copyfile(MODELS / name, os.path.join(self.folder, 'NAM', name))
        with wave.open(os.path.join(self.folder, 'Reverb', 'hall.wav'), 'wb') as file:
            file.setparams((1, 2, RATE, 0, 'NONE', ''))
            file.writeframes(struct.pack('<4800h', *(int(9000 * math.exp(-i / 900) * math.cos(i * i)) for i in range(4800))))
        # The engine reports every command on stdout and stderr
        sys.stdout.flush()
        self.saved = [os.dup(1), os.dup(2)]
        null = os.open(os.devnull, os.O_WRONLY)
        os.dup2(null, 1)
        os.dup2(null, 2)
        os.close(null)
        self.addCleanup(self.close)
        self.processor = self.lib.CreateProcessor(self.folder if os.name == 'nt' else self.folder.encode())
        self.lib.SetMaxAudioBufferSize(self.processor, 4096)
        self.lib.InitProcessor(self.processor, RATE)
        self.command('SetGlobalChain MasterChain MasterIn Chain Input Chain Amp1 Chain Output MasterChain MasterOut')
        self.made = 0

    def close(self):
        self.lib.DeleteProcessor(self.processor)
        for target, saved in enumerate(self.saved, 1):
            os.dup2(saved, target)
            os.close(saved)
        shutil.rmtree(self.folder, ignore_errors=True)

    def command(self, text):
        self.lib.HandleCommand(self.processor, text.encode())

    def pedal(self, name, **values):
        """A new instance of a pedal, alone in the rig."""
        self.made += 1
        self.id = f'{name}_{self.made}'
        plugin = self.lib.CreatePlugin(self.processor, self.id.encode())
        self.command(f'SetChain Input {self.id}')
        self.parameters = {}
        for i in range(self.lib.GetPluginNumParameters(plugin)):
            parameter = self.lib.GetPluginParameter(plugin, i)
            if not self.lib.GetParameterIsOutput(parameter):
                self.parameters[self.lib.GetParameterName(parameter).decode()] = parameter
        if name == 'ConvoReverb':
            self.command(f'SetParam {self.id} Impulse hall')
        for key, value in values.items():
            self.lib.SetParameterValue(self.parameters[key], value)

    def enable(self, on):
        self.command(f'SetParam {self.id} Enabled {int(on)}')

    def play(self, samples):
        source = array.array('f', samples)
        out = array.array('f', bytes(4 * len(source)))
        a, b = source.buffer_info()[0], out.buffer_info()[0]
        for i in range(0, len(source), BLOCK):
            self.lib.Process(self.processor, a + 4 * i, b + 4 * i, min(BLOCK, len(source) - i))
        return out

    # ---- tuner ----

    def tuner(self, rate):
        self.lib.InitProcessor(self.processor, rate)
        plugin = self.lib.CreatePlugin(self.processor, b'Tuner_1')
        self.command('SetChain Input Tuner_1')
        self.id = 'Tuner_1'
        self.enable(True)
        parameters = (self.lib.GetPluginParameter(plugin, i) for i in range(self.lib.GetPluginNumParameters(plugin)))
        return next(p for p in parameters if self.lib.GetParameterName(p) == b'Pitch')

    def readings(self, pitch, samples):
        """The pitch after every block."""
        result = []
        for i in range(0, len(samples), BLOCK):
            self.play(samples[i:i + BLOCK])
            result.append(self.lib.GetParameterValue(pitch))
        return result

    def test_tuner_is_fast_and_right_at_every_engine_rate(self):
        for rate in (44100, 48000, 96000, 192000):  # 192000 is 48 kHz with 4x oversampling
            pitch = self.tuner(rate)
            for hz in (55, 82.41, 329.63):
                with self.subTest(rate=rate, hz=hz):
                    self.readings(pitch, silence(.2 * rate / RATE))
                    # Half a second with overtones, then a plain sine, as a string sounds once it fades
                    note = array.array('f', (sum(a * math.sin(2 * math.pi * hz * k * i / rate) for k, a in
                                                 ((1, .03), (2, .08), (3, .06), (4, .03)) if k == 1 or i < rate // 2)
                                             for i in range(rate)))
                    seen = [1200 * math.log2(max(p, 1) / hz) for p in self.readings(pitch, note)]
                    second = rate / BLOCK
                    settled = seen[int(.12 * second):int(.48 * second)] + seen[int(.65 * second):]
                    self.assertLess(max(map(abs, settled)), .5)

    def test_tuner_ignores_hiss_and_forgets_the_last_note(self):
        import random
        pitch = self.tuner(RATE)
        hiss = random.Random(1)
        self.assertEqual(max(self.readings(pitch, [hiss.gauss(0, .001) for _ in range(RATE)])), 0)
        self.assertGreater(self.readings(pitch, tone(110, .3))[-1], 109)
        self.enable(False)
        self.play(silence(.1))
        self.enable(True)
        self.assertEqual(max(self.readings(pitch, silence(.3))), 0)

    # ---- amps ----

    def test_more_gain_never_turns_an_amp_clean(self):
        self.command('SetChain Amp1 NAM AmpTone Level Cabinet')
        note = tone(200, .3)
        for capture in CAPTURES:
            self.command(f'SetParam NAM Model {capture[:-4]}')
            driven, level = {}, {}
            for gain in (12, 20, 24, 28, 32, 36, 40):
                self.command(f'SetParam NAM Gain {gain}')
                out = self.play(note)[-RATE // 5:]
                driven[gain], level[gain] = distortion(out, 200), db(rms(out))
            with self.subTest(capture=capture):
                self.assertGreater(min(driven.values()), .9 * driven[12], driven)
                self.assertLess(max(level.values()) - level[12], 6, level)

    def test_normal_playing_is_not_touched_by_the_drive_limit(self):
        self.command('SetChain Amp1 NAM AmpTone Level Cabinet')
        self.command('SetParam NAM Model BossWN-standard')
        quiet = self.play(tone(200, .2, .7))
        self.command('SetParam NAM Gain 6.0206')
        self.play(silence(.2))
        self.command('SetParam NAM Gain 0')
        self.play(silence(.2))
        self.assertLess(rms([a - b for a, b in zip(quiet[4800:], self.play(tone(200, .2, .7))[4800:])]), 1e-5)

    def test_an_empty_parallel_amp_is_silent(self):
        self.command('SetGlobalChain MasterChain MasterIn Chain Input SplitChain Split1 BranchChain Branch1 '
                     'Chain Output MasterChain MasterOut')
        self.command('SetChain Split1 NAM AmpTone Level Cabinet')
        self.command('SetChain Branch1 NAM_2 AmpTone_2 Level_2 Cabinet_2')
        self.assertLess(max(map(abs, self.play(tone(200, .1)))), 1e-7)
        self.command('SetParam NAM Model BossWN-standard')
        self.play(tone(200, .1))
        self.assertGreater(rms(self.play(tone(200, .1))), .01)
        # Switching an amp off silences its lane, and the fade leaves nothing behind
        self.command('SetParam NAM Enabled 0')
        self.play(tone(200, .1))
        self.assertLess(max(map(abs, self.play(tone(200, .1)))), 1e-7)

    # ---- cabinet and mics ----

    def treble_burst(self, samples, start):
        """The loudest 1 ms above roughly 5 kHz from a point on, against the note's own peak. A click is one."""
        for _ in range(3):  # Three first-order high-passes
            state, previous, passed = 0, 0, []
            for v in samples:
                state = .6 * (state + v - previous)
                previous = v
                passed.append(state)
            samples = passed
        return max(rms(samples[i:i + 48]) for i in range(start, len(samples) - 48, 48)) / .15

    def test_mics_add_nothing_of_their_own(self):
        global BLOCK
        usual = BLOCK
        try:
            for BLOCK in (64, 256, 480):
                self.pedal('MicSim')
                out = self.play(tone(110, 1, .15))[-RATE // 2:]
                with self.subTest(block=BLOCK):
                    self.assertLess(distortion(out, 110), .001)
        finally:
            BLOCK = usual

    def test_moving_a_mic_while_playing_does_not_click(self):
        for name in ('Mic A Position', 'Mic A Angle', 'Mic A Distance', 'Mic A Phase', 'Mic Blend'):
            self.pedal('MicSim')
            note = tone(110, .8, .15)
            out = self.play(note[:9600])
            for i in range(30):  # Half a second from one end to the other
                self.lib.SetParameterValue(self.parameters[name], (i + 1) / 30)
                out += self.play(note[9600 + 768 * i:9600 + 768 * (i + 1)])
            with self.subTest(control=name):
                self.assertLess(db(self.treble_burst(out, 4800)), -50)

    def test_mic_placement_does_what_a_mic_does(self):
        def levels(**values):
            self.pedal('MicSim', **{'Mic Blend': 0, **{k.replace('_', ' '): v for k, v in values.items()}})
            return [db(partial(self.play(tone(hz, .3))[-RATE // 5:], hz) / .1) for hz in (80, 1000, 6000, 10000)]
        centre, edge = levels(Mic_A_Position=0), levels(Mic_A_Position=1)
        self.assertTrue(all(a - b > 10 for a, b in zip(centre[2:], edge[2:])), 'the edge is darker, all the way up')
        self.assertLess(max(abs(a - b) for a, b in zip(centre[:2], edge[:2])), 1.5)
        straight, tilted = levels(), levels(Mic_A_Angle=1)
        self.assertTrue(straight[2] - tilted[2] > 6 and straight[3] - tilted[3] > 12, 'off axis is darker')
        far, close = levels(), levels(Mic_A_Distance=1)
        self.assertTrue(6 < close[0] - far[0] < 9, 'closer has more bass')
        self.assertLess(max(abs(a - b) for a, b in zip(close[1:], far[1:])), .5)
        # Two mics in the same place, one with its polarity turned, cancel
        self.pedal('MicSim', **{'Mic B': 0, 'Mic B Phase': 1})
        self.play(tone(200, .2))
        self.assertLess(max(map(abs, self.play(tone(200, .2)))), 1e-4)

    def test_changing_the_capture_or_the_cabinet_while_playing_does_not_click(self):
        for name, decay in (('a', 200), ('b', 90)):
            with wave.open(os.path.join(self.folder, 'Cabinets', name + '.wav'), 'wb') as file:
                file.setparams((1, 2, RATE, 0, 'NONE', ''))
                file.writeframes(struct.pack('<2000h', *(int(9000 * math.exp(-i / decay) * math.cos(i * .2)) for i in range(2000))))
        self.lib.DeleteProcessor(self.processor)  # The library is read as the engine starts
        self.processor = self.lib.CreateProcessor(self.folder if os.name == 'nt' else self.folder.encode())
        self.lib.SetMaxAudioBufferSize(self.processor, 4096)
        self.lib.InitProcessor(self.processor, RATE)
        self.command('SetGlobalChain MasterChain MasterIn Chain Input Chain Amp1 Chain Output MasterChain MasterOut')
        self.command('SetChain Amp1 NAM AmpTone Level Cabinet')
        note = tone(110, .3, .15)
        for target, name, first, second, limit in (('Cabinet', 'Impulse', 'a', 'b', -45),
                                                   ('NAM', 'Model', 'BossWN-standard', 'BossWN-a2', -30)):
            self.command(f'SetParam {target} {name} {first}')
            self.play(note)
            before = self.play(note)
            self.command(f'SetParam {target} {name} {second}')
            out = before + self.play(note)
            with self.subTest(target=target):
                self.assertNotEqual(list(before), list(self.play(note)))
                self.assertLess(db(self.treble_burst(out, len(before) - 480) * .15 / max(map(abs, before))), limit)

    # ---- pedals ----

    def test_every_pedal_control_changes_the_sound(self):
        # A decaying note with some hiss, so gates and compressors have something to do
        seed, source = 1, array.array('f')
        for i in range(int(RATE * .7)):
            seed = (seed * 1103515245 + 12345) & 0x7fffffff
            note = math.sin(2 * math.pi * 110 * i / RATE) + .4 * math.sin(2 * math.pi * 1320 * i / RATE)
            source.append(.2 * note * math.exp(-i / 3500) + .0002 * (seed / 0x3fffffff - 1))
        for effect, rows in self.pedals.items():
            for name, unit, *_ in rows:
                if unit == 'file':
                    continue
                with self.subTest(effect=effect, control=name):
                    takes = []
                    for low in (True, False):
                        self.pedal(effect, **({'Shift': 7} if effect == 'PitchShift' and name != 'Shift' else {}))
                        parameter = self.parameters[name]
                        bound = self.lib.GetParameterMinValue if low else self.lib.GetParameterMaxValue
                        self.lib.SetParameterValue(parameter, bound(parameter))
                        takes.append(self.play(source))
                        self.assertTrue(all(map(math.isfinite, takes[-1])))
                    self.assertGreater(rms([a - b for a, b in zip(*takes)]), 1e-4 * rms(source))

    def test_defaults_do_not_blast_the_next_block(self):
        source = array.array('f', (v * math.exp(-(i % 24000) / 9000) for i, v in enumerate(tone(147, 1, .25))))
        for effect in self.pedals:
            if effect in ('Boost', 'Wah'):  # Louder on purpose: 10 dB of boost, and the wah's own peak
                continue
            with self.subTest(effect=effect):
                self.pedal(effect)
                self.assertLess(abs(db(rms(self.play(source))) - db(rms(source))), 7.5)

    def test_drive_level_is_a_volume_knob(self):
        source = array.array('f', (v * math.exp(-(i % 24000) / 9000) for i, v in enumerate(tone(147, 1, .25))))
        for effect in ('Screamer', 'Distortion', 'Fuzz'):
            with self.subTest(effect=effect):
                gains = []
                for turn in (0, .25, .5, .75, 1):
                    self.pedal(effect)
                    level = self.parameters['Level']
                    low, high = self.lib.GetParameterMinValue(level), self.lib.GetParameterMaxValue(level)
                    self.lib.SetParameterValue(level, low + (high - low) * turn ** self.lib.GetParameterRangePower(level))
                    self.play(source)  # The knob glides from its last position
                    gains.append(db(rms(self.play(source))) - db(rms(source)))
                self.assertLess(gains[0], -50)  # Silent at zero, near the guitar at noon, a boost at the top
                self.assertLess(abs(gains[2]), 5)
                self.assertTrue(10 < gains[4] < 24, gains)
                self.assertTrue(all(a + 2 < b for a, b in zip(gains, gains[1:])), gains)

    def test_drives_add_no_false_notes_high_on_the_neck(self):
        # 2637 Hz is the 24th fret of the high E. What is not one of its harmonics folded back from above 24 kHz
        for effect, values in (('Screamer', {'Tone': 5000}), ('Distortion', {'Tone': 1}), ('Fuzz', {})):
            with self.subTest(effect=effect):
                self.pedal(effect, **values)
                out = self.play(tone(2637, .6, .2))[RATE // 10:]
                false = max(partial(out, 2 * RATE - 2637 * k) if 0 < 2 * RATE - 2637 * k < 20000 else 0 for k in range(28, 37))
                folded = max(partial(out, abs(RATE - 2637 * k)) for k in range(11, 26) if 60 < abs(RATE - 2637 * k) < 20000)
                self.assertLess(db(max(false, folded)) - db(partial(out, 2637)), -45)

    def test_octaves_and_shifts_are_in_tune(self):
        def cents(samples, expected):
            best = max((partial(samples, expected * 2 ** (k / 1200)), k) for k in range(-400, 401, 10))
            return best[1]
        for hz in (82.4, 110, 196, 330):
            for values, ratio in (({'Sub': 100, 'Dry': 0}, .5), ({'Sub': 0, 'Dry': 0, 'Up': 100}, 2)):
                with self.subTest(note=hz, ratio=ratio):
                    self.pedal('Octave', **values)
                    self.assertLessEqual(abs(cents(self.play(tone(hz, .8))[-RATE // 2:], hz * ratio)), 10)
        self.pedal('PitchShift', Shift=-5)
        self.assertLessEqual(abs(cents(self.play(tone(440, .8))[-RATE // 2:], 440 * 2 ** (-5 / 12))), 10)

    def test_fuzz_octave_doubles_the_note_and_leaves_no_offset(self):
        for octave in (0, 1):
            for bias in (0, .5, 1):
                self.pedal('Fuzz', Octave=octave, Bias=bias)
                out = self.play(tone(220, 1))[-RATE // 2:]
                with self.subTest(octave=octave, bias=bias):
                    self.assertLess(abs(sum(out) / len(out)), .01 * rms(out))
                    if octave and bias == .5:
                        self.assertGreater(partial(out, 440), 4 * partial(out, 220))

    def test_tremolo_keeps_its_speed_for_a_whole_session(self):
        self.pedal('Tremolo', Speed=5, Depth=1)
        rest = silence(60)
        for _ in range(12):
            self.play(rest)
        out = self.play(tone(480, 2, .2))
        level = [rms(out[i:i + 480]) for i in range(0, len(out), 480)]  # 100 a second
        mean = sum(level) / len(level)
        self.assertGreater(max(level), 5 * min(level))
        self.assertEqual(sum(a < mean <= b for a, b in zip(level, level[1:])), 10)

    def test_delay_time_and_eq_gain_are_what_the_panel_says(self):
        for ms in (100, 750, 1500):
            self.pedal('Delay', Delay=ms, FBack=0, Mix=1, Warm=0)
            out = self.play(array.array('f', [.5]) + silence(ms / 1000 + .1))
            echo = max(range(200, len(out)), key=lambda i: abs(out[i]))
            self.assertAlmostEqual(echo * 1000 / RATE, ms, delta=.2)
        for effect, name, hz in (('EQ-7', '800', 800), ('BEQ-7', '120', 120)):
            self.pedal(effect, **{name: 12})
            self.assertAlmostEqual(db(partial(self.play(tone(hz, .5))[-RATE // 4:], hz) / .1), 12, delta=.2)

    def test_gates_let_the_pick_attack_through(self):
        for effect in ('NoiseGate', 'SimpleGate'):
            self.pedal(effect, Thresh=-50)
            self.play(silence(.2))
            source = array.array('f', (.25 * math.sin(2 * math.pi * 700 * i / RATE) for i in range(480)))
            with self.subTest(effect=effect):
                self.assertGreater(db(rms(self.play(source))) - db(rms(source)), -3)

    def test_synced_controls_follow_the_tempo_and_presets_keep_it(self):
        def value(name):
            return self.lib.GetParameterValue(self.parameters[name])
        self.command('SetBPM 100')
        self.pedal('Tremolo')
        self.command(f'SetParam {self.id} Speed 1/2')
        self.assertAlmostEqual(value('Speed'), 100 / 60 * 2, places=3)
        self.pedal('Delay')
        self.command(f'SetParam {self.id} Delay 3/4')
        self.assertAlmostEqual(value('Delay'), 450, delta=.01)
        self.command('SetBPM 120')
        self.assertAlmostEqual(value('Delay'), 375, delta=.01)
        self.command('SetBPM 20')  # Slower than the pedal can go
        self.assertAlmostEqual(value('Delay'), 2000, delta=.01)

        self.command('SetBPM 120')
        self.command('SavePreset Tempo')
        saved = (Path(self.folder) / 'Presets/Tempo').read_text()
        self.assertIn('SetBPM 120', saved)
        self.command('SetBPM 90')
        self.command('LoadPreset Tempo')
        for _ in range(400):
            self.play(silence(.01))
            if not self.lib.IsPresetLoading(self.processor):
                break
            time.sleep(.005)
        self.assertEqual((self.lib.GetBPM(self.processor), round(value('Delay'))), (120, 375))

        # A preset with nothing synced leaves the tempo alone
        self.command(f'SetParam {self.id} Delay 300')
        self.command('SavePreset Free')
        self.assertNotIn('SetBPM', (Path(self.folder) / 'Presets/Free').read_text())

    def test_a_preset_brings_back_the_mics_and_their_midi(self):
        """Their controls have spaces in the name: they were saved, and never read back."""
        placed = {'Mic A': 2, 'Mic A Position': .9, 'Mic A Angle': .2, 'Mic A Distance': .7, 'Mic A Phase': 1,
                  'Mic B': 1, 'Mic B Position': .1, 'Mic B Angle': .4, 'Mic B Distance': .3, 'Mic Blend': .25}
        self.pedal('MicSim', **placed)
        self.command(f'MapController 7 {self.id} Mic A Angle')
        self.command('SavePreset Mics')
        for name in placed:
            self.lib.SetParameterValue(self.parameters[name], 0)
        self.command('LoadPreset Mics')
        for _ in range(400):
            self.play(silence(.01))
            if not self.lib.IsPresetLoading(self.processor):
                break
            time.sleep(.005)
        for name, value in placed.items():
            with self.subTest(control=name):
                self.assertAlmostEqual(self.lib.GetParameterValue(self.parameters[name]), value, places=5)
        self.command('SavePreset Again')
        self.assertIn(f'MapController 7 {self.id} Mic A Angle', (Path(self.folder) / 'Presets/Again').read_text())

    # ---- switching ----

    def test_editing_the_rig_while_it_plays(self):
        """A crash here takes the whole run down, as it took the app."""
        self.command('SetChain Amp1 Boost')
        self.command('SetParam Boost Gain 20')
        note = array.array('f', [.01] * BLOCK)
        self.play(note * 4)
        running, takes = [True], []

        def audio():
            while running[0]:
                takes.append(self.play(note)[-1])
        player = threading.Thread(target=audio)
        player.start()
        try:
            for i in range(3000):
                self.lib.CreatePlugin(self.processor, f'EQ-7_{i + 100}'.encode())
                self.command(f'SetChain Input EQ-7_{i + 100}')
                self.command('SetGlobalChain MasterChain MasterIn Chain Input Chain Amp1 Chain Output MasterChain MasterOut')
                if i >= 20:
                    self.command(f'ReleasePlugin EQ-7_{i + 80}')
        finally:
            running[0] = False
            player.join()
        self.assertGreater(len(takes), 20)
        self.assertGreater(min(takes), .05, 'the dry guitar came through while the rig was being edited')

    def test_switching_a_pedal_neither_clicks_nor_brings_back_old_sound(self):
        for effect in self.pedals:
            values = {'Shift': 5} if effect == 'PitchShift' else {'100': 12} if effect == 'EQ-7' else {}
            with self.subTest(effect=effect):
                self.pedal(effect, **values)
                note = tone(110, .3, .2)
                before = self.play(note[:9600])
                self.enable(False)
                after = self.play(note[9600:])
                usual = max(max(abs(a - b) for a, b in zip(x, x[1:])) for x in (before[-4800:], note))
                self.assertLess(abs(after[0] - before[-1]), 2 * usual)
                self.play(silence(1))
                self.enable(True)
                self.assertLess(max(map(abs, self.play(silence(.3)))), 1e-4)

    def test_one_bad_sample_does_not_silence_the_rig(self):
        for effect in ('Reverb', 'Delay', 'Wah', 'EQ-7', 'ConvoReverb'):
            self.pedal(effect)
            usual = rms(self.play(tone(220, .2))[-4800:])
            bad = tone(220, .01)
            bad[3] = math.nan
            self.assertTrue(all(map(math.isfinite, self.play(bad))))
            with self.subTest(effect=effect):
                self.assertAlmostEqual(db(rms(self.play(tone(220, .2))[-4800:])), db(usual), delta=3)


if __name__ == '__main__':
    unittest.main()
