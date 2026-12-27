@standards/general/AGENTS.md
@standards/csharp/AGENTS.md
@standards/godot/AGENTS.md

# Terrain

Only what is specific to this repo; everything else is the shared standard above. What the terrain does and how to use
it is in `README.md`; the design, every tuned value and the reasoning behind it are in `DESIGN.md`. Read its section
for the area you touch (generator, layout graphs, foliage, lighting and shadows, performance budget) before changing it.

## Layers (fixed; ask before changing)

| Folder | What | Ships? |
|---|---|---|
| `src/features/Terrain/` | **The terrain**, a drop-in folder: the `Terrain` node, `Core/` (level records, JSON, generator, foliage placement, ground maps, shadow bake: no Godot types) and `surface/` (ground and foliage drawing, shaders). No UI, camera or command line. | yes |
| `src/features/Ocean/` | The FFT ocean, **vendored** from `godot_tech/ocean` (`vendor.json`, read-only here: change it there and re-vendor). | yes |
| `src/features/Sky/` | The volumetric sky, **vendored** from `godot_tech/sky` (`vendor.json`, read-only here: change it there and re-vendor). Only the demo uses it; the terrain does not depend on it. | yes |
| `src/features/WorldMap/` | A world map on a level's layout graph: markers, a traveller, what opens when. `Core/` is pure. Uses the terrain; the terrain doesn't know it. | yes |
| `src/features/Demo/` | The showcase: orbit camera, options panel, the level's cameras, `--shot`/`--shots`/`--perf`. Main scene `main.tscn`. | yes |
| `src/dev/` | Layout editor, stage capture, perf probe, texture packer, Terrain3D comparison. Nothing outside it references it. | no |
| `data/`, `assets/` | Levels, layouts, palettes, lighting, foliage sets and meshes; models and textures. Content is data. | yes |
| `tests/Terrain.Tests/` | The TUnit project and `GuardTests`; the tests sit beside the code they test as `*Tests.cs`. | no |
| `tools/` | `check.ps1`, `perf_check.ps1` (board timings), `blender/` generators. | no |

- **`src/features/Terrain/` is vendored by `mushrook-3d`** at the same path, with `src/features/Ocean/`, `data/`, parts
  of `assets/` and `addons/debug_menu/`. Its public API (the `Terrain` node, README "Where things are") and the paths
  a consumer loads (`res://src/features/Terrain/...`, `res://data/...`) are a contract: a change to them is written
  down in the commit message and the README so the consumer can follow.
- The terrain holds **no gameplay state** (cards, resources, occupancy, saves): it generates and draws the world from a
  `LevelDefinition`, answers queries (heights, cells, zones) and offers edits a game calls. A game keeps its own state.
- `Core/` is pure C# (`System.Numerics`, `System.Text.Json`): it compiles into the game and is linked into the tests.
  Same seed, same level: generation is deterministic, and the tests hold it to that.
- Metres everywhere; sea level is y = 0. Levels are authored; the seed fills in detail, never the rules.
- `dotnet build -p:Ship=true` strips `src/dev/` and the Terrain3D C# bindings; rebuild normally before the next dev run.

## Look and performance

- Change one visual thing at a time and compare same-view captures (`--shots`) before and after.
- The board camera (view `board`) has a budget: `tools/perf_check.ps1` (GPU + CPU render time, 1.4 ms). Every added
  cost is measured at the board views of `ember_crescent`, `hollow` and `harbour_village` (DESIGN.md "Performance
  budget"); a change that is not about the look must leave the captures and timings unchanged.

## Running it

```powershell
tools/check.ps1                                                    # fix, build, tests, report (-Strict before main)
<godot> --headless --path . --import                               # once per fresh checkout, and after a .glsl change
<godot> --path . -- --level res://data/levels/hollow.json --shots "$PWD/.scratch/shots"   # every view, then quit
<godot> --path . --resolution 1920x1080 -- --level res://data/levels/ember_crescent.json --perf
tools/perf_check.ps1                                               # every level's board camera against the budget
```

`<godot>` is the path in `local.settings.json`. All flags are in the README. Deviations from the godot layer: the
terrain is a tech piece with no save or session, so there is no `--fresh`/`--slot`; `--shots` and `--perf` over a
level's views are this repo's agent checks, and `--world realm --tour dir` plays the world map (about 2 min, run it by hand
after a change to it: `standards.json` lists no tours). **No
analytics keys** (general §4): the terrain has no commands or events. Generating a level is a node call
(`Terrain.Apply`, `Reroll`, `SetPalette`, `SetLighting`) that a game makes from its own command, and the game logs that
command with its key; so there is no `src/shared/Analytics/keys.txt` here. A local, gitignored `override.cfg`
(Godot's per-machine override of the project settings) decides which monitor the window opens on.
