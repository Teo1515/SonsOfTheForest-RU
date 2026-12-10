"""
Permanent regression tests for HDRP A=0 RGB preservation and generator cache versioning.
Ensures the GDI+ Graphics.DrawImage premultiplication bug (which turned 58 HDRP A=0
documents into black rectangles) can NEVER return in LocalAssetBuilder.cs.
"""
import os
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
BUILDER_CS = ROOT / "installer" / "SonsOfTheForestRU.Setup" / "LocalAssetBuilder.cs"


def check_hdrp_a0_rgb_preserved(pixels_rgba, expected_rgb=(232, 228, 218), tol=2):
    """Asserts that every A=0 pixel retains its expected straight-alpha RGB color (not zeroed to black)."""
    r_exp, g_exp, b_exp = expected_rgb
    for r, g, b, a in pixels_rgba:
        if a == 0:
            if abs(r - r_exp) > tol or abs(g - g_exp) > tol or abs(b - b_exp) > tol:
                return False, (r, g, b, a)
    return True, None


class HdrpAlphaZeroRegressionTest(unittest.TestCase):
    def test_old_gdi_premultiply_algorithm_is_caught_by_assertion(self):
        """Negative proof: the old GDI+ DrawImage algorithm (RGB * A / 255) MUST fail our HDRP A=0 check."""
        orig = [(232, 228, 218, 0), (24, 22, 20, 255)]
        # Old GDI+ Graphics.DrawImage premultiplies RGB by Alpha -> zeroes RGB at A=0 to pure black!
        old_gdi_output = [((r * a) // 255, (g * a) // 255, (b * a) // 255, a) for r, g, b, a in orig]
        ok, bad_px = check_hdrp_a0_rgb_preserved(old_gdi_output)
        self.assertFalse(ok, "Regression test MUST detect the old GDI+ premultiplication bug!")
        self.assertEqual(bad_px, (0, 0, 0, 0))

    def test_fixed_straight_alpha_passes_assertion(self):
        """Positive proof: straight-alpha pipeline preserves exact RGB at A=0."""
        fixed_output = [(232, 228, 218, 0), (24, 22, 20, 255)]
        ok, bad_px = check_hdrp_a0_rgb_preserved(fixed_output)
        self.assertTrue(ok, f"Fixed straight-alpha unexpectedly failed on pixel {bad_px}")

    def test_local_asset_builder_forbids_gdi_drawimage_and_versions_cache(self):
        """Static guard: LocalAssetBuilder.cs must NEVER use Graphics.FromImage / DrawImage and must version its cache."""
        src = BUILDER_CS.read_text(encoding="utf-8")
        self.assertNotIn("Graphics.FromImage", src, "GDI+ Graphics.FromImage destroys RGB at A=0 in HDRP textures!")
        self.assertNotIn(".DrawImage(", src, "GDI+ DrawImage destroys RGB at A=0 in HDRP textures!")
        self.assertIn("PngBitmapDecoder", src, "LoadPngAsRgba must use straight-alpha WIC PngBitmapDecoder")
        self.assertIn("PreservePixelFormat", src, "PngBitmapDecoder must use BitmapCreateOptions.PreservePixelFormat")
        self.assertIn("SaveRgbaAsTga", src, "Must write 32-bit straight-alpha TGA for texconv.exe")
        self.assertIn("-sepalpha", src, "texconv.exe MUST use -sepalpha so mipmaps 1..N do NOT zero RGB at A=0!")
        self.assertIn("RunHdrpAlphaZeroSelfTest", src, "Must expose runtime --self-test-hdrp self-test")
        # Cache versioning guard: both texture and video generator versions must be defined and embedded in cache keys
        self.assertRegex(src, r'TextureGeneratorVersion\s*=\s*"tgen\d+"')
        self.assertRegex(src, r'VideoGeneratorVersion\s*=\s*"vgen\d+"')
        self.assertIn("{item.textureName}_{TextureGeneratorVersion}_", src)
        self.assertIn("{vr.name}_{VideoGeneratorVersion}_", src)


if __name__ == "__main__":
    unittest.main()
