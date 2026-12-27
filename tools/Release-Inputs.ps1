# Shared manifest for the Windows and source archives. Never copy docs recursively.
$releaseVersion = '0.8.3-center.1'
$releaseDocuments = @(
    'LICENSE','NOTICE','THIRD-PARTY.md','README.md','CONTRIBUTING.md','CHANGELOG.md',
    '使用说明.txt','docs/接入新游戏.md',
    'docs/architecture.md','docs/companion.md','docs/agent-research.md','docs/tasks.md','docs/community-test.md','docs/evaluation.md','docs/guides.md','docs/player-feedback.txt',
    'docs/install.md','docs/models.md','docs/presentation-bench.md','docs/replay.md','docs/tracking.md','docs/游戏管理中心.md',
    'docs/images/editor.png','docs/images/tracking.png','docs/measurements/desktop-check.txt',
    'docs/measurements/sample-1.json','docs/measurements/sample-2.json','docs/measurements/sample-3.json'
)
$releaseOptionalDocuments = @(
    'docs/live-load.md','docs/measurements/live-load.json','docs/measurements/deployed-check.txt',
    'docs/render-bench.md','docs/measurements/render-bench.json',
    'docs/measurements/tracking-stability.csv','docs/measurements/desktop-stability.csv',
    'docs/measurements/soak-summary.txt'
)
$releaseGuide = 'packs/outer-wilds.zh-CN.json'
$releaseGuideLicense = 'packs/CC-BY-SA-4.0.txt'
$releaseNotices = @('tools/notices/Intel-IPP-EULA.rtf','tools/notices/Third-party-licenses.txt')
$zeroPackRoot = 'packs/game-center/steam-1782120'
$releasePackFiles = @(
    $releaseGuide,
    "$zeroPackRoot/manifest.json","$zeroPackRoot/sources.json","$zeroPackRoot/intents.json",
    "$zeroPackRoot/recipes.json","$zeroPackRoot/story.json",
    "$zeroPackRoot/ZERO-Sievert-新手攻略.gamepack","$zeroPackRoot/仓库去留一图流.html"
)
# Allowed in a developer checkout only. A stale Git index must not publish generated catalogs.
$releaseLocalOnly = @(
    "$zeroPackRoot/items.json","$zeroPackRoot/field-guide.json",
    'tools/ZeroBridge/XunjiPickup/items.script'
)
$releasePortableTools = @(
    'tools/StateDemo/server.py',
    'tools/ZeroBridge/README.md','tools/ZeroBridge/Inventory.md','tools/ZeroBridge/Pickup.md',
    'tools/ZeroBridge/XunjiState/icon.png','tools/ZeroBridge/XunjiState/init.script','tools/ZeroBridge/XunjiState/meta.ini',
    'tools/ZeroBridge/XunjiInventory/icon.png','tools/ZeroBridge/XunjiInventory/init.script','tools/ZeroBridge/XunjiInventory/meta.ini',
    'tools/ZeroBridge/XunjiPickup/icon.png','tools/ZeroBridge/XunjiPickup/init.script','tools/ZeroBridge/XunjiPickup/meta.ini',
    'tools/ZeroKnowledge/README.md','tools/ZeroKnowledge/本机生成.md',
    'tools/ZeroKnowledge/bootstrap.py','tools/ZeroKnowledge/index_zero.py','tools/ZeroKnowledge/build.py',
    'tools/ZeroKnowledge/notes/bili.json','tools/ZeroKnowledge/notes/chart.json',
    'tools/ZeroKnowledge/recipes.md','tools/ZeroKnowledge/recipes.py','tools/ZeroKnowledge/recipes.txt',
    'tools/ZeroKnowledge/recipes_tests.py','tools/ZeroKnowledge/report.py','tools/ZeroKnowledge/pickup_preview.py',
    'tools/ZeroKnowledge/story.md','tools/ZeroKnowledge/story.py','tools/ZeroKnowledge/story_tests.py',
    'tools/LeagueSummary/README.md','tools/LeagueSummary/bridge.cjs'
)
$releaseSourceTools = $releasePortableTools + @(
    'tools/ZeroReplay/Program.cs','tools/ZeroReplay/ZeroReplay.csproj'
)

