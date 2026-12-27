import csv
import json
import re
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
STOMPS = ROOT / 'Stompbox/stompbox-stomps'


class StudioPedals(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        data = (ROOT / 'docs/studio-pedals.js').read_text(encoding='utf-8')
        body = data.split('const pedals = ', 1)[1].strip().removesuffix(';')
        cls.pedals = json.loads(re.sub(r',(\s*[}\]])', r'\1', body))

    def test_pedal_scales(self):
        self.assertEqual(len(self.pedals), 25)
        self.assertEqual(sum(map(len, self.pedals.values())), 127)
        for effect, rows in self.pedals.items():
            for name, unit, low, high, initial, *power in rows:
                with self.subTest(effect=effect, control=name):
                    self.assertTrue(low <= initial <= high)
                    self.assertTrue(high > low or unit == 'file')
                    if name == 'Tone':
                        self.assertEqual(unit, 'dial')
                    if name == 'FBack':
                        self.assertEqual((unit, high), ('fraction', 0.95))
                    if effect.endswith('EQ-7'):
                        self.assertEqual((unit, low, high), ('dB', -15, 15))

    def test_symdsp_parameter_ranges(self):
        aliases = {'NoiseGate': 'MultiGate', 'SimpleGate': 'NoiseGate', 'HighLow': 'HighLowFilter'}
        native = {'PitchShift', 'Tremolo', 'Boost', 'Fuzz', 'EQ-7', 'BEQ-7', 'ConvoReverb'}
        for effect in self.pedals.keys() - native:
            header = STOMPS / 'SymDsp' / (aliases.get(effect, effect) + 'Dsp.h')
            lines = re.findall(r'^ +\{ ("\w+", .*?) \},', header.read_text(encoding='utf-8'), re.M)
            expected = {}
            for row in csv.reader(lines, skipinitialspace=True):
                if row[9] == 'false':  # Skip read-only meters.
                    expected[row[0]] = tuple(float(row[i]) for i in (2, 3, 1, 7))
            actual = {key: (low, high, initial, power[0] if power else 1)
                      for key, _, low, high, initial, *power in self.pedals[effect]}
            self.assertEqual(actual, expected, effect)
