"""Offline test of install.ps1 / uninstall.ps1 on a FAKE game folder (never the real game).

Checks: install copies only package files and writes a hash record; update removes files dropped from the package;
an existing foreign file is never overwritten; uninstall removes only unchanged own files, keeps user-changed files,
other mods and game files.   python -m unittest tests/test_installer.py
"""
import hashlib
import json
import os
import shutil
import subprocess
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
CANDIDATES = [os.path.join(HERE, '..', 'installer', 'scripts'), os.path.join(HERE, '..', '..', 'mod', 'SonsOfTheForestRU', 'installer')]
SCRIPTS = next(os.path.abspath(p) for p in CANDIDATES if os.path.exists(os.path.join(p, 'install.ps1')))


def ps(script, *args):
    return subprocess.run(['powershell', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', os.path.join(SCRIPTS, script), *args],
                          capture_output=True, text=True)


def make_package(root, version, files):
    pkg = os.path.join(root, f'pkg_{version}', 'package')
    for rel, content in files.items():
        p = os.path.join(pkg, rel)
        os.makedirs(os.path.dirname(p), exist_ok=True)
        open(p, 'wb').write(content)
    json.dump(dict(mod='SonsOfTheForestRU', version=version), open(os.path.join(pkg, 'package.json'), 'w'))
    return pkg


class InstallerTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp(prefix='sotf_ru_test_')
        self.game = os.path.join(self.tmp, 'Sons Of The Forest')
        os.makedirs(os.path.join(self.game, '_Redloader'))
        os.makedirs(os.path.join(self.game, 'Mods', 'OtherMod'))
        open(os.path.join(self.game, 'SonsOfTheForest.exe'), 'wb').write(b'game')
        open(os.path.join(self.game, 'Mods', 'OtherMod.dll'), 'wb').write(b'other mod')
        open(os.path.join(self.game, 'Mods', 'OtherMod', 'data.json'), 'wb').write(b'{}')

    def tearDown(self):
        shutil.rmtree(self.tmp, ignore_errors=True)

    def snapshot(self, sub=''):
        out = {}
        for dp, _, fs in os.walk(os.path.join(self.game, sub)):
            for f in fs:
                p = os.path.join(dp, f)
                out[os.path.relpath(p, self.game)] = hashlib.sha256(open(p, 'rb').read()).hexdigest()
        return out

    def test_install_update_uninstall(self):
        before = self.snapshot()
        v1 = make_package(self.tmp, '0.1.0', {'Mods/SonsOfTheForestRU.dll': b'dll v1', 'Mods/SonsOfTheForestRU/voicepack.json': b'{}',
                                              'Mods/SonsOfTheForestRU/audio/a.wav': b'a1', 'Mods/SonsOfTheForestRU/audio/b.wav': b'b1'})
        r = ps('install.ps1', '-GameDir', self.game, '-PackageDir', v1)
        self.assertEqual(r.returncode, 0, r.stderr + r.stdout)
        self.assertTrue(os.path.exists(os.path.join(self.game, 'Mods', 'SonsOfTheForestRU', 'audio', 'b.wav')))
        rec = json.load(open(os.path.join(self.game, 'Mods', 'SonsOfTheForestRU', 'installed_files.json'), encoding='utf-8-sig'))
        self.assertEqual(len(rec['files']), 4)
        # update: b.wav dropped, a.wav changed
        v2 = make_package(self.tmp, '0.2.0', {'Mods/SonsOfTheForestRU.dll': b'dll v2', 'Mods/SonsOfTheForestRU/voicepack.json': b'{}',
                                              'Mods/SonsOfTheForestRU/audio/a.wav': b'a2'})
        r = ps('install.ps1', '-GameDir', self.game, '-PackageDir', v2)
        self.assertEqual(r.returncode, 0, r.stderr + r.stdout)
        self.assertFalse(os.path.exists(os.path.join(self.game, 'Mods', 'SonsOfTheForestRU', 'audio', 'b.wav')))
        self.assertEqual(open(os.path.join(self.game, 'Mods', 'SonsOfTheForestRU', 'audio', 'a.wav'), 'rb').read(), b'a2')
        # user changes one file -> uninstall must keep it
        open(os.path.join(self.game, 'Mods', 'SonsOfTheForestRU', 'voicepack.json'), 'wb').write(b'{"edited": true}')
        r = ps('uninstall.ps1', '-GameDir', self.game)
        self.assertEqual(r.returncode, 0, r.stderr + r.stdout)
        self.assertFalse(os.path.exists(os.path.join(self.game, 'Mods', 'SonsOfTheForestRU.dll')))
        self.assertTrue(os.path.exists(os.path.join(self.game, 'Mods', 'SonsOfTheForestRU', 'voicepack.json')))
        after = self.snapshot()
        for k, h in before.items():
            self.assertEqual(after.get(k), h, f'foreign/game file changed: {k}')

    def test_refuses_to_overwrite_foreign_file(self):
        os.makedirs(os.path.join(self.game, 'Mods', 'SonsOfTheForestRU'))
        open(os.path.join(self.game, 'Mods', 'SonsOfTheForestRU.dll'), 'wb').write(b'someone else')
        v1 = make_package(self.tmp, '0.1.0', {'Mods/SonsOfTheForestRU.dll': b'dll v1'})
        r = ps('install.ps1', '-GameDir', self.game, '-PackageDir', v1)
        self.assertNotEqual(r.returncode, 0)
        self.assertEqual(open(os.path.join(self.game, 'Mods', 'SonsOfTheForestRU.dll'), 'rb').read(), b'someone else')


if __name__ == '__main__':
    unittest.main()
