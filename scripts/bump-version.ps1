param([ValidateSet('Patch', 'Minor', 'Major')][string]$Part = 'Patch')
$ErrorActionPreference = 'Stop'
$projectFile = Join-Path (Split-Path -Parent $PSScriptRoot) 'Kutu.csproj'
$content = Get-Content -LiteralPath $projectFile -Raw
$matches = [regex]::Matches($content, '<Version>(\d+)\.(\d+)\.(\d+)</Version>')
if ($matches.Count -ne 1) { throw 'Expected exactly one three-part Version in Kutu.csproj.' }
$match = $matches[0]
$major = [int]$match.Groups[1].Value
$minor = [int]$match.Groups[2].Value
$patch = [int]$match.Groups[3].Value
switch ($Part) {
    'Major' { $major++; $minor = 0; $patch = 0 }
    'Minor' { $minor++; $patch = 0 }
    'Patch' { $patch++ }
}
$version = "$major.$minor.$patch"
$updated = $content.Replace($match.Value, "<Version>$version</Version>")
Set-Content -LiteralPath $projectFile -Value $updated -NoNewline -Encoding utf8
Write-Host "Kutu version: $version"
