param([string]$OutputDir)
$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$projectFile = Join-Path $projectRoot 'Kutu.csproj'
$outputDir = if ($OutputDir) { [System.IO.Path]::GetFullPath($OutputDir, $projectRoot) } else { Join-Path $projectRoot 'publish\win-x64' }
$localDotnet = Join-Path $projectRoot '.dotnet\dotnet.exe'
$dotnet = if ($env:KUTU_DOTNET) { $env:KUTU_DOTNET } elseif (Test-Path $localDotnet) { $localDotnet } else { 'dotnet' }

& $dotnet publish $projectFile -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none -p:DebugSymbols=false -o $outputDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

Write-Host "Published: $outputDir\Kutu.exe"

$zip = Join-Path $outputDir 'Kutu-win-x64.zip'
$checksum = "$zip.sha256"
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip }
Compress-Archive -LiteralPath (Join-Path $outputDir 'Kutu.exe') -DestinationPath $zip -CompressionLevel Optimal
if ((Get-Item -LiteralPath $zip).Length -ge 100MB) { throw 'Gitee release ZIP exceeds the 100 MB attachment limit.' }
$digest = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath $checksum -Value "$digest  Kutu-win-x64.zip" -Encoding ascii
Write-Host "Update mirror package: $zip"
