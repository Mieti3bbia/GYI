# Use the existing demo database and restore the caller's connection setting when the API exits.
$ErrorActionPreference = 'Stop'

$containerName = 'gyi-us01-demo'
$containerJson = docker inspect --type container $containerName
if ($LASTEXITCODE -ne 0) {
    throw "Cannot find $containerName. Start Docker Desktop and make sure the existing demo container is available."
}
$container = $containerJson | ConvertFrom-Json

# Derive the endpoint from the container so a different local PostgreSQL cannot be selected by mistake.
$binding = $container.HostConfig.PortBindings.'5432/tcp' |
    Where-Object HostIp -eq '127.0.0.1' |
    Select-Object -First 1
if (-not $binding.HostPort) {
    throw "$containerName must publish PostgreSQL (5432/tcp) on 127.0.0.1."
}

$postgres = @{}
foreach ($entry in $container.Config.Env) {
    $name, $value = $entry -split '=', 2
    $postgres[$name] = $value
}
if (-not $postgres.POSTGRES_PASSWORD) {
    throw "POSTGRES_PASSWORD is missing from the configuration of $containerName."
}

if (-not $container.State.Running) {
    docker start $containerName | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Failed to start $containerName."
    }
}

$deadline = (Get-Date).AddSeconds(30)
do {
    docker exec $containerName pg_isready -q -h 127.0.0.1
    if ($LASTEXITCODE -eq 0) { break }
    if ((Get-Date) -ge $deadline) {
        throw "PostgreSQL in $containerName is not accepting connections. Check docker logs $containerName."
    }
    Start-Sleep -Seconds 1
} while ($true)

$username = if ($postgres.POSTGRES_USER) { $postgres.POSTGRES_USER } else { 'postgres' }
$database = if ($postgres.POSTGRES_DB) { $postgres.POSTGRES_DB } else { $username }
$connection = New-Object System.Data.Common.DbConnectionStringBuilder
$connection['Host'] = $binding.HostIp
$connection['Port'] = $binding.HostPort
$connection['Database'] = $database
$connection['Username'] = $username
$connection['Password'] = $postgres.POSTGRES_PASSWORD

$previousConnection = $env:ConnectionStrings__Postgres
Push-Location $PSScriptRoot
try {
    $env:ConnectionStrings__Postgres = $connection.ConnectionString
    Write-Host "Starting the API with $database in $containerName ($($binding.HostIp):$($binding.HostPort))."
    dotnet run --no-launch-profile --disable-build-servers -p:UseSharedCompilation=false -- --environment Development --urls http://localhost:5000
    $exitCode = $LASTEXITCODE
}
finally {
    $env:ConnectionStrings__Postgres = $previousConnection
    Pop-Location
}
exit $exitCode
