param([switch]$NoVersionBump, [switch]$NoLaunch)
$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$publishRoot = [IO.Path]::GetFullPath((Join-Path $projectRoot 'publish'))
$stagingDir = [IO.Path]::GetFullPath((Join-Path $publishRoot '.install-staging'))
$targetDir = [IO.Path]::GetFullPath((Join-Path $publishRoot 'current'))
$prefix = $publishRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar

function Assert-PublishChild([string]$path) {
    $resolved = [IO.Path]::GetFullPath($path)
    if (-not $resolved.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Path outside Kutu publish directory: $resolved"
    }
    if ((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw "Refusing to remove a reparse point: $resolved"
    }
}

if (-not $NoVersionBump) { & (Join-Path $PSScriptRoot 'bump-version.ps1') }
New-Item -ItemType Directory -Path $publishRoot -Force | Out-Null
if (Test-Path -LiteralPath $stagingDir) {
    Assert-PublishChild $stagingDir
    Remove-Item -LiteralPath $stagingDir -Recurse -Force
}
& (Join-Path $PSScriptRoot 'publish.ps1') -OutputDir $stagingDir

$oldProcesses = @(Get-Process Kutu -ErrorAction SilentlyContinue | Where-Object {
    try { $_.Path -and [IO.Path]::GetFullPath($_.Path).StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) }
    catch { $false }
})
foreach ($process in $oldProcesses) {
    Write-Host "Stopping old Kutu process $($process.Id): $($process.Path)"
    Stop-Process -Id $process.Id -ErrorAction Stop
}
foreach ($process in $oldProcesses) {
    try { Wait-Process -Id $process.Id -Timeout 10 -ErrorAction Stop }
    catch [Microsoft.PowerShell.Commands.ProcessCommandException] { }
}
$remaining = @(Get-Process Kutu -ErrorAction SilentlyContinue | Where-Object {
    try { $_.Path -and [IO.Path]::GetFullPath($_.Path).StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) }
    catch { $false }
})
if ($remaining.Count -gt 0) { throw 'Old Kutu processes are still running; previous build was kept.' }

$oldDirectories = @(Get-ChildItem -LiteralPath $publishRoot -Directory | Where-Object { $_.FullName -ne $stagingDir })
foreach ($directory in $oldDirectories) { Assert-PublishChild $directory.FullName }
foreach ($directory in $oldDirectories) { Remove-Item -LiteralPath $directory.FullName -Recurse -Force }
Move-Item -LiteralPath $stagingDir -Destination $targetDir
$exe = Join-Path $targetDir 'Kutu.exe'
if ($NoLaunch) {
    Write-Host "Installed: $exe"
} else {
    Start-Process -FilePath $exe -WorkingDirectory $targetDir
    Write-Host "Installed and launched: $exe"
}
