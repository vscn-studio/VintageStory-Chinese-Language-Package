import importlib.util
import json
import tempfile
import unittest
import sys
from pathlib import Path
from unittest.mock import patch

SCRIPT = Path(__file__).parents[2] / ".github" / "scripts" / "mod_version_check.py"
spec = importlib.util.spec_from_file_location("mod_version_check", SCRIPT)
modcheck = importlib.util.module_from_spec(spec)
assert spec and spec.loader
sys.modules[spec.name] = modcheck
spec.loader.exec_module(modcheck)


class ModVersionCheckTests(unittest.TestCase):
    def test_scan_uses_real_mod_id_and_collects_versions_and_authors(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp) / "projects" / "assets" / "sample" 
            for version in ("1.0.0", "1.2.0"):
                lang = root / version / "samplemod" / "lang"
                lang.mkdir(parents=True)
                (lang / "zh-cn.json").write_text("{}", encoding="utf-8")
                (lang.parent / "README.txt").write_text("Alice\n", encoding="utf-8")
            result = modcheck.scan_translations(root.parent)
            self.assertEqual(1, len(result))
            self.assertEqual("samplemod", result[0].mod_id)
            self.assertEqual(("1.0.0", "1.2.0"), result[0].versions)
            self.assertEqual("1.2.0", result[0].latest_translation)
            self.assertEqual(("Alice",), result[0].contributors)

    def test_author_builtin_marker_is_detected_for_highest_version(self):
        with tempfile.TemporaryDirectory() as temp:
            assets = Path(temp)
            lang = assets / "sample" / "2.0.0" / "samplemod" / "lang"
            lang.mkdir(parents=True)
            (lang / "builtin").touch()
            result = modcheck.scan_translations(assets)
            self.assertTrue(result[0].builtin)

    def test_fetch_uses_mod_id_endpoint_and_selects_latest_release(self):
        payload = {
            "statuscode": 200,
            "mod": {
                "modid": 321,
                "name": "Sample Mod",
                "urlalias": "sample-mod",
                "releases": [
                    {"modversion": "2.0.0", "created": "2025-01-01T00:00:00Z"},
                    {"modversion": "2.1.0", "created": "2025-02-01T00:00:00Z"},
                ],
            },
        }
        class Response:
            def __enter__(self): return self
            def __exit__(self, *args): return False
            def read(self): return json.dumps(payload).encode()
        with patch.object(modcheck.urllib.request, "urlopen", return_value=Response()) as open_url:
            result = modcheck.fetch_mod_site_info("samplemod")
        self.assertEqual("2.1.0", result.latest_version)
        self.assertEqual("https://mods.vintagestory.at/sample-mod", result.homepage)
        self.assertIn("/api/mod/samplemod", open_url.call_args.args[0].full_url)

    def test_fetch_falls_back_to_numeric_mod_id_when_alias_is_missing(self):
        payload = {
            "statuscode": 200,
            "mod": {
                "modid": 456,
                "name": "Sample Mod",
                "urlalias": None,
                "releases": [{"modversion": "1.0.0", "created": "2025-01-01T00:00:00Z"}],
            },
        }
        class Response:
            def __enter__(self): return self
            def __exit__(self, *args): return False
            def read(self): return json.dumps(payload).encode()
        with patch.object(modcheck.urllib.request, "urlopen", return_value=Response()):
            result = modcheck.fetch_mod_site_info("samplemod")
        self.assertEqual("https://mods.vintagestory.at/show/mod/456", result.homepage)

    def test_table_contains_versions_and_mod_id(self):
        item = modcheck.Translation("sample", "samplemod", ("1.0.0",), "1.0.0", ("Alice",), False)
        site = modcheck.ModSiteInfo("Sample Mod", "2.0.0", "https://mods.vintagestory.at/sample", "")
        report = modcheck.render_markdown([item], {"samplemod": site})
        self.assertIn("`samplemod`", report)
        self.assertIn("2.0.0", report)
        self.assertIn("需更新", report)


if __name__ == "__main__":
    unittest.main()
