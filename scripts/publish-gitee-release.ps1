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
$expectedHash = ((Get-Content -LiteralPath $checksum.FullName -Raw).Trim() -split '\s+')[0]
if ($expectedHash -notmatch '^[a-fA-F0-9]{64}$' -or
    (Get-FileHash -LiteralPath $zip.FullName -Algorithm SHA256).Hash -ne $expectedHash) {
    throw 'ZIP does not match its SHA-256 checksum file.'
}
$headers = @{ Authorization = "Bearer $env:GITEE_TOKEN" }
$base = 'https://gitee.com/api/v5/repos/KelvinFan/kutu/releases'
function Invoke-GiteeRequest {
    param([string]$Uri, [string]$Method = 'Get')
    for ($attempt = 1; $attempt -le 4; $attempt++) {
        try { return Invoke-RestMethod -Uri $Uri -Method $Method -Headers $headers -TimeoutSec 60 }
        catch {
            $response = $_.Exception.Response
            if ($response -and [int]$response.StatusCode -ge 400 -and [int]$response.StatusCode -lt 500) { throw }
            if ($attempt -eq 4) { throw }
            Write-Warning "Gitee API request failed; retrying (attempt $($attempt + 1)/4)."
            Start-Sleep -Seconds (@(3, 7, 15)[$attempt - 1])
        }
    }
}
$version = [version]$Tag.Substring(1)
$allReleases = Invoke-GiteeRequest -Uri $base
$newer = @($allReleases | Where-Object {
    $_.tag_name -match '^v\d+\.\d+\.\d+$' -and [version]($_.tag_name.Substring(1)) -gt $version
})
if ($newer.Count -gt 0) {
    Write-Host "Skipped ${Tag}: Gitee already has a newer release."
    return
}
$release = $null
try { $release = Invoke-GiteeRequest -Uri "$base/tags/$Tag" }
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
$existingAssets = Invoke-GiteeRequest -Uri $uploadUrl
foreach ($asset in @($zip, $checksum)) {
    $existing = $existingAssets | Where-Object name -eq $asset.Name | Select-Object -First 1
    if ($existing) {
        if ($existing.size -ne $asset.Length) { throw "Gitee asset size mismatch: $($asset.Name)" }
        Write-Host "Already on Gitee: $($asset.Name)"
        continue
    }
    for ($attempt = 1; $attempt -le 2; $attempt++) {
        Write-Host "Uploading to Gitee: $($asset.Name) (attempt $attempt)"
        try {
            Invoke-RestMethod -Uri $uploadUrl -Method Post -Headers $headers -TimeoutSec 1200 -Form @{
                access_token = $env:GITEE_TOKEN
                file = $asset
            } | Out-Null
        }
        catch {
            # A timed-out response may still have completed on Gitee.
            $currentAssets = Invoke-GiteeRequest -Uri $uploadUrl
            if (-not ($currentAssets | Where-Object { $_.name -eq $asset.Name -and $_.size -eq $asset.Length })) {
                if ($attempt -eq 2) { throw }
                Write-Warning "Gitee upload did not complete; retrying $($asset.Name)."
                continue
            }
        }
        Write-Host "Uploaded to Gitee: $($asset.Name)"
        break
    }
}
$publishedAssets = Invoke-GiteeRequest -Uri $uploadUrl
foreach ($asset in @($zip, $checksum)) {
    if (-not ($publishedAssets | Where-Object { $_.name -eq $asset.Name -and $_.size -eq $asset.Length })) {
        throw "Gitee release is missing $($asset.Name)."
    }
}
foreach ($older in $allReleases) {
    if ($older.tag_name -notmatch '^v\d+\.\d+\.\d+$' -or
        [version]($older.tag_name.Substring(1)) -ge $version) { continue }
    Invoke-GiteeRequest -Uri "$base/$($older.id)" -Method Delete | Out-Null
    Write-Host "Removed older Gitee release: $($older.tag_name)"
}
