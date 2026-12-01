param(
    [Parameter(Mandatory)][string]$Tag,
    [Parameter(Mandatory)][string]$ZipPath,
    [Parameter(Mandatory)][string]$ChecksumPath
)
$ErrorActionPreference = 'Stop'
if ($Tag -notmatch '^v\d+\.\d+\.\d+$') { throw 'Tag must look like v1.2.3.' }
if (-not $env:GITEE_TOKEN) { throw 'GITEE_TOKEN is required.' }
$zip = Get-Item -LiteralPath $ZipPath
$checksum = Get-Item -LiteralPath $ChecksumPath
if ($zip.Name -ne 'Kutu-win-x64.zip' -or $checksum.Name -ne 'Kutu-win-x64.zip.sha256') { throw 'Unexpected update asset names.' }
if ($zip.Length -ge 100MB) { throw 'Gitee release attachment limit is 100 MB.' }
$headers = @{ Authorization = "Bearer $env:GITEE_TOKEN" }
$base = 'https://gitee.com/api/v5/repos/KelvinFan/kutu/releases'
$release = $null
try { $release = Invoke-RestMethod -Uri "$base/tags/$Tag" -Headers $headers -TimeoutSec 30 }
catch {
    if ([int]$_.Exception.Response.StatusCode -ne 404) { throw }
}
if (-not $release) {
    $release = Invoke-RestMethod -Uri $base -Method Post -Headers $headers -TimeoutSec 30 -Body @{
        access_token = $env:GITEE_TOKEN
        tag_name = $Tag
        name = $Tag
        body = "Kutu $Tag"
        target_commitish = 'main'
    }
}
if (-not $release.id) { throw 'Gitee did not return a release ID.' }
$uploadUrl = "$base/$($release.id)/attach_files"
foreach ($asset in @($zip, $checksum)) {
    Invoke-RestMethod -Uri $uploadUrl -Method Post -Headers $headers -TimeoutSec 300 -Form @{
        access_token = $env:GITEE_TOKEN
        file = $asset
    } | Out-Null
    Write-Host "Uploaded to Gitee: $($asset.Name)"
}
