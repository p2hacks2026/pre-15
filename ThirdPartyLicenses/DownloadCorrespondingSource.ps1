# Fetch the exact Debian source packages for the Vosk Windows x64 runtime DLLs.
# Download and checksum verification only; no installation or compilation.
param([string]$Destination = (Join-Path $env:USERPROFILE 'Downloads\VoskCorrespondingSource'))
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$Destination = [System.IO.Path]::GetFullPath($Destination)
New-Item -Path $Destination -ItemType Directory -Force | Out-Null
$base = 'https://deb.debian.org/debian/pool/main/'
$files = @(
    @{ Path = 'g/gcc-10/gcc-10_10.2.1-6.dsc'; Name = 'gcc-10_10.2.1-6.dsc'; MD5 = '7f2ee7b2dced155b805667ea0e649a9e' }
    @{ Path = 'g/gcc-10/gcc-10_10.2.1.orig.tar.xz'; Name = 'gcc-10_10.2.1.orig.tar.xz'; MD5 = '9588b98b4144a6e319d9ed9b25610bed' }
    @{ Path = 'g/gcc-10/gcc-10_10.2.1-6.debian.tar.xz'; Name = 'gcc-10_10.2.1-6.debian.tar.xz'; MD5 = 'c109c504c963c75873ecc223ca68565b' }
    @{ Path = 'g/gcc-mingw-w64/gcc-mingw-w64_24.2.dsc'; Name = 'gcc-mingw-w64_24.2.dsc'; MD5 = '1d6f6cbdb9ad97c64223902b2e8e0c50' }
    @{ Path = 'g/gcc-mingw-w64/gcc-mingw-w64_24.2.tar.xz'; Name = 'gcc-mingw-w64_24.2.tar.xz'; MD5 = 'c07dafc2d328dde7c98d1179539dac12' }
    @{ Path = 'm/mingw-w64/mingw-w64_8.0.0-1.dsc'; Name = 'mingw-w64_8.0.0-1.dsc'; MD5 = '8ff255372e97889ef3bfada07b376032' }
    @{ Path = 'm/mingw-w64/mingw-w64_8.0.0.orig.tar.bz2'; Name = 'mingw-w64_8.0.0.orig.tar.bz2'; MD5 = 'e6ed923249d249ff6489d13fe3a15691' }
    @{ Path = 'm/mingw-w64/mingw-w64_8.0.0.orig.tar.bz2.asc'; Name = 'mingw-w64_8.0.0.orig.tar.bz2.asc'; MD5 = '1a889ff4ab30e834e904083b21f0525e' }
    @{ Path = 'm/mingw-w64/mingw-w64_8.0.0-1.debian.tar.xz'; Name = 'mingw-w64_8.0.0-1.debian.tar.xz'; MD5 = '6e792e548a30c007c0d0d005a64bf5ad' }
)
$report = Join-Path $Destination 'SourceVerification.txt'
$hashFile = Join-Path $Destination 'SHA256SUMS.txt'
$archive = Join-Path $Destination 'VoskCorrespondingSource.zip'
Remove-Item -LiteralPath $report, $hashFile -ErrorAction SilentlyContinue
$hashLines = @()
$verified = @()
foreach ($file in $files) {
    $target = Join-Path $Destination $file.Name
    if (-not ((Test-Path -LiteralPath $target -PathType Leaf) -and
        (Get-FileHash -LiteralPath $target -Algorithm MD5).Hash.ToLowerInvariant() -eq $file.MD5)) {
        $partial = "$target.partial"
        try {
            Invoke-WebRequest -Uri ($base + $file.Path) -OutFile $partial -UseBasicParsing
            if ((Get-FileHash -LiteralPath $partial -Algorithm MD5).Hash.ToLowerInvariant() -ne $file.MD5) {
                throw "MD5 mismatch: $($file.Name)"
            }
            Move-Item -LiteralPath $partial -Destination $target -Force
        } finally {
            if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial -Force }
        }
    }
    $hash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant()
    $hashLines += "$hash  $($file.Name)"
    $verified += $target
    Write-Host "Verified: $($file.Name)"
}
# Verify all SHA-256 entries and sizes in the .dsc manifests.
# PGP signatures are retained, not authenticated by this helper.
$knownNames = @($files | ForEach-Object { $_.Name })
foreach ($file in ($files | Where-Object { $_.Name.EndsWith('.dsc') })) {
    $inSha256 = $false
    $entryCount = 0
    foreach ($line in (Get-Content -LiteralPath (Join-Path $Destination $file.Name))) {
        if ($line -eq 'Checksums-Sha256:') { $inSha256 = $true; continue }
        if (-not $inSha256) { continue }
        if ($line -match '^\s+([a-fA-F0-9]{64})\s+([0-9]+)\s+([^\s]+)$') {
            $expectedHash = $Matches[1].ToLowerInvariant()
            $expectedSize = [long]$Matches[2]
            $name = $Matches[3]
            if ($name -notin $knownNames) { throw "Unexpected DSC entry: $name" }
            $item = Get-Item -LiteralPath (Join-Path $Destination $name)
            if ($item.Length -ne $expectedSize -or
                (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToLowerInvariant() -ne $expectedHash) {
                throw "DSC checksum/size mismatch: $name"
            }
            $entryCount++
        } elseif ($line -notmatch '^\s') { $inSha256 = $false }
    }
    if ($entryCount -eq 0) { throw "No SHA-256 entries in $($file.Name)" }
    Write-Host "DSC SHA-256 verified: $($file.Name) ($entryCount entries)"
}
$hashLines | Set-Content -LiteralPath $hashFile -Encoding ASCII
@(
    'PASS: 9/9 Debian source files match the published MD5 checksums.'
    'PASS: All listed .dsc SHA-256 and size entries match.'
    'PGP signatures were not verified; source was not rebuilt.'
    "Verified at UTC: $([DateTime]::UtcNow.ToString('o'))"
    ''
    $hashLines
) | Set-Content -LiteralPath $report -Encoding ASCII
Compress-Archive -LiteralPath ($verified + @($hashFile, $report)) -DestinationPath $archive -Force
Write-Host 'PASS: 9/9 files verified. Source archive created.'
Write-Host "Report: $report"
Write-Host "Archive: $archive"