function Assert-GameAgentRegularFile {
    param([string]$Root, [string]$RelativePath, [long]$MaxBytes = 3MB)
    # Inspect each ancestor before descending, including junctions on Windows.
    $current = $Root
    foreach ($part in $RelativePath.Split('/')) {
        if ($part -in @('','.','..') -or $part -match '[:\\]') { throw "Invalid release path: $RelativePath" }
        $current = Join-Path $current $part
        $item = Get-Item -LiteralPath $current -Force -ErrorAction Stop
        if ($item.LinkType -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Linked release path: $current"
        }
    }
    if ($item.PSIsContainer -or $item.Length -gt $MaxBytes) { throw "Unexpected release input: $RelativePath" }
}

function Get-GameAgentDocuments {
    param([string]$Root)
    foreach ($path in $releaseDocuments + $releaseOptionalDocuments) {
        if ($path -cin $releaseOptionalDocuments -and -not (Test-Path -LiteralPath (Join-Path $Root $path))) { continue }
        Assert-GameAgentRegularFile $Root $path
        $path
    }
}

function Assert-GameAgentNewOutput {
    param([string[]]$Paths)
    foreach ($path in $Paths) {
        if (Test-Path -LiteralPath $path) { throw "Output already exists. Choose another -OutputDirectory. Kept $path" }
    }
}

function Get-GameAgentPackFiles {
    param([string]$Root, [switch]$Checkout)
    # Only descend into the reviewed directories after rejecting all links at each level.
    foreach ($dir in @('packs','packs/game-center',$zeroPackRoot)) {
        $item = Get-Item -LiteralPath (Join-Path $Root $dir) -Force -ErrorAction Stop
        if (-not $item.PSIsContainer -or $item.LinkType -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Invalid package directory: $dir"
        }
        foreach ($child in Get-ChildItem -LiteralPath $item.FullName -Force) {
            $path = "$dir/$($child.Name)"
            if ($child.LinkType -or ($child.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw "Linked package path: $path"
            }
            if ($child.PSIsContainer -and $path -cin @('packs/game-center',$zeroPackRoot)) { continue }
            if ($child.PSIsContainer) { throw "Unexpected package directory: $path" }
            if ($Checkout -and ($path -ceq $releaseGuideLicense -or $path -cin $releaseLocalOnly)) { continue }
            if ($path -cnotin $releasePackFiles) { throw "Unexpected package file: $path" }
        }
    }
    foreach ($file in $releasePackFiles) {
        Assert-GameAgentRegularFile $Root $file
        $file
    }
}

function Get-GameAgentRuntimeFiles {
    param([string]$Root)
    # Only enumerate fresh SDK output, before docs, notices or smoke-test data exist.
    $fixed = @('LICENSE','NOTICE','GameAgent.Next.exe','createdump.exe',
        'GameAgent.Next.deps.json','GameAgent.Next.runtimeconfig.json')
    foreach ($entry in Get-ChildItem -LiteralPath $Root -Force) {
        if ($entry.LinkType -or ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Linked SDK output: $entry"
        }
        if (-not $entry.PSIsContainer) {
            if ($entry.Name -cnotin $fixed -and $entry.Name -notmatch '^[A-Za-z0-9_+.-]+\.dll$') {
                throw "Unexpected SDK output: $entry"
            }
            $entry.Name
            continue
        }
        if ($entry.Name -ceq 'packs') {
            Get-GameAgentPackFiles $Root
            continue
        }
        if ($entry.Name -cnotmatch '^[a-z]{2}(-[A-Z][a-zA-Z]{1,3})?$') {
            throw "Unexpected SDK directory: $entry"
        }
        foreach ($child in Get-ChildItem -LiteralPath $entry.FullName -Force) {
            $path = "$($entry.Name)/$($child.Name)"
            if ($child.Name -notmatch '^[A-Za-z0-9_+.-]+\.resources\.dll$') {
                throw "Unexpected SDK output: $path"
            }
            Assert-GameAgentRegularFile $Root $path ([long]::MaxValue)
            $path
        }
    }
}

function Write-GameAgentArchive {
    param([string]$Root, [string[]]$Paths, [string]$Prefix, [string]$Archive)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    # Create mode fails if the ZIP already exists. Only add the reviewed entries.
    $zip = [IO.Compression.ZipFile]::Open($Archive,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($path in $Paths | Sort-Object -Unique) {
            if ($path -in $releaseLocalOnly) { throw "Local-only input refused: $path" }
            Assert-GameAgentRegularFile $Root $path ([long]::MaxValue)
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,(Join-Path $Root $path),"$Prefix/$path")
        }
    } finally { $zip.Dispose() }
    $hash = (Get-FileHash -LiteralPath $Archive -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $([IO.Path]::GetFileName($Archive))" | Out-File -LiteralPath "$Archive.sha256" -NoClobber -Encoding ascii
    $hash
}
