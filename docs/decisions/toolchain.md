# Toolchain

## 2026-12-23: Godot 4.7 → 4.8, .NET 10 → 11

Pins: `Godot.NET.Sdk/4.8.0`, `net11.0`, SDK 11.0.100 (`global.json`, latest feature band), `config/features` 4.8.
Migration guide: https://docs.godotengine.org/en/stable/tutorials/migrating/upgrading_to_godot_4.8.html

- The .NET 11 analyzers brought new findings: null-conditional event unsubscribes (IDE0031). No behaviour change.
- `standards.json` ignores `.claude`: the check was scanning agent worktrees kept there and failing `-Strict`.
- Ocean and sky re-vendored from their own 4.8 commits (`vendor.json`).
- Checked: every view of ember_crescent, hollow and harbour_village matches 4.7, and so do the board timings
  (`tools/perf_check.ps1`; ember_crescent and hollow were over the 1.4 ms budget before and still are).
