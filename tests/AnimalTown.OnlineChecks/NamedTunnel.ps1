function Get-NamedTestTunnelOrigin([string]$Origin) {
    $uri=$null
    if(![uri]::TryCreate($Origin,[UriKind]::Absolute,[ref]$uri) -or
       $uri.Scheme -ne 'https' -or $uri.HostNameType -ne [UriHostNameType]::Dns -or
       !$uri.IdnHost.Contains('.') -or !$uri.IsDefaultPort -or $uri.UserInfo -or
       $uri.AbsolutePath -ne '/' -or $uri.Query -or $uri.Fragment){
        throw 'Pass the named tunnel HTTPS hostname without a port, path, query or fragment.'
    }
    return $uri.GetLeftPart([UriPartial]::Authority)
}

function Start-NamedTestConnector([string]$Container,[string]$Token) {
    if([string]::IsNullOrWhiteSpace($Token)){throw 'Set TUNNEL_TOKEN for the named Cloudflare connector.'}
    $previousToken=$env:TUNNEL_TOKEN
    try{
        $env:TUNNEL_TOKEN=$Token
        & docker run -d --name $Container --network host --env TUNNEL_TOKEN cloudflare/cloudflared:latest tunnel --no-autoupdate run|Out-Null
        if($LASTEXITCODE){throw 'The named Cloudflare connector did not start.'}
    }finally{$env:TUNNEL_TOKEN=$previousToken}

    $deadline=[DateTime]::UtcNow.AddSeconds(60)
    while([DateTime]::UtcNow -lt $deadline){
        $logs=(& docker logs --tail 80 $Container 2>&1)-join "`n"
        if($logs.Contains('Registered tunnel connection')){return}
        if((& docker inspect --format '{{.State.Running}}' $Container 2>$null) -ne 'true'){break}
        Start-Sleep -Seconds 1
    }
    # Keep connector logs out of the workflow output since they come from a command with credentials.
    throw 'Cloudflare did not register the named connector within the startup window.'
}

function Wait-NamedTestOrigin([string]$Origin,[string]$Container,[object]$FixtureAccount) {
    $until=[DateTime]::UtcNow.AddSeconds(90)
    $headers=@{Authorization='Bearer '+$FixtureAccount.token}
    while([DateTime]::UtcNow -lt $until){
        try{
            $reply=Invoke-WebRequest "$Origin/v1/me" -Headers $headers -TimeoutSec 3 -MaximumRedirection 0 -SkipHttpErrorCheck
            if($reply.StatusCode -eq 200){
                $profile=$reply.Content|ConvertFrom-Json
                if($profile.id -eq $FixtureAccount.id){return}
            }
        }catch [System.Net.Http.HttpRequestException]{}catch [System.Management.Automation.RuntimeException]{}
        if((& docker inspect --format '{{.State.Running}}' $Container 2>$null) -ne 'true'){break}
        Start-Sleep -Seconds 1
    }
    throw 'The named HTTPS route did not reach the disposable backend. Check the hostname and the http://127.0.0.1:5189 origin.'
}
