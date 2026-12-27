[CmdletBinding()]
param(
    [string] $DotNet = 'dotnet',
    [switch] $NoRestore,
    [switch] $Trial,
    [string] $OutputDirectory
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. "$PSScriptRoot/Release-Inputs.ps1"
$out = if ($OutputDirectory) {
    $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
} elseif ($Trial) {
    Join-Path $root ("artifacts/preview-" + [Guid]::NewGuid().ToString('N').Substring(0,8))
} else { Join-Path $root 'artifacts' }
Push-Location -LiteralPath $root
try {
    $name = "GameAgentNext-${releaseVersion}-win-x64"
    $dest = Join-Path $out $name
    $archive = "$dest.zip"
    $check = Join-Path $out 'package-smoke'
    Assert-GameAgentNewOutput @($dest, $archive, "$archive.sha256", $check)
    foreach ($inputPath in $releasePortableTools) { Assert-GameAgentRegularFile $root $inputPath }
    $documents = @(Get-GameAgentDocuments $root) + $releaseGuideLicense + $releasePortableTools
    foreach ($path in $releaseNotices + @($releaseGuideLicense,'tools/Collect-Notices.ps1')) {
        Assert-GameAgentRegularFile $root $path
    }
    # Desktop.csproj imports NOTICE* and packs/*.json. Refuse unreviewed matches before publishing.
    foreach ($item in Get-ChildItem -LiteralPath $root -File -Force -Filter 'NOTICE*') {
        if ($item.Name -cne 'NOTICE') { throw "Unexpected notice: $item" }
    }
    Get-GameAgentPackFiles $root -Checkout | Out-Null
    $restore = @()
    if ($NoRestore) { $restore = @('--no-restore') }
    & $DotNet publish src/Desktop/Desktop.csproj -c Release -r win-x64 --self-contained true -m:1 -p:UseSharedCompilation=false -p:DebugType=None -p:IncludeLocalPacks=false -o $dest @restore
    if ($LASTEXITCODE -ne 0) { throw "Publish failed ($LASTEXITCODE)" }
    $runtime = @(Get-GameAgentRuntimeFiles $dest)
    foreach ($path in $documents) {
        $target = Join-Path $dest $path
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))
        Copy-Item -LiteralPath $path -Destination $target -Force
    }
    & "$PSScriptRoot/Collect-Notices.ps1" -Destination "$dest/licenses"
    $licenses = foreach ($file in Get-ChildItem -LiteralPath "$dest/licenses" -Force) {
        if ($file.Name -notin @('Apache-2.0.txt','Intel-IPP-EULA.rtf','Third-party-licenses.txt','THIRD-PARTY.md','NuGet.csv') -and
            $file.Name -notmatch '^.+-(LICENSE|COPYING|NOTICE|THIRD[-_]?PARTY[-_]?NOTICES?)\.(md|txt|rtf)$') {
            throw "Unexpected license: $file"
        }
        Assert-GameAgentRegularFile $dest "licenses/$($file.Name)"
        "licenses/$($file.Name)"
    }
    foreach ($file in @('GameAgent.Next.exe','coreclr.dll','PresentationFramework.dll','Microsoft.Windows.SDK.NET.dll',
        'OpenCvSharpExtern.dll','e_sqlite3.dll','libvosk.dll','libgcc_s_seh-1.dll','libstdc++-6.dll','libwinpthread-1.dll',
        'licenses/NuGet.csv') + $releasePackFiles) {
        if (-not (Test-Path -LiteralPath (Join-Path $dest $file) -PathType Leaf)) { throw "Missing $file" }
    }
    & "$dest/GameAgent.Next.exe" --self-test $check | Out-Host
    if ($LASTEXITCODE -ne 0 -or (Get-Content -LiteralPath "$check/checks.log" -Tail 1) -ne 'PASS') {
        throw "Self test failed. See $check."
    }
    $centerCheck = Join-Path $check 'game-center'
    & "$dest/GameAgent.Next.exe" --self-test $centerCheck --center-test --offline | Out-Host
    if ($LASTEXITCODE -ne 0 -or (Get-Content -LiteralPath "$centerCheck/checks.log" -Tail 1) -ne 'PASS') {
        throw "Offline game center check failed. See $centerCheck."
    }
    $generated = foreach ($file in @('outer-wilds.zh-CN.gamepack','example.gamepack')) {
        Assert-GameAgentRegularFile $out "package-smoke/$file"
        Copy-Item -LiteralPath "$check/$file" -Destination "$dest/packs"
        "packs/$file"
    }
    $checksum = Write-GameAgentArchive $dest ($runtime + $documents + $licenses + $generated) $name $archive
    Write-Output "Verified $archive"
    Write-Output "SHA-256 $checksum"
} finally { Pop-Location }
