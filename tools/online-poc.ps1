param([ValidateSet('Start','Stop','Status','Backup','Restore')][string]$Action='Start',[switch]$NoTunnel,[switch]$HostRuntime,[switch]$EnablePlay,[string]$Cloudflared='cloudflared',[string]$TunnelHostname='',[ValidateRange(1024,65535)][int]$Port=5190,[ValidateRange(1024,65535)][int]$DatabasePort=55440,[string]$BackupFile='',[ValidatePattern('^animaltown_restore_[a-z0-9]{1,24}$')][string]$RestoreDatabase='animaltown_restore_check')
$ErrorActionPreference='Stop'
$published=Test-Path -LiteralPath (Join-Path $PSScriptRoot 'AnimalTown.Server.dll')
$root=if($published){$PSScriptRoot}else{Split-Path $PSScriptRoot -Parent}
$directory=if($published){Join-Path (Split-Path $root -Parent) 'AnimalTown-online-data'}else{Join-Path $root 'out/online'}
$settings=Join-Path $directory 'private.env'
New-Item -ItemType Directory -Path $directory -Force|Out-Null
if(!(Test-Path -LiteralPath $settings)){
    if($Action -ne 'Start'){throw 'Start the PoC before using this action'}
    $secret=[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
    [IO.File]::WriteAllText($settings,"ONLINE_POC_PASSWORD=$secret`nONLINE_POC_PORT=$Port`nONLINE_POC_DATABASE_PORT=$DatabasePort`nONLINE_POC_DATABASE=animaltown`n")
    if(!$IsWindows){[IO.File]::SetUnixFileMode($settings,[IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::UserWrite)}
}
$composePath=if($published){Join-Path $root 'online.compose.yml'}else{Join-Path $root 'build/online.compose.yml'}
$compose=@('compose','--env-file',$settings,'-f',$composePath)
function RunDocker([string[]]$Arguments){& docker @Arguments;if($LASTEXITCODE){throw 'PoC Docker command failed'}}
$configured=@{}
foreach($line in Get-Content -LiteralPath $settings){$pair=$line.Split('=',2);if($pair.Length -eq 2){$configured[$pair[0]]=$pair[1]}}
$databaseName=if($configured.ONLINE_POC_DATABASE){$configured.ONLINE_POC_DATABASE}else{'animaltown'}
if($databaseName -notmatch '^(animaltown|animaltown_restore_[a-z0-9]{1,24})$'){throw 'Invalid PoC database name'}
function Get-NamedTunnelOrigin([string]$Hostname){
    $Hostname=$Hostname.Trim().ToLowerInvariant()
    if(!$Hostname){return ''}
    if($Hostname.Length -gt 63 -or $Hostname -notmatch '^(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+[a-z](?:[a-z0-9-]*[a-z0-9])?$'){
        throw 'Use an HTTPS service hostname of at most 63 characters, without a scheme, port or path'
    }
    return "https://$Hostname"
}
function Get-ReadyOnlineOrigin([string]$Origin,[scriptblock]$ReadTunnelLog,[int]$Attempts=30){
    $configuredOrigin=$Origin
    for($attempt=0;$attempt -lt $Attempts;$attempt++){
        $Origin=$configuredOrigin
        $registered=$true
        if($ReadTunnelLog){
            $logs=(& $ReadTunnelLog) -join "`n"
            $registered=$logs.Contains('Registered tunnel connection')
            if($registered -and !$Origin){
                $found=[regex]::Matches($logs,'https://(?!api\.)[a-z0-9-]+\.trycloudflare\.com')
                if($found.Count){$Origin=$found[$found.Count-1].Value}
            }
        }
        if($registered -and $Origin){
            try{
                $response=Invoke-WebRequest "$Origin/health" -MaximumRedirection 0 -TimeoutSec 3 -SkipHttpErrorCheck
                if($response.StatusCode -eq 200){
                    $health=$response.Content|ConvertFrom-Json
                    if($health.service -ceq 'AnimalTown.Server' -and $health.protocol -eq 1){return $Origin}
                }
            }catch{
                # DNS, edge certificates and the origin can take time to become ready.
            }
        }
        if($attempt+1 -lt $Attempts){Start-Sleep -Seconds 1}
    }
}
function Write-OnlineOrigin([string]$Origin){
    [IO.File]::WriteAllText($originFile,$Origin+"`n")
    Write-Host "Public HTTPS/WSS endpoint: $Origin"
}
$originFile=Join-Path $directory 'online-origin.txt'
$internetProfiles=@('--profile','internet','--profile','named-internet')
$namedOrigin=''
if(!$NoTunnel -and $Action -in @('Start','Status')){
    if(!$TunnelHostname){$TunnelHostname=$env:ONLINE_POC_TUNNEL_HOSTNAME}
    if(!$TunnelHostname){$TunnelHostname=$configured.ONLINE_POC_TUNNEL_HOSTNAME}
    $namedOrigin=Get-NamedTunnelOrigin $TunnelHostname
}
$tunnelToken=''
if($Action -eq 'Start' -and !$NoTunnel){
    $tokenFile=Join-Path $directory 'cloudflare-tunnel.token'
    $tunnelToken=$env:ONLINE_POC_TUNNEL_TOKEN
    if(!$tunnelToken -and (Test-Path -LiteralPath $tokenFile -PathType Leaf)){
        $tunnelToken=[IO.File]::ReadAllText($tokenFile).Trim()
    }
    if($namedOrigin -and $tunnelToken -cnotmatch '^[A-Za-z0-9+/_=-]+$'){
        throw "Set ONLINE_POC_TUNNEL_TOKEN or store the Cloudflare connector token in $tokenFile"
    }
    if($tunnelToken -and !$namedOrigin){throw 'Set ONLINE_POC_TUNNEL_HOSTNAME to the published hostname for the named tunnel'}
}
if($Action -in @('Start','Stop') -and (Test-Path -LiteralPath $originFile)){Remove-Item -LiteralPath $originFile}
if($HostRuntime -and $Action -eq 'Start'){
    $connector=if(!$NoTunnel){Get-Command $Cloudflared -ErrorAction Stop}
    $dotnet=(Get-Command dotnet -ErrorAction Stop).Source
    RunDocker ($compose+$internetProfiles+@('stop','backend','tunnel','named-tunnel'))
    RunDocker ($compose+@('up','-d','database'))
    $serverBinary=Join-Path $root 'AnimalTown.Server.dll'
    if(!$published){
        & $dotnet publish (Join-Path $root 'server/AnimalTown.Server') -c Release -o (Join-Path $directory 'server') --nologo
        if($LASTEXITCODE){throw 'Host backend publish failed'}
        $serverBinary=Join-Path $directory 'server/AnimalTown.Server.dll'
    }
    $databaseReady=$false
    for($attempt=0;$attempt -lt 80;$attempt++){
        & docker ($compose+@('exec','-T','database','pg_isready','-U','animaltown','-d',$databaseName)) 2>&1|Out-Null
        if(!$LASTEXITCODE){$databaseReady=$true;break};Start-Sleep -Milliseconds 250
    }
    if(!$databaseReady){throw 'The persistent database did not become ready'}
    $portNumber=[int]$configured.ONLINE_POC_PORT
    $oldConnection=$env:ConnectionStrings__Game;$oldWebSockets=$env:OnlineGameplay__WebSockets;$oldPlay=$env:OnlineGameplay__EnablePlay
    $oldNpcVisits=$env:OnlineGameplay__EnableNpcVisits
    $tunnel=$null;$server=$null
    try{
        $databasePortNumber=if($configured.ONLINE_POC_DATABASE_PORT){[int]$configured.ONLINE_POC_DATABASE_PORT}else{55440}
        $env:ConnectionStrings__Game='Host=127.0.0.1;Port='+$databasePortNumber+';Database='+$databaseName+';Username=animaltown;Password='+$configured.ONLINE_POC_PASSWORD
        $env:OnlineGameplay__WebSockets='true'
        $env:OnlineGameplay__EnablePlay=$EnablePlay.IsPresent.ToString().ToLowerInvariant()
        $env:OnlineGameplay__EnableNpcVisits=$env:OnlineGameplay__EnablePlay
        $start=[Diagnostics.ProcessStartInfo]::new($dotnet)
        foreach($argument in @($serverBinary,'--urls',"http://127.0.0.1:$portNumber",'--contentRoot',[IO.Path]::GetDirectoryName($serverBinary))){
            $start.ArgumentList.Add($argument)
        }
        foreach($secret in @('ONLINE_POC_TUNNEL_TOKEN','TUNNEL_TOKEN','TUNNEL_TOKEN_FILE')){
            [void]$start.Environment.Remove($secret)
        }
        $server=[Diagnostics.Process]::Start($start)
        if(!$NoTunnel){
            $connectorArgs=@('tunnel','--no-autoupdate','--protocol','http2')
            if($namedOrigin){$connectorArgs+=@('run')}else{$connectorArgs+=@('--url',"http://127.0.0.1:$portNumber")}
            $oldToken=$env:TUNNEL_TOKEN;$oldTokenFile=$env:TUNNEL_TOKEN_FILE
            $tunnelLog=Join-Path $directory 'tunnel-error.log'
            try{
                $env:TUNNEL_TOKEN=$tunnelToken
                $env:TUNNEL_TOKEN_FILE=$null
                $tunnel=Start-Process $connector.Source -ArgumentList $connectorArgs -PassThru -RedirectStandardOutput (Join-Path $directory 'tunnel.log') -RedirectStandardError $tunnelLog
            }finally{
                $env:TUNNEL_TOKEN=$oldToken
                $env:TUNNEL_TOKEN_FILE=$oldTokenFile
            }
            $address=Get-ReadyOnlineOrigin $namedOrigin {Get-Content -LiteralPath $tunnelLog -Tail 200 -ErrorAction SilentlyContinue}
            if(!$address -or $tunnel.HasExited -or $server.HasExited){throw "Public AnimalTown route did not become ready. See $tunnelLog"}
            Write-OnlineOrigin $address
        }
        Write-Host 'Host backend runs in this terminal. Ctrl+C stops it; town data is persistent.'
        Wait-Process -InputObject $server
        if($server.ExitCode){throw 'Host backend exited with an error'}
    }finally{
        if($tunnel -and !$tunnel.HasExited){Stop-Process -InputObject $tunnel}
        if($server -and !$server.HasExited){Stop-Process -InputObject $server}
        if(Test-Path -LiteralPath $originFile){Remove-Item -LiteralPath $originFile}
        $env:ConnectionStrings__Game=$oldConnection;$env:OnlineGameplay__WebSockets=$oldWebSockets;$env:OnlineGameplay__EnablePlay=$oldPlay
        $env:OnlineGameplay__NpcVisits=$oldNpcVisits
    }
    return
}
switch($Action){
    'Stop'{RunDocker ($compose+$internetProfiles+@('stop'));Write-Host 'Stopped. Town data and local credentials are retained.'}
    'Backup'{
        RunDocker ($compose+@('exec','-T','database','pg_dump','-U','animaltown','-d',$databaseName,'-Fc','-f','/tmp/online-backup.dump'))
        $backup=Join-Path $directory ('town-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss')+'.dump')
        RunDocker ($compose+@('cp','database:/tmp/online-backup.dump',$backup))
        if(!$IsWindows){[IO.File]::SetUnixFileMode($backup,[IO.UnixFileMode]::UserRead -bor [IO.UnixFileMode]::UserWrite)}
        Write-Host "Backup: $backup"
    }
    'Restore'{
        if(!$BackupFile -or !(Test-Path -LiteralPath $BackupFile -PathType Leaf)){throw 'Supply an existing custom-format dump with -BackupFile'}
        RunDocker ($compose+@('up','-d','database'))
        RunDocker ($compose+@('exec','-T','database','createdb','-U','animaltown','-T','template0',$RestoreDatabase))
        try{
            RunDocker ($compose+@('cp',(Resolve-Path -LiteralPath $BackupFile).Path,'database:/tmp/online-restore.dump'))
            RunDocker ($compose+@('exec','-T','database','pg_restore','-U','animaltown','-d',$RestoreDatabase,'--no-owner','--no-acl','--exit-on-error','/tmp/online-restore.dump'))
        }finally{& docker ($compose+@('exec','-T','database','rm','-f','/tmp/online-restore.dump'))|Out-Null}
        Write-Host "Restored into new database $RestoreDatabase. The running database has not been replaced."
        Write-Host 'To select the restored data, stop the backend, set ONLINE_POC_DATABASE in out/online/private.env, then start again.'
    }
    'Start'{
        $profile=@()
        $inactiveTunnels=@('tunnel','named-tunnel')
        if(!$NoTunnel){
            if($namedOrigin){$profile=@('--profile','named-internet');$inactiveTunnels=@('tunnel')}
            else{$profile=@('--profile','internet');$inactiveTunnels=@('named-tunnel')}
        }
        RunDocker ($compose+$internetProfiles+@('stop')+$inactiveTunnels)
        $oldPlay=$env:ONLINE_POC_ENABLE_PLAY;$oldToken=$env:ONLINE_POC_TUNNEL_TOKEN
        try{
            $env:ONLINE_POC_ENABLE_PLAY=$EnablePlay.IsPresent.ToString().ToLowerInvariant()
            $env:ONLINE_POC_TUNNEL_TOKEN=$tunnelToken
            RunDocker ($compose+$profile+@('up','-d','--build'))
        }finally{
            $env:ONLINE_POC_ENABLE_PLAY=$oldPlay;$env:ONLINE_POC_TUNNEL_TOKEN=$oldToken
        }
        Write-Host 'Backend binds only to loopback.'
    }
}
if($Action -in @('Start','Status')){
    RunDocker ($compose+$internetProfiles+@('ps'))
    if(!$NoTunnel){
        $address=$namedOrigin
        if($Action -eq 'Status' -and !$address -and (Test-Path -LiteralPath $originFile -PathType Leaf)){
            $address=[IO.File]::ReadAllText($originFile).Trim()
        }
        $attempts=if($Action -eq 'Start'){30}else{1}
        $readLogs=$null
        if($Action -eq 'Start' -or !$address){
            $service=if($namedOrigin){'named-tunnel'}else{'tunnel'}
            $readLogs={& docker ($compose+$internetProfiles+@('logs','--no-color','--tail','200',$service)) 2>&1}
        }
        $address=Get-ReadyOnlineOrigin $address $readLogs $attempts
        if($address){Write-OnlineOrigin $address}
        elseif($Action -eq 'Start'){throw 'Public AnimalTown route did not become ready. Check the Cloudflare route and connector logs.'}
        else{Write-Host 'Public AnimalTown route is unavailable.'}
    }
}
