# Compile-time headers only. Match avcodec-61 and avutil-59 in the bundled OBS runtime.
$ErrorActionPreference = 'Stop'
$work = Join-Path $PSScriptRoot '.work'
$zip = Join-Path $work 'ffmpeg-n7.1.1.zip'
$include = Join-Path $work 'ffmpeg-7.1.1'
if (!(Test-Path "$include/libavutil/avconfig.h")) {
    if (!(Test-Path $zip)) {
        Invoke-WebRequest 'https://codeload.github.com/FFmpeg/FFmpeg/zip/refs/tags/n7.1.1' -OutFile $zip
    }
    if ((Get-FileHash $zip).Hash -ne '775D937DAAFCFD1C12AD0301535B29E116F3C57222F46A7A06A78A725AF292C7') {
        throw 'Arquivo do FFmpeg 7.1.1 inválido.'
    }
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($folder in 'libavutil','libavcodec') {
            New-Item -ItemType Directory -Path "$include/$folder" -Force | Out-Null
            foreach ($entry in $archive.Entries) {
                if ($entry.FullName -match "^FFmpeg-n7\.1\.1/$folder/[A-Za-z0-9_]+\.h$") {
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,"$include/$folder/$($entry.Name)",$true)
                }
            }
        }
        if (!(Test-Path "$include/libavcodec/avcodec.h")) { throw 'Cabeçalhos ausentes.' }
        Set-Content "$include/libavutil/avconfig.h" -Value '#define AV_HAVE_BIGENDIAN 0','#define AV_HAVE_FAST_UNALIGNED 1' -Encoding ascii
    } finally { $archive.Dispose() }
}
