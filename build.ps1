param([switch]$Check)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$assets = (Resolve-Path -LiteralPath '.\kws\assets').Path
$code = @(Get-ChildItem -LiteralPath '.\src' -Filter '*.cs' | ForEach-Object FullName) + @('kws\WakeListener.cs')
$opts = @('/nologo','/codepage:65001','/platform:x64','/define:SHERPA','/optimize+','/win32manifest:app.manifest','/win32icon:app.ico','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Web.Extensions.dll',"/r:$assets\sherpa-onnx.dll")
foreach ($file in (Get-ChildItem -LiteralPath $assets -File -Recurse)) {
    $rel = $file.FullName.Substring($assets.Length + 1).Replace('\','/')
    if ($rel -match '^(model|licenses)/[^/]+$|^(sherpa-onnx(-c-api)?|onnxruntime)\.dll$') {
        $opts += "/resource:$($file.FullName),assets/$rel"
    }
}
$build = New-Item -ItemType Directory -Force -Path '.\build'
if ($Check) {
    $speech = (Get-ChildItem "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Speech" -File -Filter 'System.Speech.dll' -Recurse | Select-Object -First 1).FullName
    $opts += @('/target:exe','/out:build\Verify.exe','/main:DotWake.Verify','tests\Verify.cs','tests\SpeechTests.cs','tests\HotkeyTest.cs','tests\SignalTests.cs','tests\CalibrationTests.cs',"/r:$speech")
} else {
    $opts += @('/target:winexe','/out:build\小唤.exe')
}
& $compiler @opts @code
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
if ($Check) {
    & '.\build\Verify.exe'
    if ($LASTEXITCODE -ne 0) { throw 'Checks failed' }
}
