param([double]$budget = 1.4, [string]$extra = "", [string]$godot = "D:\Programming\GameDev\engines\Godot_v4.7-stable_mono_win64\Godot_v4.7-stable_mono_win64_console.exe")
# Frame cost of every level at its board camera (the level's view "board"), against a
# budget in ms of GPU + CPU render time at 1080p. 1.4 ms is about 700 fps. Prints each level's views; exits 1 if any
# board camera is over.  tools/perf_check.ps1 [-budget 1.4] [-extra "--gpugrass"]
Set-Location (Split-Path $PSScriptRoot)
$failed = 0
foreach ($level in Get-ChildItem data/levels/*.json) {
  $a = @("--path", ".", "--resolution", "1920x1080", "--", "--level", "res://data/levels/$($level.Name)", "--perf", "--budget", "$budget")
  if ($extra) { $a += $extra.Split(" ", [System.StringSplitOptions]::RemoveEmptyEntries) }
  $out = & $godot @a 2>$null
  if ($LASTEXITCODE -ne 0) { $failed++ }
  $out | Select-String "\[Perf\] \w+ \w+:" | ForEach-Object { $_.Line }
}
if ($failed) { "$failed level(s) over budget"; exit 1 } else { "all board cameras within $budget ms" }
