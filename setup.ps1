# Downloads the speech engine and English model (about 157 MB), then builds Dictate.exe.
# Anything already in place is kept. Every download is checked against a known SHA-256.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

function Get-Verified($Url, $OutFile, $Sha256) {
  $part = "$OutFile.part"
  Invoke-WebRequest $Url -OutFile $part -UseBasicParsing
  if ((Get-FileHash $part -Algorithm SHA256).Hash -ne $Sha256) { Remove-Item $part; throw "Checksum mismatch for $Url" }
  Move-Item $part $OutFile -Force
}

$engine = Join-Path $PSScriptRoot 'whisper'
if (-not (Test-Path (Join-Path $engine 'whisper-server.exe'))) {
  Write-Host 'Downloading whisper.cpp (9 MB)...'
  $zip = Join-Path $PSScriptRoot 'whisper-bin-x64.zip'
  $tmp = Join-Path $PSScriptRoot 'whisper-unpacked'
  Get-Verified 'https://github.com/ggml-org/whisper.cpp/releases/download/b5907/whisper-bin-x64.zip' $zip 'ecca07b277d943e9b9f4712856a144b857271a6b333104e511e1988e80db582b'
  Expand-Archive $zip $tmp -Force
  $src = (Get-ChildItem $tmp -Recurse -Filter 'whisper-server.exe' | Select-Object -First 1).DirectoryName
  New-Item -ItemType Directory -Force $engine | Out-Null
  Copy-Item (Join-Path $src 'whisper-server.exe'), (Join-Path $src 'whisper.dll'), (Join-Path $src 'ggml*.dll') $engine
  Remove-Item $zip
  Remove-Item $tmp -Recurse
}

$model = Join-Path $PSScriptRoot 'model.bin'
if (-not (Test-Path $model)) {
  Write-Host 'Downloading the English speech model (148 MB)...'
  Get-Verified 'https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-base.en.bin' $model 'a03779c86df3323075f5e796cb2ce5029f00ec8869eee3fdfb897afe36c6d002'
}

if (Test-Path (Join-Path $PSScriptRoot 'Dictate.exe')) { Write-Host 'Dictate.exe already exists. Run build.ps1 to rebuild it.' }
else {
  & (Join-Path $PSScriptRoot 'build.ps1')
  if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}
Write-Host 'Done. Open Dictate.exe to start.'
