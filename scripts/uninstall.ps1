#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Removes the AtomMan Screen service, its event log source and its install folder.
.DESCRIPTION
  Leaves nothing behind, including an edited atomman-screen.json. Safe to run when nothing
  is installed. Does not touch the vendor app (see vendor-app.ps1).
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$name       = 'AtomManScreen'
$installDir = Join-Path $env:ProgramFiles 'AtomManScreen'

$svc = Get-Service -Name $name -ErrorAction SilentlyContinue
if ($svc) {
    if ($svc.Status -ne 'Stopped') {
        Write-Host "Stopping service $name ..."
        Stop-Service -Name $name -Force
        $limit = (Get-Date).AddSeconds(20)
        while ((Get-Service -Name $name).Status -ne 'Stopped' -and (Get-Date) -lt $limit) { Start-Sleep -Milliseconds 300 }
    }
    & sc.exe delete $name | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sc.exe delete returned $LASTEXITCODE" }
    Write-Host "Deleted service $name"
} else {
    Write-Host "Service $name is not installed."
}

# The process can outlive the status change for a moment, and would lock the folder.
$limit = (Get-Date).AddSeconds(10)
while ((Get-Process -Name 'AtomManScreen' -ErrorAction SilentlyContinue) -and (Get-Date) -lt $limit) {
    Start-Sleep -Milliseconds 300
}

if ([System.Diagnostics.EventLog]::SourceExists($name)) {
    [System.Diagnostics.EventLog]::DeleteEventSource($name)
    Write-Host "Removed event log source $name"
}

if (Test-Path -LiteralPath $installDir) {
    Remove-Item -LiteralPath $installDir -Recurse -Force
    Write-Host "Removed $installDir"
}

$left = @()
if (Get-Service -Name $name -ErrorAction SilentlyContinue) { $left += 'service (marked for deletion; it goes when its handles close)' }
if (Test-Path -LiteralPath $installDir) { $left += 'install folder' }
if ($left.Count -gt 0) { Write-Warning ('Still present: ' + ($left -join ', ')) } else { Write-Host 'Nothing left behind.' }
