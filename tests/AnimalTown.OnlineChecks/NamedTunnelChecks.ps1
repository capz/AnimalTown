$ErrorActionPreference='Stop'
# Use the production helpers with a deterministic clock and fixture responses.
$source=Get-Content -Raw (Join-Path $PSScriptRoot 'NamedTunnel.ps1')
. ([scriptblock]::Create($source.Replace('[DateTime]::UtcNow','(Get-TestUtcNow)')))
$checks=0
$utc=[DateTime]::UtcNow
$started=$false
$logs=0
$probes=0
$profileId='this-run'
$proofToken='disposable-session-fixture'
$connectorToken='test-connector-token'
function Check([bool]$Condition,[string]$Failure){$script:checks++;if(!$Condition){throw $Failure}}
function Get-TestUtcNow{return $script:utc}
function Start-Sleep([int]$Seconds){$script:utc=$script:utc.AddSeconds($Seconds)}
function docker {
    $script:LASTEXITCODE=0
    switch($args[0]){
        'run'{
            Check ($env:TUNNEL_TOKEN -eq $connectorToken -and $args -cnotcontains $connectorToken) 'Pass the named token only through the child environment'
            Check ((($args|Select-Object -Last 4) -join ' ') -eq 'cloudflare/cloudflared:latest tunnel --no-autoupdate run') 'Use the named connector Docker command'
            $script:started=$true
        }
        'logs'{if(++$script:logs -eq 2){'Registered tunnel connection'}}
        'inspect'{'true'}
        default{throw 'Unexpected Docker command in the named tunnel fixture'}
    }
}
function Invoke-WebRequest([string]$Uri,[hashtable]$Headers,[int]$TimeoutSec,[int]$MaximumRedirection,[switch]$SkipHttpErrorCheck){
    $script:probes++
    Check ($started -and $logs -eq 2 -and $Uri -eq 'https://test.example.org/v1/me') 'Probe only the configured origin after registration'
    Check ($Headers.Authorization -eq "Bearer $proofToken" -and $MaximumRedirection -eq 0) 'Use the disposable account token and reject redirects'
    $id=if($probes -eq 1){'different-backend'}else{$profileId}
    return @{StatusCode=200;Content=(@{id=$id}|ConvertTo-Json -Compress)}
}
Check ((Get-NamedTestTunnelOrigin 'https://test.example.org/') -eq 'https://test.example.org') 'Normalize the named HTTPS origin'
foreach($bad in @('http://test.example.org','https://test.example.org/path','https://test.example.org:8443','https://x@test.example.org','https://test.example.org?x=1','https://test.example.org#x','https://127.0.0.1')){
    $rejected=$false
    try{Get-NamedTestTunnelOrigin $bad|Out-Null}catch{$rejected=$true}
    Check $rejected 'Reject an origin with extra URL components or without a public hostname'
}
$previousToken=$env:TUNNEL_TOKEN
try {
    $env:TUNNEL_TOKEN='parent-token-fixture'
    Start-NamedTestConnector fixture $connectorToken
    Check ($env:TUNNEL_TOKEN -eq 'parent-token-fixture') 'Restore the parent token binding after launch'
    Wait-NamedTestOrigin 'https://test.example.org' fixture @{id=$profileId;token=$proofToken}
    Check ($probes -eq 2) 'An HTTPS 200 for a different backend must not pass the challenge'
}finally{$env:TUNNEL_TOKEN=$previousToken}
[Console]::WriteLine("$checks named tunnel checks passed: origin validation, environment-only token and disposable backend verification.")
