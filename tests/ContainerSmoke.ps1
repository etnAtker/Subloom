param([string]$Image = 'subloom:verify')
$ErrorActionPreference = 'Stop'
$server = $null
$agent = $null
$previous = $env:AGENT_TOKEN
try {
    $server = docker run --detach --rm --publish 127.0.0.1::8080 $Image server
    if ($LASTEXITCODE -ne 0) { throw 'Server 启动失败' }
    $url = 'http://' + (docker port $server 8080/tcp)
    $session = New-Object Microsoft.PowerShell.Commands.WebRequestSession
    $auth = $null
    for ($i = 0; $i -lt 40; $i++) {
        try { $auth = Invoke-RestMethod "$url/api/auth/session" -WebSession $session; break }
        catch { Start-Sleep -Milliseconds 500 }
    }
    if (!$auth) { throw 'Server 未就绪' }
    $credentials = @{ name = 'test'; password = [guid]::NewGuid().ToString() } | ConvertTo-Json
    $request = @{ Method = 'Post'; WebSession = $session; ContentType = 'application/json'; Headers = @{ 'X-CSRF' = $auth.csrf } }
    Invoke-RestMethod "$url/api/auth/initialize" @request -Body $credentials
    Invoke-RestMethod "$url/api/auth/login" @request -Body $credentials
    $auth = Invoke-RestMethod "$url/api/auth/session" -WebSession $session
    $request.Headers['X-CSRF'] = $auth.csrf
    $record = Invoke-RestMethod "$url/api/agents" @request -Body '{"name":"Container"}'
    $env:AGENT_TOKEN = $record.token
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $agent = docker run --detach --rm --network "container:$server" --env AGENT_TOKEN --env SERVER_URL=http://127.0.0.1:8080 $Image agent
    if ($LASTEXITCODE -ne 0) { throw 'Agent 启动失败' }
    for ($i = 0; $i -lt 40; $i++) {
        $state = Invoke-RestMethod "$url/api/agents" -WebSession $session
        if ($state[0].online -and $state[0].version) { break }
        Start-Sleep -Milliseconds 250
    }
    if (!$state[0].online) { throw 'Agent 未上线' }
    if (!$auth.serverVersion -or $state[0].version -cne $auth.serverVersion) { throw 'Server 与 Agent 版本不一致' }
    Write-Output "Subloom $($auth.serverVersion)"
    $watch.Stop()
    if (!(Invoke-RestMethod "$url/api/agents/$($record.id)/ping" @request -Body '{}')) { throw 'Agent 无响应' }
    Write-Output "Agent 启动到上线耗时 $($watch.ElapsedMilliseconds) ms"
    docker stats --no-stream --format "{{.MemUsage}}" $agent
    docker image inspect --format "{{.Size}}" $Image
} finally {
    $env:AGENT_TOKEN = $previous
    if ($agent) { docker stop --time 5 $agent | Out-Null }
    if ($server) { docker stop --time 5 $server | Out-Null }
}
