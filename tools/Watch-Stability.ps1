# Run once. Observe only the two local test processes named by their own logs.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string] $Folder, [switch] $NoWait)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Folder).Path
$deadline = [DateTimeOffset]::UtcNow.AddMinutes(125)
$jobs = @(
    @{ Name='tracking'; Path='tracking.jsonl'; Process='dotnet','Soak' },
    @{ Name='desktop'; Path='desktop/desktop-soak.jsonl'; Process='GameAgent.Next','dotnet' }
)
$reports = @()
foreach ($job in $jobs) {
    $log = Join-Path $root $job.Path
    $head = Get-Content -LiteralPath $log -Encoding utf8 -TotalCount 1 | ConvertFrom-Json
    $proc = Get-Process -Id $head.pid -ErrorAction SilentlyContinue
    if ($proc -and !$NoWait) {
        $offset = ([datetimeoffset]$head.utc - [datetimeoffset]$proc.StartTime).TotalSeconds
        if ($proc.ProcessName -notin $job.Process -or $offset -lt 0 -or $offset -gt 120) {
            throw "Process does not match the start of $($job.Name)"
        }
        $timeout = ($deadline - [DateTimeOffset]::UtcNow).TotalMilliseconds
        if ($timeout -le 0 -or !$proc.WaitForExit([int]$timeout)) { throw "Time limit exceeded" }
        if ($null -ne $proc.ExitCode -and $proc.ExitCode -ne 0) { throw "Test failed: $($job.Name)" }
    }
    $reports += (& "$PSScriptRoot/Measure-Stability.ps1" -Log $log | ConvertFrom-Json)
}
# Validate both logs before creating either CSV. Summaries omit paths, timestamps and PIDs.
foreach ($job in $jobs) {
    $csv = Join-Path $root "$($job.Name)-stability.csv"
    & "$PSScriptRoot/Measure-Stability.ps1" -Log (Join-Path $root $job.Path) -Csv $csv | Out-Null
}
$reports | ConvertTo-Json -Depth 5 | Out-File -LiteralPath (Join-Path $root 'soak-summary.txt') -NoClobber -Encoding utf8
$lines = @('# 两小时合成负载实测', '', '时长、连续性和跟踪检查通过。请结合分段中位数及原始统计复核内存趋势。', '',
    '| 循环 | 秒数 | 帧数 | 平均 Hz | 各半小时私有内存中位数 MiB | 末十次与首十次中位数差 MiB |',
    '| --- | ---: | ---: | ---: | --- | ---: |')
foreach ($r in $reports) {
    $label = if ($r.Desktop) { '桌面' } else { '跟踪' }
    $lines += "| $label | $([Math]::Round($r.Seconds,2)) | $($r.Frames) | $([Math]::Round($r.Rate,2)) | $($r.HalfHourMediansMiB -join ' / ') | $($r.MedianChangeMiB) |"
}
$lines | Out-File -LiteralPath (Join-Path $root 'report.md') -NoClobber -Encoding utf8
$lines
