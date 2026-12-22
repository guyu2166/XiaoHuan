param([switch]$Check)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$assets = (Resolve-Path -LiteralPath '.\kws\assets').Path
# The repository contains a split ZIP. Restore the verified runtime offline.
$runtime = Join-Path $assets 'onnxruntime.dll'
$expected = '7F66F939A881BAF4F46A2216496798EDF4A1429878B646D12674AA62F27D8A25'
if (-not (Test-Path -LiteralPath $runtime)) {
    Add-Type -AssemblyName System.IO.Compression
    $memory = New-Object System.IO.MemoryStream
    $zip = $null
    try {
        foreach ($part in @('001','002')) {
            $file = Join-Path $PSScriptRoot "kws\onnxruntime.dll.zip.$part"
            $bytes = [IO.File]::ReadAllBytes($file)
            $memory.Write($bytes,0,$bytes.Length)
        }
        $memory.Position = 0
        $zip = [IO.Compression.ZipArchive]::new($memory,[IO.Compression.ZipArchiveMode]::Read)
        $entry = $zip.GetEntry('onnxruntime.dll')
        if ($null -eq $entry -or $entry.Length -ne 17799168) { throw 'Unexpected ONNX Runtime archive' }
        $stream = $entry.Open()
        $buffer = New-Object System.IO.MemoryStream
        try {
            $stream.CopyTo($buffer)
            $buffer.Position = 0
            if ((Get-FileHash -InputStream $buffer -Algorithm SHA256).Hash -ne $expected) {
                throw 'Corrupt ONNX Runtime archive'
            }
            [IO.File]::WriteAllBytes($runtime,$buffer.ToArray())
        } finally { $stream.Dispose(); $buffer.Dispose() }
    } finally {
        if ($null -ne $zip) { $zip.Dispose() }
        $memory.Dispose()
    }
}
if ((Get-FileHash -LiteralPath $runtime -Algorithm SHA256).Hash -ne $expected) {
    throw 'ONNX Runtime checksum mismatch'
}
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
