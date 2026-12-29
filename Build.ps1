# PowerShell 7, Windows x64. Build products and SDK downloads stay inside this folder.
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $work = (New-Item -ItemType Directory -Path .work -Force).FullName
    $env:DOTNET_CLI_HOME = $work
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:NUGET_PACKAGES = Join-Path $work packages
    $env:TEMP = $work
    $env:TMP = $work
    if(!$env:WEBRTC_ROOT){
        $env:WEBRTC_ROOT = Join-Path $work webrtc
        $zip = Join-Path $work 'webrtc.zip'
        if(!(Test-Path -LiteralPath "$env:WEBRTC_ROOT/lib/webrtc.lib")){
            if(!(Test-Path -LiteralPath $zip)){
                Invoke-WebRequest 'https://github.com/shiguredo-webrtc-build/webrtc-build/releases/download/m146.7680.9.0/webrtc.windows_x86_64.zip' -OutFile $zip
            }
            if((Get-FileHash $zip).Hash -ne '25cda35db35182e4e396d598e59264c523918c166600e9d729048ed71d9a7574'){throw 'SDK inválido.'}
            [IO.Compression.ZipFile]::ExtractToDirectory($zip,$env:WEBRTC_ROOT)
        }
    }
    if($env:OBS_ZIP){ & ./Bundle.ps1 -ObsZip $env:OBS_ZIP } else { & ./Bundle.ps1 }
    & ./Prepare-FFmpeg.ps1
    & .\native\build.cmd
    if($LASTEXITCODE){throw 'Erro ao compilar a biblioteca nativa.'}
    dotnet restore ScreenShare.csproj --configfile NuGet.Config
    if($LASTEXITCODE){throw 'Falha na restauração do runtime.'}
    dotnet publish ScreenShare.csproj --no-restore -c Release -o dist
    if($LASTEXITCODE){throw 'Falha ao empacotar o aplicativo.'}
} finally { Pop-Location }
