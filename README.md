# Tech_terrain

Level terrain for Mushrook: JSON level → seeded generator (plain C#) → our own chunked ground mesh and foliage instancing. See [DESIGN.md](DESIGN.md) for the design and the reasoning behind it.

## Where things are

All hand-written code is under `src/` (`features/`, `dev/`); `AGENTS.md` has the layer table and the rules. The code
follows the shared standard vendored in `standards/` (`tools/check.ps1` fixes, builds, tests and reports; `-Strict`
before main).

- `src/features/Terrain/Core/` – no Godot types: level records + JSON, generator stages (climate, regions and erosion included), biome choice, ground maps, foliage placement, the decor shadow bake, review images. Its tests sit beside the code as `*Tests.cs` (run by `tests/Terrain.Tests`, kept out of the game build).
- `src/features/Terrain/Terrain.cs` – the `Terrain` node: `Apply(level)`, `LoadLevel(path)`, `Reroll(seed)`, `SetPalette(id)`, `SetLighting(id)`, `RebakeShadows(area)`, `CellAt`, `CellCentre`, `ShowGrid`, `ShapeOnly` (the bare land under a plain grid), `VersionScale`. The lighting preset, sky and decor shadow bake are in `Terrain.Lighting.cs` (same node). Point its `Sun` and `Environment` at the scene's light and environment and the level's lighting preset drives them.
- `src/features/Terrain/surface/` – ground renderer and shader, ground textures, foliage instancer, foliage meshes and shaders (`grass.gdshader` for generated blades, `foliage.gdshader` and `foliage_cutout.gdshader` for pack models, all on `foliage_common.gdshaderinc`; `ground.gdshader` and `ground_flat.gdshader`; `terrain_shadow.gdshaderinc` is the baked shadow lookup), zone grid decals, placed buildings.
- `data/` – levels, layouts, palettes, lighting presets, ground texture set, foliage meshes and sets (biomes). Everything a level is made of.
- `assets/` – ground textures, Mushrook's shelter, the nature pack, generated trees (`assets/trees/`).
- `src/features/Ocean/` – the FFT ocean, a copy of the renderer folder from [Tech_ocean](https://github.com/alozionn/ocean-renderer-godot-csharp) at the commit in `vendor.json` (`./vendor.ps1 ocean` updates it; `src/features/Ocean/VENDOR.txt` records it). Don't edit it here; ocean changes belong in that repo. The demo hands it the terrain heights as its sea floor, so the waves calm, surf runs and the shallows tint around the island.
- **Water that comes with a model**: a mesh whose only material is named `Water_*` (the stream of `painted_sample`) is not dressed by the terrain, which doesn't know the ocean. A consumer swaps it for an `Ocean.InlandWater` with a look of `data/water` after `Generated`, as `DemoRoot.Water.cs` does; until then it shows its plain grey import material.
- `src/features/Demo/` – orbit camera demo: R reroll, P palette, L lighting, G grid, RMB orbit, MMB pan, wheel zoom, F3 cycles the FPS readout. `main.tscn` is the harbour village; `islet.tscn` is a small island after the concept sketch (house on a raised yard, sea stack in the shallows, pontoon with a boat, a calmer sea in `data/ocean_islet.json`). Placements with `"elevation"` sit at that height (0 = sea level) instead of on the ground, and a placement's `"water"` list (circles, boxes, hulls in model units) tells the demo where the model meets the water: they become the ocean's water bodies, so the rock, the pontoon piles and the boat get waterline foam and a calm lee like the island does, and a placement with a `hull` rides the swell (the ocean's own `Ocean.Floater`: heave, pitch and roll fitted to `SampleWater` over the hull's footprint); a layout's `"shelf"` sets how far out the sea bed drops to open-sea depth.
- `src/features/Terrain/grass/` – the grass field: blades placed on the GPU (`GrassField`, `grass_place.glsl`, `grass_field.gdshader`) wherever a palette with a `grass` block shows grassy ground, in drifts if it sets `clusters`. `Terrain.SetGrass(cells, amount)` clears or regrows it at runtime, e.g. under a building a game places. `Terrain.FoliageMesh(id)` hands a game the same swaying, coloured mesh the island uses, for trees it owns. A palette without the block keeps the foliage sets' grass clumps.
- `src/dev/` – the layout editor (`layout_editor.tscn`, `src/dev/editor/`), headless stage capture, renderer perf probe, Terrain3D comparison bridge. Not in Ship builds.
- `src/features/Demo/painted_sample.tscn` opens a small land painted in Blender, with nothing over it (H brings the panel back, 1, 2 and 3 are its cameras, right drag orbits, G shows the building cells). It draws at 1.25 times the size a side and shrinks it (`Supersampling`, `--supersampling x`), which costs about 40% more than drawing it plainly.
- `tools/` – `check.ps1`, `perf_check.ps1` (board timings) and the Blender generators for trees, rocks and the pontoon (`tools/blender/`).

## Running

`godot` below is the Godot 4.8 .NET executable, e.g. `D:/Programming/GameDev/engines/Godot_v4.8-stable_mono_win64/Godot_v4.8-stable_mono_win64.exe` (the `_console.exe` next to it prints to the terminal), run from this folder.

```powershell
tools/check.ps1
```

```bash
godot --headless --path . res://src/dev/stage_capture.tscn -- --out C:/temp/terrain --seed 77
```

Writes height, bands, zones, temperature, moisture and biome images, and prints how many regions each biome got. For a layout with a graph it also writes the laid-out plan (`_plan.png`: places by role, routes, roads, walls dimmed) and prints where each place landed.

```bash
godot --path . -- --level res://data/levels/coast_road.json
```

The layout graph prototype: a zone laid out anew for every seed (R rerolls), with a landing, a camp board, a loop to the exit, side roads and pockets. See DESIGN.md, "Layout graphs".

```bash
godot --path . res://src/dev/layout_editor.tscn -- --level res://data/levels/coast_road.json
```

The layout editor: the layout graph over the ground the seed makes of it. Drag places, rims and set pieces, right-click to add, Ctrl+click to connect, edit fields in the inspector, flip seeds ([ ], Seeds… for twelve at once), Tab for 3D, Ctrl+S to save. See DESIGN.md, "Layout editor".

```bash
godot --path . -- --shot C:/temp/shot.png --view 94,98,30,38,30
```

Demo flags: `--shot out.png` (settles 3 s, averages frame time over 3 s, saves, quits), `--view x,z,yaw,pitch,distance`, `--level path`, `--palette id`, `--lighting id`, `--nogrid`, `--nofoliage` (to review the ground paint), `--shape` (the bare land under a plain grid, 1 m lines and a stronger one every 10 m; B in the demo), `--nossao`, `--noshadow`, `--nofog`, `--nodebugmenu`, `--water look` (a file of `data/water`: `storybook`, `storybook_day`, `painted`, `painted_dusk`), `--sea-style natural|painted`, `--reflections 0..4` (every water).

```bash
godot --path . res://src/dev/perf_probe.tscn -- --mode ground_foliage --view 94,98,30,38,30 --splits 2 --shadowdist 250
```

Probe modes: `none`, `flat`, `ground`, `ground_foliage`, `t3d`, `t3d_lite`, `t3d_foliage`. GPU time only; no SSAO, decals or UI. `ground_foliage` prints instance counts per mesh; `--skip mesh,mesh` leaves meshes out to see what each costs; `--textures flat` uses the procedural colour set instead of the photo textures; `--shot path.png` saves the frame.

## What it does

- Generator: island shape (round, or square with rounded corners: `"shape": "square", "corner"`), stamps, detail, relief (slope-damped hills and ridges), erosion (runevision-style filter: gullies, crests and a ridge map), playable zones (rounded corners, wandering blend edges) with height windows, bands, climate (temperature and moisture), Voronoi regions, a biome per region, rule checks (zone windows, touches-sea, zones and placements on the map). Optional layout graphs (prototype): authored places, paths, loops and pockets laid out per seed into open floors, wooded walls, roads, boards, pinned biomes and set pieces.
- Biomes: regional foliage sets (meadow, forest, pinewood, heath) chosen per region by climate, interleaving across borders; each tints its ground and lays patches of its own texture (dirt, leaf litter, dry grass). A global set (rocks, stones) grows everywhere.
- Ground: own renderer, up to 8 height-blended textures per palette, cliffs by slope and erosion crests (projected from all three axes on steep ground), scree in erosion creases, tints, macro variation, grass cover colour that fades in with distance. About 0.30 ms GPU at 1080p over an empty sky (Terrain3D was 0.53–0.73 ms).
- Foliage: generated blade grass in two layers (tall grass that holds to about 200 m, short grass that comes in as the camera gets close), flower beds, pack models with wind. Thinning keeps a share of instances far out and grows the survivors so coverage holds; thinning is measured shorter when looking down. Grass thins toward the board along a wandering edge but keeps its size, so the board and its surroundings read as one field.
- Field (`src/features/Terrain/surface/field.gdshaderinc`, shared by every grass shader, foliage wind and the ground): gusts that roll across a field as fronts and swell and die (plants and trees spring back between them), dry patches that turn grass toward straw, tall and short patches. The ground's cover colour follows the same patches and gusts with a fine streaky grain, so where blades stop the field carries on as a carpet that still moves. Tuned by shader uniforms (`field_dry`, `field_tall`, `gust_scale`, `wind_speed`); the patches and gust noise are two small textures the terrain node bakes per level (`FieldMaps.cs`), so a blade pays three texture reads.
- Lighting: presets per level (`default` procedural sky, `golden` and `pastel` CC0 sky panoramas turned to match the sun) on an ACES environment with sky reflections and aerial fog. Trees and bushes cast a shadow baked into the ground from a few canopy lobes each, dappled, softer the higher the canopy (about 80 ms per bake, 0.5 s for a low sun), instead of flickering realtime leaf shadows; grass and ground cover sit in it. Hills shadow the ground through the same bake (the sun ray followed over the heightfield), not in realtime: the ground casting realtime shadows shadowed itself in the sun's far cascade, a band that followed the camera. Rocks and buildings still cast realtime shadows. Tree trunks hold still in the wind; leaves sway.
- Board: zone grid decals that follow the playable cells, pre-placed buildings fitted to their footprint. Trees, rocks and grass ease out toward the board along a wandering edge. Mountain rocks keep to the gullies, half buried and leaning with the slope.
- GPU, ground plus foliage: 0.64–0.69 ms at the board and mountain cameras (was 0.75–0.82 ms before baked shadows), 0.94 ms looking over meadow and forest. Trees are most of it (about 0.4 ms of leaf cards); grass is cheap. Full demo frame about 1.2 ms at the board camera.

## Sky and clouds

The demo's sky is the volumetric one from `godot_tech/sky` (https://github.com/alozionn/godot-sky-tech), vendored into `src/features/Sky/` for the demo only: the terrain does not depend on it, and a game can use either without the other. Its presets, cloud styles, API and how it works are in that repo's README and guide.

```
& "<godot>" --path . -- --sky sunset
& "<godot>" --path . -- --sky clear_day --fly 0,6500,0,70,-8
& "<godot>" --path . -- --sky night --clouds painted
```

`<godot>` is the Godot executable from `local.settings.json`.

**A level's own sky.** A lighting preset names one with `"sky": { "volumetric": "id", "cloudStyle": "id" }`: `data/skies/<id>.json` is a sky preset like the sky's own, `cloudStyle` one of the sky's cloud styles. The preset still lights the level, so a new sky never changes the ground's colours; a sky with a `sunYaw` and `sunElevation` has a sun of its own that lights only the clouds (a sunset behind a moonlit scene). The `LevelSky` node (`src/features/LevelSky/`) hands sky and cloud map to the scene's `Skyscape` on the terrain's `Lit` event, and gives the scene's sky back on a level without one. After changing the sky's settings yourself, call `PickSun()`; with several terrains, set `LevelSky.Terrain` to the one on show. A game that vendors both copies it: put it in the scene after both and point `Terrain` and `Sky` at the two nodes. `painted_sample` uses it.

**Placing clouds (cloud maps).** A level can name a painted cloud map with `"cloudMap": "id"`: its own layer, kept apart from the ground layout, that the terrain ignores and `LevelSky` hands to the sky. The map is `data/cloudmaps/<id>.json` plus an image beside it; the sky's README says what the colours mean. One map can cover many levels (an island chain on one 60 km map, each level naming it) or each level its own. Clouds you see from the board are 5 to 30 km out, so a map is tens of kilometres across even for a 200 m level; at 1024 pixels over 40 km a pixel is 39 m. `harbour_village` ships an example.

- **Flags.**
  - `--sky id` picks a preset; `--sky off` hides the volumetric sky and shows the plain one of the lighting preset.
  - `--clouds id` picks a cloud style.
  - `--cloudmap id` lays a painted cloud map over the world in place of the level's; `--cloudmap off` shows none.
  - `--fly x,y,z,yaw,pitch` starts in the fly camera at that position. y is the height in metres.
- **Fly camera.**
  - F toggles it.
  - Hold the right mouse button to look.
  - WASD moves; Q and E go down and up.
  - Shift is ×8.
  - The wheel sets the speed.
- **Options panel.** F1 has a Sky group: on or off, preset, cloud style, cloud map, sun elevation and yaw, coverage, cloud type, storm towers, density, cirrus, cirrocumulus, wind, planet (off by default), time-lapse (sky time ×0–300, to see the clouds move), light shafts, cloud shadows, cloud stretch (along the wind), march steps, the fly toggle and the current height.

Cost at 1080p (sky passes, GPU): about 0.14 ms at the board camera, 1.0–1.2 ms when the view is mostly sky. `--shot` prints each pass's time; `--flicker path.png` measures temporal noise (see `DESIGN.md`). `--pop dir` measures pop-in: it holds the picture still while every distance switch sees the camera a step farther back, at distances along the view, prints how much changes and saves before/after crops of the worst spots (`--poprange near,far`, `--popstep m`, `--popstations n`; use `--sky off`).

## Tree and bush look

Round-crowned trees and bushes read as soft green blobs; pines were fine. Causes and what was done, all in `src/features/Terrain/surface/foliage.gdshaderinc`:

- **Black leaf cards (fixed).** Godot flips the normal on the back of double-sided surfaces; with leaf normals bent outward from the canopy, back-facing cards pointed into the tree and went black. The flip is undone for every surface.
- **Mush up close (fixed).** Bending every leaf normal outward and wrapping the light far evened out the light and dark between cards. Now: half the bend (`leafNormals` 0.35), less wrap (0.4), soft **light bands** (lit, half, shade mixed 60% with the gradient, `bands`), and a **brightness and warmth shift per clump** of leaves (`clump_variation`, clumps of `clump_size` metres), so clusters separate even in flat light.
- **Blobs at distance (fixed).** Cut-out leaves thinned away in the smaller mip levels, so far canopies melted into soft shapes. Alpha is now scaled up by mip level (`mip_alpha`), so distant trees keep a leafy silhouette. Costs about 0.03 ms at the board camera (more leaf pixels survive).
- **Wind (fixed).** Trunks were treated as leaves (the pack cuts out its bark too); wood is now told apart by material name. Trees sway at about half the speed of grass, and leaf flutter is a slow 2–3 Hz drift.
- **Not the cause: draw distance.** Trees draw fully to 450 m with no fade. Longer distances would only help grass and flowers, at real GPU cost.

## Terrain3D (dev only)

Kept for comparisons, not used by the game, left out of Ship builds. Pinned to **v1.1.0-rc1** (MIT) for its generated C# bindings. Only the Windows x64 libraries are committed; for other platforms, copy `addons/terrain_3d/bin/` from the release zip. The release is missing the `Terrain3DAssetResource` wrapper; `src/dev/terrain3d/Terrain3DAssetResource.cs` supplies it. Delete that file when upgrading if the build reports a duplicate type.

## Ground style comparison

The photo-scanned ground textures clash with the stylized foliage up close: twigs and single leaves at real scale under painted or low-poly trees. A palette picks its ground texture set (`"textures"`, a file in `data/ground/`), so the same island can be compared:

- `meadow`: `textures.json`, the ambientCG photo textures.
- `meadow_soft`: `soft.json`, the same textures sampled 4 mip levels down (`mipBias`) with a weaker normal map: their colour variation stays, the photographic detail goes.
- `meadow_flat`: `flat.json`, near-solid colours like a low-poly kit (the main levels' ground until `meadow_brushed`), crisp edges between them (`blendDepth`) except rock and scree, which fade softly into the ground round them (their own `blendDepth`), and stone layers on steep rock (`strata`). Dirt (roads and dirt patches) is a handpainted texture at its painted scale (a 2 m repeat), hex-tiled (`hexTiling`) so the repeat doesn't show.
- `meadow_brushed`: `brushed.json`, Poly Haven scans filtered into brush strokes and pulled to `flat.json`'s colours: grain, cracks and relief in the same palette, so it sits with low-poly models. The main levels use it, with the Kenney foliage. From the board camera each texture hands over to a copy of itself five times larger (`farScale`, over `farBlend` metres), or a 3 m repeat would shrink into one flat colour there.
- `meadow_painted`: `painted.json`, handpainted textures from one pack (grass, stone slabs for rock and, smaller, for scree, sand with rocks under water, dirt for roads and beaches, grass-and-dirt for forest floors, a second grass for heath), each near its painted scale and hex-tiled where it covers wide areas; the seabed turns only 15° (`hexTurn`) so its ripples keep one direction. The pack's own sand (orange dune ripples) read as desert, and hex-tiled as fur, so beaches are its dirt. The pack has no cliff rock, so cliffs are stone slabs. Roads are dirt with the same slabs showing here and there along their sides (the palette's `border`), fading over 3.6 m (`fade`) into grass-and-dirt (`verge`) and then grass, with rubble, rocks and grass tufts along them on `coast_road` (`kenney_roadside`, which the other palettes get too). Stones, verge and clutter keep to the grassy bands (`edgeBands`), so a road down to the beach just runs out onto the sand. About 0.09 ms more ground GPU than `meadow_flat` (0.44 vs 0.35 ms at the overview camera).

```bash
godot --path . -- --palette meadow_soft
```

P cycles the palettes in the demo.

### Ground textures

`src/dev/pack_texture.tscn` packs a scan's colour, height, normal and roughness maps into the two images a set names. The brushed set is described by `tools/ground_recipes.json` (source, brush radius, target colour, contrast, how much of the scan's own hues to keep). To remake it, download each source's 1k JPGs from `https://polyhaven.com/a/<source>` as `<source>_color.jpg`, `_height.jpg`, `_normal.jpg` (OpenGL) and `_rough.jpg` into one folder, then:

```bash
godot --headless --path . res://src/dev/pack_texture.tscn -- --recipes tools/ground_recipes.json --sources C:/temp/scans
```

One texture without a recipe: `--color c.jpg --height h.jpg --normal n.jpg --roughness r.jpg [--paint 6] --out res://assets/textures/ground/name`.

The painted lawn (`strokes_grass`) has no source picture: `src/dev/GrassStrokes.cs` draws it stroke by stroke. To remake it, then import:

```bash
godot --headless --path . res://src/dev/pack_texture.tscn -- --strokes res://assets/textures/ground/strokes_grass
```

## Forest level and world map

```bash
godot --path . -- --level res://data/levels/deepwood.json
godot --path . -- --world realm
godot --path . --resolution 1920x1080 -- --world realm --tour C:/temp/tour
```

- **`deepwood`**: a forest level instead of an island: wood to every edge, a brook, wooded hills beyond the map.
- **`--world realm`**: a world map drawn on a level (`data/worlds/realm.json` on `data/levels/realm.json`). Walk anywhere with WASD, the arrows, a stick or a click; stand at a place and press Enter (or click it) to go into its level; clearing it opens others. `--tour dir` plays it to the end through real input, saves a frame of every stop and exits 1 if a step fails.
- **Land without a coast** (`"surround"` in a layout), **rivers** (`"rivers"`, with a bridge where a road crosses): DESIGN.md, "Rivers and the land beyond".
- **A level's sea**: `"ocean": "calm"` in a level names `data/ocean_calm.json`; empty keeps the scene's. Read by the demo only; a level with no ground below 0 hides the ocean.
- **In a game**: add a `WorldMap` node (`src/features/WorldMap/`) at the origin of a `Terrain` of its own, call `Open(definition, progress)`, load the level on `Entered` into the other `Terrain`, and `Open` again on the way back. `WorldProgress` (where you stand, what is cleared) belongs in the game's save. `Figure` swaps the plain game piece for a model. `Terrain.Suspend()` and `Resume()` put a generated level away and bring it back at once, so the map doesn't load twice.

## Third-party assets

- `assets/nature/`: Quaternius Stylized Nature MegaKit, free Standard version, CC0 (`assets/nature/LICENSE.txt`). 36 of its 68 models are used so far.
- `assets/textures/ground/`: ambientCG Ground037, Rock023, Ground103, ScatteredLeaves009 and Ground109, CC0 (packed with `src/dev/pack_texture.tscn`); `strokes_grass` is our own, drawn by `src/dev/GrassStrokes.cs`; the `brushed_*` textures are Poly Haven scans (https://polyhaven.com), CC0, listed in `asset_licenses.txt`; the `handpainted_*` textures (dirt, grass 01 and 02, grass and dirt, sand, sand and rocks, stones 02) are from a "Stylized Grass and Dirt" pack, resized to 512² (source and licence not recorded yet).
- `assets/skies/`: Poly Haven "evening road 01" (CC0) and Screaming Brain Studios "Cloudy Skyboxes" 07 and 03 (CC0), copied from Tech_ocean; see `assets/skies/README.md`.
- `assets/buildings/`: Mushrook's shelter model.
- `assets/trees/`: generated by `tools/blender/make_tree.py` (Blender 5.2, headless): `blender -b --factory-startup --python tools/blender/make_tree.py -- --out assets/trees/round_tree_1.gltf --seed 1`.
- `assets/trees/painted_tree.glb`: the painted tree, by `tools/blender/make_painted_tree.py` (Blender 5.2, headless): `blender -b --factory-startup --python tools/blender/make_painted_tree.py -- --light day --out assets/trees`. Cut-out sprays of small leaves over the crown's masses, light and dark per vertex, bark painted into a texture. Shown in the level `painted_trees`; an experiment, no other level uses it.
- `assets/painted_sample/`, `data/layouts/painted_sample.json` and `.land`: a small land modelled and painted in Blender and exported as it is by `blender -b --factory-startup --python tools/blender/painted_sample.py -- --out .scratch/target --export .`. Import once afterwards. `tools/blender/game_level.py` does the export and serves any scene built with `painted.py`; a game keeps its own levels and their scripts in its own repo.
- `assets/props/pontoon.glb`: generated by `tools/blender/make_pontoon.py` (same way, `--out assets/props/pontoon.glb --length 12`); `assets/props/sea_stack.glb` by `tools/blender/make_rock.py` (`--out assets/props/sea_stack.glb --height 14 --seed 3`).
- `assets/kenney_nature/`: Nature Kit by Kenney (https://www.kenney.nl), CC0 (`assets/kenney_nature/LICENSE.txt`), 45 of its models, used by the `kenney_*` foliage sets, which both levels use. Their flat material colours are remapped by the `kenney` colour scheme in `data/foliage/meshes.json`.
- `assets/boats/`: Pirate Kit 2.1 by Kenney (https://www.kenney.nl), CC0, copied from the ocean repo's demo.
- `src/features/Ocean/`: our own FFT ocean (copied from Tech_ocean, see `vendor.json`); its foam textures are credited in `src/features/Ocean/assets/README.md`.
- `addons/debug_menu/`: Godot Debug Menu by Hugo Locurcio and contributors, MIT.
- `addons/terrain_3d/`: Terrain3D, MIT (dev only).

## Moving to the src/ layout (for consumers such as mushrook-3d)

The repo moved onto the shared standard (December 2026). What a consumer that copies the terrain has to change:

- Folders: `terrain/` is now `src/features/Terrain/` (`core/` became `Core/`; `surface/` is unchanged), `ocean/` is
  now `src/features/Ocean/`. Copy those two folders to the same paths; `data/`, `assets/` and `addons/debug_menu/` did
  not move.
- Resource paths: `res://terrain/...` is `res://src/features/Terrain/...` (e.g. `Terrain.cs`, `sky_painted.gdshader`)
  and `res://ocean/ocean.tscn` is `res://src/features/Ocean/ocean.tscn`. The `.uid` files moved with their scripts, so
  uid references stay valid; the paths in `.tscn` files still need the new folder.
- Namespaces: everything is in one namespace, `Terrain` (it was `Terrain`, `Terrain.Core.*`, `Terrain.Surface`,
  `Terrain.Demo`, `Terrain.Dev`). Replace `using Terrain.Core.Foliage;`, `using Terrain.Core.Level;` and the like with
  `using Terrain;`. `Terrain.Terrain` is still the node's full name. The ocean is `Ocean` (it was `Ocean.Core.*`).
- Tests now sit beside the code: `src/features/Terrain/Core/**/*Tests.cs` (and the ocean's under
  `src/features/Ocean/`). They are not part of the game; a consumer's game csproj leaves them out (the standard's
  `Godot.props` removes `src/**/*Tests.cs`, or add `<Compile Remove="src/**/*Tests.cs" />`).
- API: `FoliageMeshes.VersionScale` (a static) is gone; set `Terrain.VersionScale` on the node instead (meshes rebuild
  on the next level load). `Terrain.ReloadFoliageMeshes()` is gone (setting `VersionScale` does it).
  Inside the folder (internal types), `FoliageInstancer.LoadMeshes(set)` is `LoadMeshes(set, versionScale)` and
  `FoliageMeshes.Lods`/`Windows` take an optional `versionScale` (default 1). The rest of the public API is unchanged.
- New files in the copied folder: `Terrain.Lighting.cs`, `FoliageMeshes.Versions.cs`, `FoliageMeshes.Procedural.cs`,
  `GraphPlanner.Pockets.cs` (partials of the same classes).
- Shader globals: `project.godot` needs every entry of this repo's `[shader_globals]` (new since the old layout:
  `field_map`, `field_map_rect`, `field_gust_map`, `wind_direction`, `wind_speed`, `gust_scale`, `field_dry`,
  `field_tall`). Without them the grass and ground shaders don't compile.
- Sky: `src/features/Sky/` is vendored here for the demo only. A consumer that wants it vendors it from
  `godot-sky-tech` itself and adds a `Skyscape` node; `cloudMap` in a level and `volumetric` in a lighting preset do nothing
  without the `LevelSky` node.

## Export notes

JSON under `data/` must be in the export filter (`*.json`).

## Composed levels

Two levels authored as drawn (layout graph `"orient": "fixed"`, no jitter), with hero pieces placed by hand and everything else grown round them, in the colours of the Quaternius pack's own preview shots:

- `hollow` (Foxglove Hollow): a wooded valley seen from inside, a trail winding up to a glade with a flame tree at its far end, a ring of mossy stones under pines. Daylight under a painted sky.
- `ember_crescent` (Ember Crescent): a crescent island round a lagoon (a `cove` stamp bitten out of a round island), in autumn, at sunset, with a jetty, a boat and sea stacks in the lagoon's mouth.

```bash
godot --path . -- --level res://data/levels/hollow.json
```

```bash
godot --path . -- --level res://data/levels/ember_crescent.json
```

Keys 1-9 jump to the level's cameras (`"views"` in the level file: x, z, yaw, pitch, distance, lift; read by the demo only), H hides the text. WASD moves the focus. `--shots dir` saves a frame of every view and quits; `--view id` starts at one. `--perf` prints the GPU and CPU render time at every view (and the instance count per foliage mesh) and quits; `--skip a,b` leaves out foliage meshes whose id starts with one of these, to see what each costs. `--clumps` draws the foliage sets' grass clumps instead of the grass field, to compare the two. F1 opens the options panel (`src/features/Demo/DemoRoot.Options.cs`, on the parameter panel copied from the ocean demo into `src/features/Demo/ui/`): level, camera, grass (blades or clumps), palette, lighting, zone grid, new seed, wind speed and direction, gust length, dry and tall patches, SSAO, shadows, fog, water (look of rivers and lakes, style of the sea, reflections), live FPS, GPU and CPU render time and draw calls, and distance switches to compare in motion (tree switch distance up to full detail, shadow cascades 1/2/4, shadow range). Each row shows its current state. Shot and perf runs ignore input on the window. Dev options: `--treescale x` scales the trees' switch distances, and a shot prints how many blades of grass are drawn.

The view named `board` is the game camera, the one the frame budget is for. `tools/perf_check.ps1 [-budget 1.4] [-extra "--clumps"]` runs every level in `data/levels`, prints the cost of each view and fails when a board camera (or, for a level without views, the starting camera) takes more than the budget in GPU + CPU render time (`--perf --budget ms` in the demo). 1.4 ms is about 700 fps at 1080p.

Species `"canopy"` (trees: metres of ground the canopy hides from above) and `"underCanopy"` (share kept under canopies placed before it) drop undergrowth and thin grass inside woods, where a board camera cannot see them.

What they added to the tech:

- Level `"instances"`: foliage meshes placed by hand (position, scale, yaw, tilt, sink, footprint), added before the species, so they draw, sway and cast baked shadows like scattered foliage and the species keep clear of them.
- Lighting `"grade"` (glow, saturation, contrast, exposure), `"sky": { "ground" }` (the light bounced up from the ground; without it shade goes blue) and `"sky": { "clouds" }`, a painted sky (`src/features/Terrain/surface/sky_painted.gdshader`: flat-shaded cumulus and wisps over the gradient).
- Foliage sets `woods_green`, `woods_ember` (the wood on a graph's walls), `trail_dressing` (stepping stones, pebbles, flowers along roads; beach clutter), `hollow_meadow` (fits any climate), `hollow_pines` and `hollow_autumn` (fit none: they grow only where a place pins them); palettes `glade` and `ember`; lighting `hollow_day` and `ember_dusk`; recoloured pack trees (`lush_*`, `ember_*`, `gold_*`, `flame_*`) in `meshes.json`.
- Foliage mesh `"lightBeyond"`: distance versions for leaf-card models. Past `lightBeyond` metres a tree loses leaf cards one by one, those left growing to cover for them; from 2.2 times that distance it turns into pictures of itself, taken as the level loads (`FoliageImpostor`), so any model works. That adds about 0.1 s of loading and 2 to 44 MB of textures a model; set `rendering/textures/vram_compression/compress_with_gpu=false` in your project, as here, or loading takes twice that. All of it is gradual and per instance, measured shorter when looking down (`VersionTopDown` 0.7) so an orbit camera tilting up keeps the trees in front detailed. Trees use 45 m, bushes 30, the hand-placed `hero_flame_*` 80; a tree drawn at half size wants about half of that. `solidBeyond` and `farCards` are gone (take them out of your own mesh sets). Lighting `"grade": { "ssao": false }` switches SSAO off for a preset. Cost and what is left: DESIGN.md, "Performance budget".
- `assets/skies/sky_mellow.png` is copied from the local asset folder; its source and licence are not recorded.
