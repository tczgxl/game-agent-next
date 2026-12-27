[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Log,
    [string]$Csv
)
$ErrorActionPreference='Stop'
$rows = @(Get-Content -LiteralPath $Log -Encoding utf8 | ForEach-Object { ConvertFrom-Json $_ })
if ($rows.Count -lt 3) { throw "Not enough samples" }
if (@($rows.pid | Sort-Object -Unique).Count -ne 1 -or $rows[0].pid -le 0) { throw "Expected one session per log" }
$last = $rows[-1]
$desktop = $null -ne $last.tracked
$terminal = if ($desktop) { 'done' } else { 'end' }
if ($last.elapsed -lt 7200 -or $last.status -cne $terminal) { throw "Still running or incomplete" }
if ($desktop) {
    $cpu = 'cpu'
    $cols = @('elapsed','cycles','frames','tracked','fps','privateMiB','workingMiB','managedMiB','HandleCount','cpu')
} else {
    $cpu = 'cpuSeconds'
    $cols = @('elapsed','frames','fps','visible','hits','interrupted','cleared','stale','relocks','maxPushMs','maxClearMs','maxGapToClearMs','privateMiB','workingSetMiB','managedMiB','cpuSeconds')
}
# A long suspension or missing minute must not be counted as continuous runtime.
$prior = $null
$largestGap = 0.0
$minRate = 15.0
for ($i=0; $i -lt $rows.Count; $i++) {
    $row = $rows[$i]
    $expected = if ($i -eq $rows.Count-1) { $terminal } elseif ($i -eq 0 -and !$desktop) { 'start' } else { 'sample' }
    if ($row.status -cne $expected -or $row.pid -ne $last.pid -or $row.privateMiB -le 0 -or
        $null -eq $row.$cpu -or $null -eq $row.frames -or $null -eq $row.elapsed -or !$row.utc) { throw "Bad sample $i" }
    if (!$prior) {
        if ($row.elapsed -gt 10 -or $row.elapsed -lt 0) { throw "Missing initial sample" }
    } else {
        $gap = $row.elapsed - $prior.elapsed
        $wall = ([datetimeoffset]$row.utc - [datetimeoffset]$prior.utc).TotalSeconds
        $largestGap = [Math]::Max($largestGap, [double]$gap)
        if ($gap -lt 0 -or $gap -gt 75 -or [Math]::Abs($gap - $wall) -gt 5 -or
            $row.frames -lt $prior.frames -or $row.$cpu -lt $prior.$cpu) { throw "Interrupted at sample $i" }
        if ($gap -ge 5) {
            $rate = ($row.frames - $prior.frames) / $gap
            if ($rate -lt 12 -or $row.$cpu -eq $prior.$cpu) { throw "Insufficient activity at sample $i" }
            $minRate = [Math]::Min($minRate, [double]$rate)
        }
    }
    $prior = $row
}
if ($last.frames / $last.elapsed -lt 14.25) { throw "Less than 95% of target frame rate" }
if ($desktop) {
    if ($last.cycles -lt 230 -or $last.tracked -lt 0.85*$last.frames) { throw "Too few desktop cycles or tracks" }
} elseif ($last.visible -le 0 -or $last.hits -lt 0.85*$last.visible -or $last.interrupted -le 0 -or
    $last.cleared -ne $last.interrupted -or $last.rejected -ne 0 -or $last.stale -ne 0 -or
    $last.relocks -ne 0 -or $last.maxClearMs -gt 300) { throw "Tracking check failed" }
$samples = @($rows | Where-Object { $_.elapsed -ge 60 -and $_.status -eq 'sample' })
function Measure-WindowMedian {
    param([object[]]$Window,[string]$Field)
    $sorted = @($Window | ForEach-Object { [double]($_.$Field) } | Sort-Object)
    $a = [int][Math]::Floor(($sorted.Count-1)/2.0)
    $b = [int][Math]::Floor($sorted.Count/2.0)
    return [Math]::Round(($sorted[$a] + $sorted[$b])/2,2)
}
$firstTen = @($samples | Select-Object -First 10)
$lastTen = @($samples | Select-Object -Last 10)
$memory = $samples | Measure-Object -Property privateMiB -Minimum -Maximum
$start = Measure-WindowMedian $firstTen 'privateMiB'
$finish = Measure-WindowMedian $lastTen 'privateMiB'
$quarters = @(for ($i=0; $i -lt 4; $i++) {
    $halfHour = @($samples | Where-Object { $_.elapsed -ge 1800*$i+30 -and $_.elapsed -lt 1800*($i+1)+30 })
    if ($halfHour.Count -eq 0) { throw "Empty sample interval" }
    Measure-WindowMedian $halfHour 'privateMiB'
})
if ($Csv) {
    $rows | Select-Object -Property $cols | Export-Csv -LiteralPath $Csv -Encoding utf8 -NoTypeInformation -NoClobber
}
[pscustomobject]@{
    Desktop=$desktop; Seconds=$last.elapsed; Samples=$rows.Count; Frames=$last.frames
    Rate=$last.fps; MinMiB=$memory.Minimum; MaxMiB=$memory.Maximum
    MaxSampleGapSeconds=[Math]::Round($largestGap,3); MinimumIntervalFps=[Math]::Round($minRate,3)
    HalfHourMediansMiB=$quarters
    FirstTenMedianMiB=$start; LastTenMedianMiB=$finish; MedianChangeMiB=[Math]::Round($finish-$start,2)
    Final=$last | Select-Object -Property $cols
} | ConvertTo-Json -Depth 3
