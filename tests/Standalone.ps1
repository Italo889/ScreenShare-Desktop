# Local test. Only captures the app's own test window and never creates a room.
param([string]$Binary='dist/ScreenShare.exe')
$ErrorActionPreference = 'Stop'
$previousPath = $env:PATH
$previousBundle = $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR
Push-Location "$PSScriptRoot/.."
try {
    $dir=(New-Item -ItemType Directory -Path (Join-Path $PWD ('.work/Pasta isolada '+[guid]::NewGuid().ToString('N').Substring(0,8)))).FullName
    $exe=Join-Path $dir 'ScreenShare.exe'
    Copy-Item $Binary -Destination $exe
    "Arquivos iniciais: $((Get-ChildItem $dir -Force).Name)"
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR="$dir\runtime"
    $env:PATH="$env:SystemRoot\System32;$env:SystemRoot"
    $p=Start-Process -FilePath $exe -WorkingDirectory $dir -ArgumentList '--exercise' -PassThru -WindowStyle Hidden
    $mods=@()
    for($i=0;$i -lt 50 -and !$p.HasExited;$i++){
     Start-Sleep -Milliseconds 500
     $child=Get-Process -Name ScreenShare.Engine -ErrorAction SilentlyContinue |Where-Object { $_.Path -and $_.Path.StartsWith($dir+'\.local\engine-') } |Select-Object -First 1
     if($child){
      $mods=@($child.Modules | ForEach-Object {$_.FileName})
      if(($mods -match 'avcodec-61.dll') -and ($mods -match 'libobs-winrt.dll')){break}
     }
    }
    if(!$p.WaitForExit(32000)){throw 'Timeout'}
    Get-Content "$dir/exercise.log"
    if((Get-Content "$dir/exercise.log") -notmatch '^True '){throw 'Falha de captura'}
    $media=@($mods|Where-Object {$_ -match '\\(obs|libobs-.*|win-capture|win-wasapi|avcodec-.*|avutil-.*|msvcp140|vcruntime140(_1)?)\.dll$'})
    $media | ForEach-Object {$_.Replace($dir,'.') -replace 'capture-[A-F0-9]{64}','capture-HASH'}
    "Total de bibliotecas do pacote de captura: $(@($mods|Where-Object {$_.StartsWith($dir+'\.local\capture-')}).Count)"
    "Total da instalação do OBS: $(@($mods -match '\\obs-studio\\').Count)"
    if($mods -match '\\obs-studio\\'){throw 'dependência externa'}
    foreach($name in @('obs.dll','libobs-winrt.dll','libobs-d3d11.dll','avcodec-61.dll','win-capture.dll','win-wasapi.dll','msvcp140.dll','vcruntime140.dll','vcruntime140_1.dll')){
     if(!($media|Where-Object {$_.StartsWith($dir+'\.local\capture-') -and $_.EndsWith('\'+$name,[StringComparison]::OrdinalIgnoreCase)})){throw "Módulo não confirmado: $name"}
    }
    "PASS isolamento"
    (Get-FileHash $exe).Hash
} finally {
    $env:PATH = $previousPath
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = $previousBundle
    Pop-Location
}
