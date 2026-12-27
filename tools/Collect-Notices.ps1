[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Destination,
    [string]$PackageRoot = $env:NUGET_PACKAGES
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$assetsFile = Join-Path $repo 'src/Desktop/obj/project.assets.json'
if (-not (Test-Path -LiteralPath $assetsFile)) { throw 'Restore src/Desktop/Desktop.csproj for win-x64 first.' }
$assets = Get-Content -LiteralPath $assetsFile -Raw -Encoding UTF8 | ConvertFrom-Json
if (-not $PackageRoot) { $PackageRoot = $assets.project.restore.packagesPath }
$PackageRoot = (Resolve-Path -LiteralPath $PackageRoot).Path

# Desktop's restored package closure covers all four project references. Skip test tooling.
$packages = @($assets.libraries.PSObject.Properties | Where-Object { $_.Value.type -eq 'package' } |
    ForEach-Object { $_.Name })
$framework = $assets.project.frameworks.PSObject.Properties | Select-Object -First 1
foreach ($pack in $framework.Value.downloadDependencies) {
    if ($pack.name -in @('Microsoft.NETCore.App.Runtime.win-x64',
                         'Microsoft.WindowsDesktop.App.Runtime.win-x64', 'Microsoft.Windows.SDK.NET.Ref')) {
        $version = ($pack.version -split ',')[0].TrimStart('[')
        $packages += "$($pack.name)/$version"
    }
}

$out = [System.IO.Directory]::CreateDirectory($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)).FullName
# The second copy lives one level deeper than the root notice.
$notice = Get-Content -LiteralPath (Join-Path $repo 'THIRD-PARTY.md') -Encoding UTF8 -Raw
$notice.Replace('](packs/', '](../packs/') | Set-Content -LiteralPath (Join-Path $out 'THIRD-PARTY.md') -Encoding utf8 -NoNewline
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination (Join-Path $out 'Apache-2.0.txt') -Force
foreach ($file in @('Intel-IPP-EULA.rtf', 'Third-party-licenses.txt')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "notices/$file") -Destination $out -Force
}

$rows = foreach ($package in ($packages | Sort-Object -Unique)) {
    $id, $version = $package.Split('/')
    $path = Join-Path $PackageRoot $package.ToLowerInvariant()
    $spec = Join-Path $path ($id.ToLowerInvariant() + '.nuspec')
    $metadata = ([xml](Get-Content -LiteralPath $spec -Raw -Encoding UTF8)).package.metadata
    $license = $metadata.license.InnerText
    if (-not $license) { $license = $metadata.licenseUrl }
    $url = $metadata.repository.url
    if (-not $url) { $url = $metadata.projectUrl }
    $source = "$url"
    if ($metadata.repository.commit) { $source += " @ $($metadata.repository.commit)" }
    foreach ($file in (Get-ChildItem -LiteralPath $path -File)) {
        if ($file.Name -match '^(LICENSE|COPYING|NOTICE|THIRD[-_]?PARTY[-_]?NOTICES?)(\.(md|txt|rtf))?$') {
            $name = "$id-$version-$($file.Name)"
            if (-not $file.Extension) { $name += '.txt' }
            Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $out $name) -Force
        }
    }
    [pscustomobject]@{
        Package = $id; Version = $version; Authors = $metadata.authors
        Copyright = $metadata.copyright; License = $license
        Source = $source; NuGet = "https://www.nuget.org/packages/$id/$version"
    }
}
$rows | Export-Csv -LiteralPath (Join-Path $out 'NuGet.csv') -Encoding UTF8 -NoTypeInformation
if (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $out) 'GameAgent.Next.exe')) {
    $plugin = Get-ChildItem -LiteralPath (Split-Path -Parent $out) -Recurse -File -Filter 'opencv_videoio_ffmpeg*.dll'
    if ($plugin) { throw 'The base distribution excludes the optional FFmpeg plugin. Publish into a clean directory.' }
}
Write-Output "Collected $($rows.Count) package records in $out"
