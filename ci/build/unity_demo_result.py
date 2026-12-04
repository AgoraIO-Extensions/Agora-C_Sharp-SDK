#!/usr/bin/env python3
"""Verify the exported Demo and describe the existing SDK+Example delivery."""
import argparse
from pathlib import PurePosixPath
import subprocess
import tarfile


def inspect_package(package, plugin, rtc, rtm):
    if not rtc and not rtm:
        raise ValueError("Select RTC or RTM")
    records = {}
    # Read paths/metadata only; never extract untrusted archive paths to disk.
    with tarfile.open(package, "r|gz") as archive:
        for member in archive:
            directory, _, name = member.name.rpartition("/")
            record = records.setdefault(directory, {})
            if name == "pathname":
                if not member.isfile() or member.size > 8192:
                    raise ValueError("Invalid Unity asset pathname")
                record["path"] = archive.extractfile(member).read().decode("utf-8").strip()
            elif name in ("asset", "asset.meta"):
                record[name] = member.isfile() and member.size > 0
    prefix = "Assets/{}/API-Example/".format(plugin)
    paths = {}
    for record in records.values():
        path = record.get("path", "")
        if path.startswith(prefix):
            if ".." in PurePosixPath(path).parts or path in paths:
                raise ValueError("Invalid or duplicate Demo path: " + path)
            paths[path] = record
    entry = prefix + ("HomeScene.unity" if rtc else "RtmHomeScene.unity")
    scenes = sorted(p for p in paths if p.endswith(".unity"))
    scripts = [p for p in paths if p.endswith(".cs")]
    for path in scenes + scripts:
        if not paths[path].get("asset") or not paths[path].get("asset.meta"):
            raise ValueError("Missing Demo asset or metadata: " + path)
    if entry not in scenes or not scripts:
        raise ValueError("Demo entry scene or scripts missing from exported package")
    for selected, module in ((rtc, "Basic"), (rtm, "Rtm")):
        if selected and (not any("/Examples/" + module + "/" in p for p in scenes)
                         or not any("/Examples/" + module + "/" in p for p in scripts)):
            raise ValueError("Selected Demo module missing: " + module)
    return prefix.rstrip("/"), entry, scenes


def render_result(location, entry, scenes, example_ref, example_commit):
    if any(ord(c) < 32 for c in example_ref) or "[Pipeline Center]" in example_ref:
        raise ValueError("Invalid Example ref label")
    return "\n".join([
        "Embedded Unity Demo: API-Example source and scenes included in the SDK unitypackage",
        "Demo location: " + location,
        "Demo entry scene: " + entry,
        "Demo scenes verified: " + str(len(scenes)),
        "Example ref: " + example_ref,
        "Example commit: " + example_commit,
        "Run Demo: import the unitypackage into a Unity project, configure your test App ID/token, then open the entry scene and press Play.",
        "Delivery: embedded source/scenes; no standalone APK/IPA/EXE/App is produced by this Job.",
        "Verification: exported assets and metadata checked; device/runtime QA is not implied.",
    ])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--package", required=True)
    parser.add_argument("--plugin", required=True)
    parser.add_argument("--rtc", choices=["true", "false"], required=True)
    parser.add_argument("--rtm", choices=["true", "false"], required=True)
    parser.add_argument("--example-repo", required=True)
    parser.add_argument("--example-ref", default="")
    args = parser.parse_args()
    commit = subprocess.check_output(["git", "-C", args.example_repo, "rev-parse", "--verify", "HEAD"], text=True).strip()
    ref = args.example_ref or subprocess.check_output(["git", "-C", args.example_repo, "rev-parse", "--abbrev-ref", "HEAD"], text=True).strip()
    location, entry, scenes = inspect_package(args.package, args.plugin, args.rtc == "true", args.rtm == "true")
    print(render_result(location, entry, scenes, ref, commit))


if __name__ == "__main__":
    main()
