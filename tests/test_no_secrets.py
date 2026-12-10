"""The repository must never contain keys, private studio material, game assets or local personal paths."""
import os
import re
import unittest

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '..'))
FORBIDDEN = [
    (re.compile(r'gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}'), 'GitHub token'),
    (re.compile(r'\bsk-[A-Za-z0-9_\-]{16,}'), 'API key'),
    (re.compile(r'-----BEGIN [A-Z ]*PRIVATE KEY-----'), 'private key'),
    (re.compile(r'[A-Za-z0-9._%+-]+@(gmail|yandex|mail|outlook|hotmail)\.[a-z]+', re.I), 'e-mail address'),
    (re.compile(r'C:[\\/]+Users[\\/]+[A-Za-z]', re.I), 'local user profile path'),
]
BINARY = {'.wav', '.ogg', '.mp3', '.flac', '.bank', '.fsb', '.assets', '.dds', '.webm', '.mp4', '.dll', '.exe', '.pdb', '.zip'}


class NoSecrets(unittest.TestCase):
    def test_tree(self):
        problems = []
        for dp, dirs, files in os.walk(ROOT):
            dirs[:] = [d for d in dirs if d not in ('.git', 'bin', 'obj', 'dist', 'publish', '__pycache__')]
            for f in files:
                p = os.path.join(dp, f)
                rel = os.path.relpath(p, ROOT)
                if os.path.splitext(f)[1].lower() in BINARY:
                    problems.append((rel, 'binary/audio/game file'))
                    continue
                if rel.replace(os.sep, '/') in ('tests/test_no_secrets.py',):
                    continue
                with open(p, encoding='utf-8', errors='ignore') as fh:
                    txt = fh.read()
                problems += [(rel, why) for rx, why in FORBIDDEN if rx.search(txt)]
        self.assertEqual(problems, [])


if __name__ == '__main__':
    unittest.main()
