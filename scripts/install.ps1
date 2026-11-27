#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Installs (or updates) the AtomMan Screen service from a published folder.
.DESCRIPTION
  Copies AtomManScreen.exe to %ProgramFiles%\AtomManScreen, registers the event log source
  and the service (LocalSystem, automatic start, restart 60 s after a failure), and starts
  it. Safe to run again. An existing atomman-screen.json is never overwritten. Makes no
  network connection.
.PARAMETER Source
  Folder holding AtomManScreen.exe. Default: ..\publish relative to this script
  (produced by: dotnet publish src/Service -c Release -r win-x64 -o publish).
#>
[CmdletBinding()]
param(
    [string]$Source = (Join-Path $PSScriptRoot '..\publish')
)

$ErrorActionPreference = 'Stop'

$name       = 'AtomManScreen'
$exeName    = 'AtomManScreen.exe'
$installDir = Join-Path $env:ProgramFiles 'AtomManScreen'
$installExe = Join-Path $installDir $exeName
$started    = Get-Date

$sourceDir = (Resolve-Path -LiteralPath $Source -ErrorAction SilentlyContinue)
if (-not $sourceDir) { throw "Source folder not found: $Source" }
$sourceExe = Join-Path $sourceDir.Path $exeName
if (-not (Test-Path -LiteralPath $sourceExe)) {
    throw "$exeName not found in $($sourceDir.Path). Run: dotnet publish src/Service -c Release -r win-x64 -o publish"
}

function Wait-ServiceStatus([string]$ServiceName, [string]$Status, [int]$Seconds) {
    $limit = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $limit) {
        $s = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
        if ($s -and $s.Status.ToString() -eq $Status) { return $true }
        Start-Sleep -Milliseconds 300
    }
    return $false
}

# 1. Stop the service if it exists, so the exe can be replaced.
$svc = Get-Service -Name $name -ErrorAction SilentlyContinue
if ($svc -and $svc.Status -ne 'Stopped') {
    Write-Host "Stopping service $name ..."
    Stop-Service -Name $name -Force
    if (-not (Wait-ServiceStatus $name 'Stopped' 20)) { throw "Service $name did not stop within 20 seconds." }
    # The process can outlive the status change for a moment.
    $limit = (Get-Date).AddSeconds(10)
    while ((Get-Process -Name 'AtomManScreen' -ErrorAction SilentlyContinue) -and (Get-Date) -lt $limit) {
        Start-Sleep -Milliseconds 300
    }
}

# 2. Copy the files. atomman-screen.json belongs to the user and is never touched.
if (-not (Test-Path -LiteralPath $installDir)) { New-Item -ItemType Directory -Path $installDir | Out-Null }
Copy-Item -LiteralPath $sourceExe -Destination $installExe -Force
$example = Join-Path $sourceDir.Path 'atomman-screen.example.json'
if (Test-Path -LiteralPath $example) {
    Copy-Item -LiteralPath $example -Destination (Join-Path $installDir 'atomman-screen.example.json') -Force
}
Write-Host "Installed files to $installDir"

# 3. Event log source (the .NET call also sets the message file the event viewer needs).
if (-not [System.Diagnostics.EventLog]::SourceExists($name)) {
    [System.Diagnostics.EventLog]::CreateEventSource($name, 'Application')
    Write-Host "Registered event log source $name in the Application log"
}

# 4. Service: create it, or repoint an existing one.
$description = 'Sends CPU, GPU, memory, disk, network, clock and volume readings to the AtomMan X7 Ti built-in screen. Makes no network connection.'
$binary = '"' + $installExe + '"'
if (-not (Get-Service -Name $name -ErrorAction SilentlyContinue)) {
    New-Service -Name $name -BinaryPathName $binary -DisplayName 'AtomMan Screen' `
        -Description $description -StartupType Automatic | Out-Null
    Write-Host "Created service $name"
} else {
    $cim = Get-CimInstance -ClassName Win32_Service -Filter "Name='$name'"
    $result = Invoke-CimMethod -InputObject $cim -MethodName Change -Arguments @{ PathName = $binary }
    if ($result.ReturnValue -ne 0) { throw "Could not update the service binary path (Win32_Service.Change returned $($result.ReturnValue))." }
    Set-Service -Name $name -DisplayName 'AtomMan Screen' -Description $description -StartupType Automatic
    & sc.exe config $name obj= LocalSystem | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sc.exe config returned $LASTEXITCODE" }
    Write-Host "Updated service $name"
}

# Restart 60 s after a failure, forever; a non-zero exit counts as a failure too.
& sc.exe failure $name reset= 86400 actions= restart/60000/restart/60000/restart/60000 | Out-Null
if ($LASTEXITCODE -ne 0) { throw "sc.exe failure returned $LASTEXITCODE" }
& sc.exe failureflag $name 1 | Out-Null

# 5. Start it.
Write-Host "Starting service $name ..."
Start-Service -Name $name
if (-not (Wait-ServiceStatus $name 'Running' 20)) { Write-Warning "Service $name is not Running after 20 seconds." }

Get-Service -Name $name | Format-Table Name, DisplayName, Status, StartType -AutoSize

# 6. What the service logged.
Start-Sleep -Seconds 4
$events = @()
try {
    $events = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = $name; StartTime = $started.AddSeconds(-1) } -MaxEvents 10 -ErrorAction Stop)
} catch {
    # Get-WinEvent throws when nothing matches.
}
if ($events.Count -gt 0) {
    Write-Host "Event log entries from $name since the install began:"
    $events | Sort-Object TimeCreated | ForEach-Object {
        Write-Host ("  {0}  {1,-11} {2}" -f $_.TimeCreated.ToString('HH:mm:ss'), $_.LevelDisplayName, ($_.Message -replace '\s+', ' '))
    }
} else {
    Write-Host "No event log entries from $name yet."
}

$busy = $events | Where-Object { $_.Message -match 'in use by another program' }
$vendor = @(Get-Process -Name 'SCCS', 'SCCSLaunch' -ErrorAction SilentlyContinue)
if ($busy -or $vendor.Count -gt 0) {
    Write-Host ''
    Write-Host 'The panel port is held by another program, so the screen is not being driven yet.'
    if ($vendor.Count -gt 0) {
        Write-Host ('The vendor app is running: ' + (($vendor | ForEach-Object { $_.ProcessName + ' (' + $_.Id + ')' }) -join ', ') + '.')
    }
    Write-Host 'Stop it and keep it from starting at logon with:'
    Write-Host '  .\scripts\vendor-app.ps1 -Disable'
    Write-Host 'The service keeps retrying and takes the port once it is free.'
}
