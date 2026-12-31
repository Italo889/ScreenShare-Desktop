# Explicit manual run only. Never launches a game, ScreenShare or Discord, or changes system settings.
param(
    [Parameter(Mandatory)][string]$PresentMon,
    [Parameter(Mandatory)][int]$GamePid,
    [Parameter(Mandatory)][ValidateSet('base','single','compat3','gpu3','discord')][string]$Scenario,
    [ValidateRange(1,20)][int]$Round=1,
    [ValidateRange(60,600)][int]$Seconds=120,
    [ValidateRange(0,120)][int]$Warmup=20,
    [ValidatePattern('^[a-zA-Z0-9_-]{1,32}$')][string]$Series="1080p60"
)
$ErrorActionPreference="Stop"
$root=(Resolve-Path "$PSScriptRoot/..").Path
$tool=(Resolve-Path -LiteralPath $PresentMon).Path
if(!$tool.StartsWith("$root\.work\",[StringComparison]::OrdinalIgnoreCase) -or
   [IO.Path]::GetExtension($tool) -ine '.exe'){throw 'Use a CLI do PresentMon já disponível em .work.'}
$target=Get-Process -Id $GamePid
$folder=[IO.Directory]::CreateDirectory("$root\.work\benchmark\$Series").FullName
$stem=Join-Path $folder "$Scenario-$Round"
foreach($ext in @('frames.csv','system.csv','out','err')){
    if(Test-Path -LiteralPath "$stem.$ext"){throw 'Rodada existente. Selecione outra rodada.'}
}
function Get-RunProcesses {
    $game=Get-Process -Id $GamePid
    if($game.StartTime -ne $target.StartTime){throw 'O jogo foi reiniciado.'}
    $game
    $names=switch($Scenario){
        'discord' {'Discord'}
        'base' {}
        default {'ScreenShare';'ScreenShare.Engine'}
    }
    if($names){Get-Process -Name $names -ErrorAction SilentlyContinue}
}
Start-Sleep -Seconds $Warmup
$before=@(Get-RunProcesses)
if($Scenario -ne 'base' -and $before.Count -eq 1){throw 'O transmissor não foi encontrado.'}
$startCpu=@{}
foreach($p in $before){$startCpu[$p.Id]=$p.TotalProcessorTime.TotalSeconds}
$session="ScreenShare-"+[guid]::NewGuid().ToString('N')
$argsPM="--process_id $GamePid --session_name $session --no_track_input --timed $Seconds --terminate_after_timed --output_file `"$stem.frames.csv`""
$pm=Start-Process -FilePath $tool -WindowStyle Hidden -ArgumentList $argsPM -WorkingDirectory $folder -PassThru -RedirectStandardOutput "$stem.out" -RedirectStandardError "$stem.err"
$timer=[Diagnostics.Stopwatch]::StartNew()
$samples=[Collections.Generic.List[object]]::new()
while(!$pm.WaitForExit(1000)){
    if($timer.Elapsed.TotalSeconds -gt $Seconds+20){throw 'A CLI não terminou no prazo. Desconsidere a rodada.'}
    $now=@(Get-RunProcesses)
    $elapsed=$timer.Elapsed.TotalSeconds
    $cpu=0.0
    if(Compare-Object -ReferenceObject @($before.Id) -DifferenceObject @($now.Id)){throw 'Os processos mudaram durante a rodada.'}
    foreach($p in $now){$cpu+=($p.TotalProcessorTime.TotalSeconds-$startCpu[$p.Id])}
    $gpu=$null
    if($samples.Count%3 -eq 0){
        try{
            $engine=@{}
            foreach($g in Get-CimInstance -ClassName Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine -Property Name,UtilizationPercentage -ErrorAction Stop){
                if($g.Name -match '^pid_(\d+)_(.+)$' -and [int]$Matches[1] -in $now.Id){
                    $engine[$Matches[2]]+=[double]$g.UtilizationPercentage
                }
            }
            if($engine.Count){$gpu=($engine.Values|Measure-Object -Maximum).Maximum}
        }catch{} # Unsupported counters stay blank, never zero.
    }
    $samples.Add([pscustomobject]@{
        elapsed_s=$elapsed
        cpu_percent=100*$cpu/($elapsed*[Environment]::ProcessorCount)
        private_mib=($now.PrivateMemorySize64|Measure-Object -Sum).Sum/1MB
        gpu_busy_engine_percent=$gpu
    })
}
if($pm.ExitCode -ne 0 -or !(Test-Path -LiteralPath "$stem.frames.csv")){throw 'Captura inválida. Confira a versão da CLI e a permissão de leitura de ETW.'}
$samples|Export-Csv -LiteralPath "$stem.system.csv" -NoTypeInformation -Encoding utf8
"Rodada salva em $folder"
