# Build-time only. Do not package the PC's OBS installation, profiles or log files.
param(
    [string] $ObsZip = "$PSScriptRoot/.work/OBS-Studio-32.1.2-Windows-x64.zip",
    [string] $NoticesZip = "$PSScriptRoot/.work/obs-deps.zip",
    [string] $CrtDir
)
$ErrorActionPreference = 'Stop'
$work = (New-Item -ItemType Directory -Force -Path "$PSScriptRoot/.work").FullName

function Open-PinnedArchive($file,$url,$sha) {
    if(!(Test-Path -LiteralPath $file)){Invoke-WebRequest $url -OutFile $file}
    $path=(Resolve-Path -LiteralPath $file).Path
    if((Get-FileHash -LiteralPath $path).Hash -ne $sha){throw "SHA-256 inválido em $file"}
    return [IO.Compression.ZipFile]::OpenRead($path)
}
if(!$CrtDir){
    $vsRoot="${env:ProgramFiles(x86)}/Microsoft Visual Studio/2022/BuildTools/VC/Redist/MSVC"
    $CrtDir=(Get-ChildItem "$vsRoot/*/x64/Microsoft.VC143.CRT" | Sort-Object FullName -Descending | Select-Object -First 1).FullName
}
if(!$CrtDir){throw 'Informe a pasta de redistribuição x64 Microsoft.VC143.CRT.'}
$obs=Open-PinnedArchive $ObsZip 'https://github.com/obsproject/obs-studio/releases/download/32.1.2/OBS-Studio-32.1.2-Windows-x64.zip' '8d97e4563bd8d22d03e63042aa7dccede1d555c9bd35ce8a9e5019b0d0201bf6'
$notices=Open-PinnedArchive $NoticesZip 'https://codeload.github.com/obsproject/obs-deps/zip/refs/tags/2025-08-23' '426573cb566daba482305ca850b55d3a8a7e55648bfc3487269da6f5bb6ba668'
$stream=[IO.File]::Open("$work/capture.zip",[IO.FileMode]::Create)
$bundle=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
function Write-BundleEntry([string]$name,[IO.Stream]$source){
    if($name -match '(^/|\\|:|\.\.)'){throw "Nome inválido $name"}
    $item=$bundle.CreateEntry($name,[IO.Compression.CompressionLevel]::NoCompression)
    $item.LastWriteTime=[DateTimeOffset]::new(2026,1,1,0,0,0,[TimeSpan]::Zero)
    $dest=$item.Open()
    try{$source.CopyTo($dest)}finally{$dest.Dispose();$source.Dispose()}
}
function Add-ObsFile([string]$name){
    $entry=$obs.GetEntry($name)
    if(!$entry){throw "Arquivo ausente no OBS 32.1.2: $name"}
    Write-BundleEntry $name $entry.Open()
}
try {
    foreach($dll in @('obs','libobs-d3d11','libobs-winrt','avdevice-61','avfilter-10','avcodec-61','avformat-61','avutil-59',
         'swresample-5','swscale-8','libx264-164','libcurl','librist','srt','zlib','w32-pthreads')){
        Add-ObsFile "bin/64bit/$dll.dll"
    }
    foreach($dll in @('msvcp140','vcruntime140','vcruntime140_1')){
        Write-BundleEntry "bin/64bit/$dll.dll" ([IO.File]::OpenRead("$CrtDir/$dll.dll"))
    }
    foreach($helper in @('obs-nvenc-test','obs-amf-test','obs-qsv-test')){
        Add-ObsFile "bin/64bit/$helper.exe"
    }
    foreach($plugin in @('win-capture','win-wasapi','image-source','obs-nvenc','obs-ffmpeg','obs-qsv11')){
        Add-ObsFile "obs-plugins/64bit/$plugin.dll"
        Add-ObsFile "data/obs-plugins/$plugin/locale/en-US.ini"
    }
    Add-ObsFile 'data/obs-plugins/win-capture/compatibility.json'
    Add-ObsFile 'data/obs-studio/license/gplv2.txt'
    foreach($entry in $obs.Entries){
        if($entry.FullName -match '^data/libobs/[\w.-]+\.effect$'){Add-ObsFile $entry.FullName}
    }
    foreach($entry in $notices.Entries){
        if($entry.FullName -match '^obs-deps-2025-08-23/(licenses/(FFmpeg|amf|aom|curl|jansson|lame|libogg|libpng|librist|libtheora|libvorbis|libvpx|mbedtls|nv-codec-headers|opus|pthread-win32|rnnoise|simde|speexdsp|srt|svt-av1|uthash|vpl|wil|x264|zlib|zstd)/[\w.-]+)$'){
            Write-BundleEntry $Matches[1] $entry.Open()
        }
    }
    foreach($file in @('LICENSE','WEBRTC-NOTICE.txt','DOTNET-LICENSE.txt','DOTNET-NOTICES.txt','COMPONENTS.md')){
        Write-BundleEntry "licenses/$file" ([IO.File]::OpenRead("$PSScriptRoot/$file"))
    }
} finally {
    $bundle.Dispose();$stream.Dispose();$obs.Dispose();$notices.Dispose()
}
