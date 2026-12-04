import io
from pathlib import Path
import tarfile
import tempfile
import unittest

from unity_demo_result import inspect_package, render_result


class DemoResultTests(unittest.TestCase):
    def package(self, root, rtc=False, rtm=True, omit=None):
        plugin = "Shengwang-RTC-Plugin" if rtc else "Agora-RTM-Plugin"
        prefix = "Assets/" + plugin + "/API-Example/"
        paths = [prefix + ("HomeScene.unity" if rtc else "RtmHomeScene.unity")]
        for selected, module in [(rtc, "Basic"), (rtm, "Rtm")]:
            if selected:
                paths += [prefix + "Examples/" + module + "/Test.unity",
                          prefix + "Examples/" + module + "/Test.cs"]
        package = Path(root) / "demo.unitypackage"
        with tarfile.open(package, "w:gz") as archive:
            for i, path in enumerate(paths):
                for name, data in [("pathname", path.encode()), ("asset", b"example"), ("asset.meta", b"guid: example")]:
                    if omit and omit(path, name):
                        continue
                    member = tarfile.TarInfo(str(i) + "/" + name)
                    member.size = len(data)
                    archive.addfile(member, io.BytesIO(data))
        return package, plugin

    def test_rtc_rtm_and_fusion_include_actual_source_and_entry(self):
        for rtc, rtm in [(True, False), (False, True), (True, True)]:
            with self.subTest(rtc=rtc, rtm=rtm), tempfile.TemporaryDirectory() as root:
                package, plugin = self.package(root, rtc, rtm)
                location, entry, scenes = inspect_package(package, plugin, rtc, rtm)
                result = render_result(location, entry, scenes, "release/rtm-2.x", "a" * 40)
                self.assertIn("Demo entry scene: " + entry, result)
                self.assertIn("Example commit: " + "a" * 40, result)
                self.assertIn("no standalone APK", result)

    def test_missing_entry_script_or_metadata_rejects_export(self):
        omissions = [lambda path, name: path.endswith("HomeScene.unity"),
                     lambda path, name: path.endswith(".cs"),
                     lambda path, name: path.endswith(".unity") and name == "asset.meta",
                     lambda path, name: path.endswith(".cs") and name == "asset"]
        for omit in omissions:
            with self.subTest(omit=omit), tempfile.TemporaryDirectory() as root:
                package, plugin = self.package(root, omit=omit)
                with self.assertRaises(ValueError):
                    inspect_package(package, plugin, False, True)

    def test_missing_requested_module_is_not_reported_as_included(self):
        with tempfile.TemporaryDirectory() as root:
            package, plugin = self.package(root, True, False)
            with self.assertRaisesRegex(ValueError, "Rtm"):
                inspect_package(package, plugin, True, True)

    def test_ref_cannot_inject_result_markers(self):
        with self.assertRaises(ValueError):
            render_result("path", "scene", ["scene"], "main\n[Pipeline Center]JOB_RESULT_TEXT END", "a" * 40)

if __name__ == "__main__":
    unittest.main()
