import io
import os
from pathlib import Path
import shutil
import subprocess
import sys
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

    def run_rtm_export(self, root, omit=None):
        """Run the real RTM dispatch and export/result tail; stub only external tools.

        Dependency downloads/copying are outside this test. Unity exports a supplied
        archive; the helper, actual shell footer, git identity and result output run.
        No artifact upload, webhook or real Unity process is allowed.
        """
        root = Path(root)
        fixture, _ = self.package(root, omit=omit)
        sdk = root / 'sdk'
        build = sdk / 'ci/build'
        build.mkdir(parents=True)
        (sdk / 'tempDir/project').mkdir(parents=True)
        sources = Path(__file__).parent
        shutil.copyfile(sources / 'build_mac.sh', build / 'build_mac.sh')
        shutil.copyfile(sources / 'unity_demo_result.py', build / 'unity_demo_result.py')
        full_script = (sources / 'rtm-build.sh').read_text()
        start = full_script.rindex('$UNITY_DIR/Unity -quit -batchmode -nographics -openProjects "./project" -exportPackage "Assets"')
        (build / 'rtm-build.sh').write_text('set -e\ncd tempDir\n' + full_script[start:])
        example = root / 'agora-unity-quickstart'
        example.mkdir()
        subprocess.run(['git', 'init', '-q', str(example)], check=True)
        subprocess.run(['git', '-C', str(example), '-c', 'core.hooksPath=/dev/null',
                        '-c', 'user.name=Demo test', '-c', 'user.email=demo@example.test',
                        'commit', '-q', '--allow-empty', '-m', 'fixture'], check=True)
        commit = subprocess.check_output(['git', '-C', str(example), 'rev-parse', 'HEAD'], text=True).strip()
        tools = root / 'tools'
        tools.mkdir()
        unity = tools / 'Unity'
        unity.write_text('#!' + sys.executable + '\nimport os,shutil,sys\nshutil.copyfile(os.environ["FIXTURE"], "project/" + sys.argv[-1])\n')
        unity.chmod(0o700)
        for command in ['7za', 'curl']:
            stub = tools / command
            stub.write_text('#!/bin/sh\nexit 0\n')
            stub.chmod(0o700)
        workspace = root / 'workspace'
        workspace.mkdir()
        marker = workspace / 'upload-called'
        (workspace / 'artifactory_utils.py').write_text(
            'from pathlib import Path\nPath(' + repr(str(marker)) + ').touch()\n'
            'print("https://example.test/Agora_Unity_RTM_SDK_fixture.zip")\n')
        env = dict(os.environ, RTC='false', RTM='true', ROOT=str(sdk), UNITY_DIR=str(tools),
                   PLUGIN_NAME='Agora-RTM-Plugin', WORKSPACE=str(workspace), FIXTURE=str(fixture),
                   SDK_VERSION='2.3.1', BRAND='Agora', BUILD_NUMBER='fixture', build_date='20261204',
                   SUFFIX='', FINAL_SUFFIX='', agora_unity_quickstart_branch='release/rtm-2.x',
                   PATH=str(tools) + os.pathsep + os.environ['PATH'])
        run = subprocess.run(['bash', 'ci/build/build_mac.sh'], cwd=sdk, env=env,
                             capture_output=True, text=True, timeout=15)
        return run, commit, marker.exists()

    def test_actual_rtm_dispatch_exports_demo_result(self):
        with tempfile.TemporaryDirectory() as root:
            run, commit, uploaded = self.run_rtm_export(root)
            self.assertEqual(run.returncode, 0, run.stderr[-2000:])
            result = run.stdout.split('[Pipeline Center]JOB_RESULT_TEXT START\n', 1)[1].split('[Pipeline Center]JOB_RESULT_TEXT END', 1)[0]
            self.assertIn('Embedded Unity Demo:', result)
            self.assertIn('API-Example/RtmHomeScene.unity', result)
            self.assertIn('Example ref: release/rtm-2.x', result)
            self.assertIn('Example commit: ' + commit, result)
            self.assertEqual(result.count('Unity SDK Download URL:'), 1)
            self.assertTrue(uploaded)

    def test_rtm_export_rejects_missing_demo_before_upload(self):
        with tempfile.TemporaryDirectory() as root:
            run, _, uploaded = self.run_rtm_export(root, lambda path, name: path.endswith('HomeScene.unity'))
            self.assertNotEqual(run.returncode, 0)
            self.assertFalse(uploaded)
            self.assertNotIn('[Pipeline Center]JOB_RESULT_TEXT START', run.stdout)

if __name__ == "__main__":
    unittest.main()
