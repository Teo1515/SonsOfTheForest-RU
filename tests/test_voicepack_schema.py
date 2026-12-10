"""voicepack.json schema used by the mod: entries with event path, non-empty file list, numeric gain, bool enabled."""
import json
import os
import unittest

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..'))
SAMPLE = os.path.join(ROOT, 'docs', 'voicepack.sample.json')


def validate(d):
    errs = []
    if not isinstance(d.get('entries'), list):
        return ['entries must be a list']
    seen = set()
    for i, e in enumerate(d['entries']):
        if not str(e.get('event', '')).startswith('event:/'):
            errs.append(f'#{i}: bad event path')
        if e.get('event') in seen:
            errs.append(f'#{i}: duplicate event')
        seen.add(e.get('event'))
        if not e.get('files') or not all(isinstance(f, str) and f.startswith('audio/') and f.endswith('.wav') for f in e['files']):
            errs.append(f'#{i}: files must be audio/*.wav')
        if not isinstance(e.get('gain', 1.0), (int, float)) or not 0 <= e.get('gain', 1.0) <= 4:
            errs.append(f'#{i}: gain out of range')
        if not isinstance(e.get('enabled', True), bool):
            errs.append(f'#{i}: enabled must be bool')
    return errs


class VoicePackSchema(unittest.TestCase):
    def test_sample(self):
        with open(SAMPLE, encoding='utf-8') as fh:
            self.assertEqual(validate(json.load(fh)), [])

    def test_detects_errors(self):
        self.assertTrue(validate({'entries': [{'event': 'x', 'files': []}]}))


if __name__ == '__main__':
    unittest.main()
