# Package reviewed source only, excluding ignored build output and private local files.
[CmdletBinding()]
param([string] $OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. "$PSScriptRoot/Release-Inputs.ps1"
$output = if ($OutputDirectory) {
    $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
} else { Join-Path $root 'artifacts' }
Push-Location -LiteralPath $root
try {
    $name = "GameAgentNext-${releaseVersion}-source"
    $archive = Join-Path $output "$name.zip"
    Assert-GameAgentNewOutput @($archive, "$archive.sha256")
    $paths = @(git -c core.quotepath=false ls-files --cached --others --exclude-standard)
    if ($LASTEXITCODE -ne 0 -or $paths -notcontains 'GameAgentNext.slnx') { throw 'Expected a Git checkout.' }
    $paths = @($paths | Where-Object { $_ -notin $releaseLocalOnly })
    $allowed = @(Get-GameAgentDocuments $root) + $releaseNotices + $releasePackFiles + $releaseSourceTools + @(
        $releaseGuideLicense,'.gitignore','.gitattributes','GameAgentNext.slnx','src/Desktop/Compass.ico','src/Inference/WhaleWorker.py','src/OuterWildsBridge/manifest.json',
        '.github/FUNDING.yml','.github/ISSUE_TEMPLATE/guide.md','.github/ISSUE_TEMPLATE/problem.md',
        '.github/workflows/windows.yml','.github/workflows/release-draft.yml','.github/workflows/verify-release.yml',
        'tests/Soak/README.md',
        'tools/Collect-Notices.ps1','tools/Make-Icon.ps1','tools/Measure-Stability.ps1',
        'tools/Pack-Source.ps1','tools/Publish.ps1','tools/Release-Inputs.ps1','tools/Watch-Stability.ps1'
    )
    foreach ($path in $allowed) {
        if ($path -cnotin $paths) { throw "Missing from source checkout: $path" }
    }
    foreach ($path in $paths) {
        if ($path -cnotin $allowed -and $path -cnotmatch '^(src|tests)/[A-Za-z.]+/[A-Za-z.]+\.(cs|csproj|xaml|manifest)$') {
            throw "Review unexpected source path: $path"
        }
        Assert-GameAgentRegularFile $root $path
    }
    [void][IO.Directory]::CreateDirectory($output)
    $hash = Write-GameAgentArchive $root $paths 'game-agent-next' $archive
    Write-Output "$archive ($($paths.Count) files) SHA-256 $hash"
} finally { Pop-Location }
