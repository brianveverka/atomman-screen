<#
.SYNOPSIS
  Stops, restores or reports on the vendor app (SCCS) that normally drives the screen.
.DESCRIPTION
  -Disable  stop SCCS and SCCSLaunch and disable the SCCSLaunch scheduled task (needs an
            elevated shell)
  -Enable   enable the SCCSLaunch task and start it (needs an elevated shell)
  -Status   print the processes, the task state and who holds the panel's serial port
            (works without elevation)

  Only one program can hold the panel's serial port. This script never creates or changes a
  firewall rule: blocking the vendor app leaks a port for every failed connection (see
  docs/background.md). It never uninstalls or deletes anything of the vendor's. Safe when the
  vendor app is not installed. Makes no network connection.
#>
[CmdletBinding()]
param(
    [switch]$Disable,
    [switch]$Enable,
    [switch]$Status
)

$ErrorActionPreference = 'Stop'

$taskName     = 'SCCSLaunch'
$processNames = @('SCCS', 'SCCSLaunch')
$serviceName  = 'AtomManScreen'
$panelId      = 'USB\VID_0416&PID_50A1'

if ((@($Disable, $Enable, $Status) | Where-Object { $_ }).Count -ne 1) {
    Write-Host 'Give exactly one of -Disable, -Enable, -Status.'
    exit 2
}

function Test-Admin {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    return ([Security.Principal.WindowsPrincipal]$id).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-Task {
    return Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue | Select-Object -First 1
}

# By name, and where the path can be read (it cannot without elevation) only from a folder
# that holds both vendor executables, so an unrelated program of the same name is left alone.
function Get-VendorProcesses {
    return @(Get-Process -Name $processNames -ErrorAction SilentlyContinue | Where-Object {
        if (-not $_.Path) { return $true }
        $dir = Split-Path -LiteralPath $_.Path
        (Test-Path -LiteralPath (Join-Path $dir 'SCCS.exe')) -and (Test-Path -LiteralPath (Join-Path $dir 'SCCSLaunch.exe'))
    })
}

function Get-PanelPort {
    $dev = Get-CimInstance -ClassName Win32_PnPEntity -ErrorAction SilentlyContinue |
        Where-Object { $_.DeviceID -like ($panelId + '*') -and $_.Name -match '\((COM\d+)\)' } |
        Select-Object -First 1
    if ($dev) { return $Matches[1] }
    return $null
}

if ($Disable -or $Enable) {
    if (-not (Test-Admin)) {
        Write-Host 'This needs an elevated PowerShell (Run as administrator).'
        exit 1
    }
}

if ($Disable) {
    $task = Get-Task
    if ($task) {
        Disable-ScheduledTask -TaskName $task.TaskName -TaskPath $task.TaskPath | Out-Null
        Write-Host "Disabled scheduled task $taskName"
    } else {
        Write-Host "Scheduled task $taskName not found (vendor app not installed?)."
    }
    # Task first, so nothing relaunches the app while it is being stopped.
    $procs = Get-VendorProcesses
    if ($procs.Count -gt 0) {
        $procs | Stop-Process -Force
        Write-Host ('Stopped: ' + (($procs | ForEach-Object { $_.ProcessName + ' (' + $_.Id + ')' }) -join ', '))
        Start-Sleep -Seconds 2
        $left = Get-VendorProcesses
        if ($left.Count -gt 0) {
            Write-Host ('Still running: ' + (($left | ForEach-Object { $_.ProcessName + ' (' + $_.Id + ')' }) -join ', ') + '. Run this again.')
            exit 1
        }
    } else {
        Write-Host 'The vendor app is not running.'
    }
}
elseif ($Enable) {
    $task = Get-Task
    if (-not $task) {
        Write-Host "Scheduled task $taskName not found (vendor app not installed?). Nothing to enable."
        exit 0
    }
    if (Get-Service -Name $serviceName -ErrorAction SilentlyContinue | Where-Object { $_.Status -eq 'Running' }) {
        Write-Host "Service $serviceName is running and holds the panel port. Stop it first (Stop-Service $serviceName), then run this again."
        exit 1
    }
    Enable-ScheduledTask -TaskName $task.TaskName -TaskPath $task.TaskPath | Out-Null
    Write-Host "Enabled scheduled task $taskName"
    Start-ScheduledTask -TaskName $task.TaskName -TaskPath $task.TaskPath
    Write-Host "Started scheduled task $taskName"
}
else {
    $procs = Get-VendorProcesses
    if ($procs.Count -gt 0) {
        Write-Host 'Vendor processes:'
        $procs | ForEach-Object { Write-Host ('  {0} (pid {1})' -f $_.ProcessName, $_.Id) }
    } else {
        Write-Host 'Vendor processes: none running'
    }

    $task = Get-Task
    if ($task) { Write-Host ("Scheduled task {0}: {1}" -f $taskName, $task.State) }
    else { Write-Host "Scheduled task ${taskName}: not found" }

    $svc = Get-Service -Name $serviceName -ErrorAction SilentlyContinue
    if ($svc) { Write-Host ("Service {0}: {1}" -f $serviceName, $svc.Status) }
    else { Write-Host "Service ${serviceName}: not installed" }

    $port = Get-PanelPort
    if (-not $port) {
        Write-Host "Panel port: no device $panelId found"
    } else {
        # Opening the port tells us whether anybody holds it; access denied means somebody does.
        $sp = New-Object System.IO.Ports.SerialPort $port
        $holder = $null
        try {
            $sp.Open()
            $sp.Close()
            $holder = 'free'
        } catch [System.UnauthorizedAccessException] {
            $holder = 'held'
        } catch {
            $holder = 'unknown (' + $_.Exception.Message + ')'
        } finally {
            $sp.Dispose()
        }
        if ($holder -eq 'held') {
            $who = @()
            if ($procs.Count -gt 0) { $who += 'the vendor app (' + (($procs | ForEach-Object { $_.ProcessName }) -join ', ') + ')' }
            if ($svc -and $svc.Status -eq 'Running') { $who += "the $serviceName service" }
            if ($who.Count -eq 0) { $who += 'a program this script cannot identify' }
            Write-Host ("Panel port {0}: held, probably by {1}" -f $port, ($who -join ' or '))
        } else {
            Write-Host ("Panel port {0}: {1}" -f $port, $holder)
        }
    }
}
