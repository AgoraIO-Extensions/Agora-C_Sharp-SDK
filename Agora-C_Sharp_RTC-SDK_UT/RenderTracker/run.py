"""Run real tracker/texture-manager code with Unity and Native boundaries stubbed.

Requires Mono's csc and mono on PATH. This checks managed behavior, not device ANRs.
"""

import pathlib
import subprocess
import tempfile


HERE = pathlib.Path(__file__).resolve().parent
CODE = HERE.parents[1] / "Agora-C_Sharp-RTC-SDK" / "Code"
SOURCES = [
    CODE / "Tools/AgoraRenderTrackerMgr.cs",
    CODE / "Tools/RenderTrackClock.cs",
    CODE / "Tools/AgoraOptional.cs",
    CODE / "Rtc/VideoRender/TextureManager.cs",
    CODE / "Rtc/VideoRender/TextureManagerYUV.cs",
    CODE / "Rtc/VideoRender/TextureManagerYUVA.cs",
    HERE / "BoundaryStubs.cs",
    HERE / "RenderTrackerTests.cs",
    *sorted((CODE / "Tools/litjson-0.17.0/src/LitJson").glob("*.cs")),
]


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(prefix="agora-render-tracker-") as directory:
        executable = pathlib.Path(directory) / "RenderTrackerTests.exe"
        subprocess.run(
            ["csc", "-nologo", "-langversion:latest",
             "-define:UNITY_ANDROID;RENDER_TRACKER_TEST", f"-out:{executable}",
             *map(str, SOURCES)],
            check=True,
        )
        subprocess.run(["mono", str(executable)], check=True)
