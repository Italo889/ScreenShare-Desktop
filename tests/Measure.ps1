param([string]$Binary='dist/ScreenShare.exe',[int]$Mode=3,[switch]$Compatibility)
$ErrorActionPreference='Stop'
$exe=(Resolve-Path -LiteralPath $Binary).Path
$dir=Split-Path $exe
$name=if($Compatibility){'compat'}else{'gpu'}
$log=Join-Path $PWD ".work/$name-$Mode"
$previous=$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR
try{
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR="$PWD\.work\bundle"
    $arguments="--test-color $Mode"
    if($Compatibility){$arguments+=' --compat'}
    $p=Start-Process -FilePath $exe -WorkingDirectory $dir -ArgumentList $arguments -WindowStyle Hidden -PassThru -RedirectStandardOutput "$log.out" -RedirectStandardError "$log.err"
    if(!$p.HasExited){$p.PriorityClass='BelowNormal'}
    for($i=0;$i -lt 100 -and !$p.HasExited;$i++){
        Start-Sleep -Milliseconds 160
        if(Select-String -Path "$log.out" -Pattern '"Started":true' -Quiet){break}
    }
    $engine=$p
    if(!$Compatibility){
        $engine=Get-Process -Name ScreenShare.Engine -ErrorAction SilentlyContinue | Where-Object {
            $_.Path -and $_.Path.StartsWith($dir+'\.local\engine-') -and $_.StartTime -ge $p.StartTime
        } | Select-Object -First 1
    }
    if(!$engine -or $engine.HasExited){throw "Motor indisponível. Consulte $log.err"}
    $engine.PriorityClass='BelowNormal'
    $engine.Refresh()
    $start=$engine.TotalProcessorTime
    $clock=[Diagnostics.Stopwatch]::StartNew()
    Start-Sleep -Milliseconds 6500
    $engine.Refresh()
    $elapsed=$clock.Elapsed.TotalSeconds
    $cpu=($engine.TotalProcessorTime-$start).TotalMilliseconds/$elapsed
    $ram=$engine.PrivateMemorySize64/1MB
    if(!$p.WaitForExit(30000) -or $p.ExitCode){throw "Falha do diagnóstico. Consulte $log.err"}
    $events=@(Get-Content "$log.out" | Where-Object {$_ -like 'EVENT *'} | ForEach-Object {$_.Substring(6)|ConvertFrom-Json})
    if(!$events[-1].Done){throw 'Nenhum resultado'}
    if(!$Compatibility -and $events[-1].Encoder -notmatch 'GPU'){throw 'O teste caiu em compatibilidade'}
    $events[-1].Detail
    $stat=$events|Where-Object Fps|Measure-Object -Property Mbps -Average
    'CPU {0:N1} ms/s, memória privada {1:N1} MiB, vídeo {2:N2} Mbps' -f $cpu,$ram,$stat.Average
    Get-Content "$log.err" | Select-Object -Last 6
    if(Select-String -Path "$log.err","$log.out" -Pattern 'source release timeout|Double destroy|source\(s\) were remaining|^error:' -Quiet){throw 'Erro do OBS'}
}finally{
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR=$previous
}
