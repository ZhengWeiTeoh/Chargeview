param([string]$Version='2.1.1')
$ErrorActionPreference='Stop'
if($Version -notmatch '^\d+\.\d+\.\d+$'){throw 'Use a numeric semantic version.'}
$root=$PSScriptRoot
$release=Join-Path $root "dist/v$Version"
& (Join-Path $root 'build.ps1') -OutputDirectory $release
$test=Start-Process -FilePath (Join-Path $release 'Chargeview.Native.exe') -ArgumentList '--test-logic' -Wait -PassThru
if($test.ExitCode -ne 0){throw 'Reliability tests failed.'}
$stage=Join-Path ([System.IO.Path]::GetTempPath()) ('Chargeview-package-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
try {
 $source=Join-Path $stage "Chargeview-v$Version-source"
 New-Item -ItemType Directory -Path $source | Out-Null
 foreach($item in @('src','packaging','README.md','CHANGELOG.md','THIRD-PARTY-NOTICES.txt','.gitignore','build.ps1','package.ps1')) {
  Copy-Item -LiteralPath (Join-Path $root $item) -Destination $source -Recurse
 }
 Compress-Archive -Path "$source/*" -DestinationPath (Join-Path $release "Chargeview-v$Version-source.zip") -Force
 $portable=Join-Path $stage 'portable'
 New-Item -ItemType Directory -Path $portable | Out-Null
 foreach($item in @('README.md','CHANGELOG.md','THIRD-PARTY-NOTICES.txt')){Copy-Item -LiteralPath (Join-Path $root $item) -Destination $portable}
 Copy-Item -LiteralPath (Join-Path $release 'Chargeview.Native.exe') -Destination $portable
 Compress-Archive -Path "$portable/*" -DestinationPath (Join-Path $release "Chargeview-v$Version-win-x86.zip") -Force
 Get-ChildItem -LiteralPath $release -File | Where-Object {$_.Extension -eq '.zip' -or $_.Extension -eq '.exe'} | Sort-Object Name | ForEach-Object {
  $hash=Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256
  $hash.Hash.ToLowerInvariant()+'  '+$_.Name
 } | Set-Content -LiteralPath (Join-Path $release 'SHA256SUMS.txt') -Encoding ascii
} finally {
 $resolved=[System.IO.Path]::GetFullPath($stage)
 $temporary=[System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath())
 if($resolved.StartsWith($temporary,[StringComparison]::OrdinalIgnoreCase) -and (Split-Path $resolved -Leaf).StartsWith('Chargeview-package-')){Remove-Item -LiteralPath $resolved -Recurse -Force}
}
Get-ChildItem -LiteralPath $release -File | Select-Object Name,Length
