$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$visualStudio = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if ($LASTEXITCODE -ne 0 -or -not $visualStudio) { throw 'MSVC tools are required for the test-only Iris transport' }
$developerCommand = Join-Path $visualStudio 'Common7\Tools\VsDevCmd.bat'
$source = (Resolve-Path 'Agora-C_Sharp_RTC-SDK_UT/managed/audio_track_shim.c').Path
$oldShim = $env:AGORA_TEST_SHIM_PATH
$oldSize = $env:AGORA_TEST_POINTER_SIZE
try {
    foreach ($arch in @('x86', 'x64')) {
        $output = Join-Path $env:RUNNER_TEMP "native-handle-$arch"
        New-Item -ItemType Directory -Force -Path $output | Out-Null
        $shim = Join-Path $output 'audio_track_shim.dll'
        $exports = Join-Path $output 'audio_track_shim.def'
        # A .def file also exports undecorated C names for the x86 resolver.
        @('EXPORTS', 'CallIrisApi', 'TestSetNativeHandle', 'TestLastData', 'TestLiveHandles',
          'CreateIrisEventHandler', 'DestroyIrisEventHandler', 'TestSetPointer', 'TestLastPointer',
          'TestScreenMode', 'TestScreenReleases') | Set-Content $exports -Encoding ascii
        & cmd /d /c "call `"$developerCommand`" -no_logo -arch=$arch -host_arch=x64 && cl /nologo /LD /utf-8 `"$source`" /Fo`"$output\shim.obj`" /link /OUT:`"$shim`" /IMPLIB:`"$output\shim.lib`" /DEF:`"$exports`""
        if ($LASTEXITCODE -ne 0) { throw "Native transport compilation failed: $arch" }
        dotnet publish Agora-C_Sharp_RTC-SDK_UT/managed/managed.csproj -c Release -p:StandaloneCSharp=true -r "win-$arch" --self-contained true -o $output
        if ($LASTEXITCODE -ne 0) { throw "Native handle test publish failed: $arch" }
        $executable = Join-Path $output 'managed.exe'
        if ($arch -eq 'x86') {
            # Enable LAA on this unsigned test-only apphost, matching the customer condition.
            $image = [IO.File]::ReadAllBytes($executable)
            $characteristics = [BitConverter]::ToInt32($image, 0x3c) + 22
            $flags = [uint16]([BitConverter]::ToUInt16($image, $characteristics) -bor 0x20)
            [BitConverter]::GetBytes($flags).CopyTo($image, $characteristics)
            [IO.File]::WriteAllBytes($executable, $image)
        }
        $env:AGORA_TEST_SHIM_PATH = $shim
        $env:AGORA_TEST_POINTER_SIZE = if ($arch -eq 'x86') { '4' } else { '8' }
        & $executable
        if ($LASTEXITCODE -ne 0) { throw "Native handle regressions failed: $arch" }
    }
} finally {
    $env:AGORA_TEST_SHIM_PATH = $oldShim
    $env:AGORA_TEST_POINTER_SIZE = $oldSize
}
