#Requires -Version 7
<#
    Starts the published app from the specified folder and fails if it exits before the wait
    ends. The .NET installation of the runner is hidden from the app, so it can only start on
    the runtime included next to it.
#>
param(
    [Parameter(Mandatory)]
    [string]$AppDirectory,
    [int]$Seconds = 15
)

$ErrorActionPreference = 'Stop'
$appName = 'Harp.Regulator'
$dotnetName = $IsWindows ? 'dotnet.exe' : 'dotnet'

$executable = Join-Path (Resolve-Path $AppDirectory) ($IsWindows ? "$appName.exe" : $appName)
if (-not (Test-Path $executable)) { throw "Could not find $executable" }

Get-ChildItem Env:DOTNET_ROOT* | Remove-Item
$env:DOTNET_DISABLE_GUI_ERRORS = '1'
$env:PATH = ($env:PATH -split [System.IO.Path]::PathSeparator |
    Where-Object { $_ -and -not (Test-Path (Join-Path $_ $dotnetName)) }) -join [System.IO.Path]::PathSeparator

$process = Start-Process -FilePath $executable -PassThru
Start-Sleep -Seconds $Seconds
if ($process.HasExited) {
    throw "$appName exited with code $($process.ExitCode) within $Seconds seconds"
}

Stop-Process -Id $process.Id -Force
Write-Host "$appName was still running after $Seconds seconds"
