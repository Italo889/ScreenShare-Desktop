# Isolated motion test, no room, no display capture, no system network changes.
param(
    [ValidatePattern('^[a-zA-Z0-9_-]{1,32}$')][string]$Name="local-8m",
    [ValidateRange(15,90)][int]$Warmup=26,
    [ValidateRange(10,300)][int]$Limit=120,
    [ValidateRange(15,120)][int]$After=25,
    [switch]$OriginalVBV
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/..").Path
$folder=[IO.Directory]::CreateDirectory("$root\.work\lab-uplink").FullName
$binary=(Resolve-Path "$root\dist\lab-uplink\ScreenShare.exe").Path
$stem=Join-Path $folder $Name
if((Test-Path "$stem.err") -or (Test-Path "$stem.log")){throw 'Escolha um nome novo para a rodada.'}
$flags="--test-color 3 --motion --layers --gpu-layers"
if($OriginalVBV){$flags+=" --original-vbv"}
$childEnv=@{
    SCREENSHARE_BENCH_SECONDS=[string]($Warmup+$Limit+$After)
    SCREENSHARE_TEST_UPLINK="$Warmup,$Limit"
    DOTNET_BUNDLE_EXTRACT_BASE_DIR="$root\.work\bundle"
}
# PowerShell 7.4+. Only the lab child receives these settings.
$proc=Start-Process -FilePath $binary -WorkingDirectory (Split-Path $binary) -ArgumentList $flags -Environment $childEnv -WindowStyle Hidden -PassThru -RedirectStandardOutput "$stem.log" -RedirectStandardError "$stem.err"
$proc.WaitForExit()
if($proc.ExitCode){throw 'O teste não concluiu. Confira os logs locais.'}
python -B "$PSScriptRoot\uplink_stats.py" "$stem.err"
if($LASTEXITCODE){throw 'Resultado inválido. Verifique o binário e a fila de teste.'}
