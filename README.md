# Tech_terrain

Level terrain for Mushrook: JSON level → seeded generator (plain C#) → our own chunked ground mesh and foliage instancing. See [DESIGN.md](DESIGN.md) for the design and the reasoning behind it.

## Where things are

- `terrain/core/` – no Godot types: level records + JSON, generator stages (climate, regions and erosion included), biome choice, ground maps, foliage placement, the decor shadow bake, review images. Tested by `tests/`.
- `terrain/Terrain.cs` – the `Terrain` node: `Apply(level)`, `LoadLevel(path)`, `Reroll(seed)`, `SetPalette(id)`, `SetLighting(id)`, `RebakeShadows(area)`, `CellAt`, `CellCentre`, `ShowGrid`. Point its `Sun` and `Environment` at the scene's light and environment and the level's lighting preset drives them.
- `terrain/surface/` – ground renderer and shader, ground textures, foliage instancer, foliage meshes and shaders (`grass.gdshader` for generated blades, `foliage.gdshader` and `foliage_cutout.gdshader` for pack models, all on `foliage_common.gdshaderinc`; `ground.gdshader` and `ground_flat.gdshader`; `terrain_shadow.gdshaderinc` is the baked shadow lookup), zone grid decals, placed buildings.
- `data/` – levels, layouts, palettes, lighting presets, ground texture set, foliage meshes and sets (biomes). Everything a level is made of.
- `assets/` – ground textures, Mushrook's shelter, the nature pack, generated trees (`assets/trees/`).
- `ocean/` – the FFT ocean, a copy of the `ocean/` folder from [Tech_ocean](https://github.com/alozionn/ocean-renderer-godot-csharp) at the commit in `ocean/VENDOR.txt`. Don't edit it here; ocean changes belong in that repo. The demo hands it the terrain heights as its sea floor, so the waves calm, surf runs and the shallows tint around the island.
- `demo/` – orbit camera demo: R reroll, P palette, L lighting, G grid, RMB orbit, MMB pan, wheel zoom, F3 cycles the FPS readout. `main.tscn` is the harbour village; `islet.tscn` is a small island after the concept sketch (house on a raised yard, sea stack in the shallows, pontoon with a boat, a calmer sea in `data/ocean_islet.json`). Placements with `"elevation"` sit at that height (0 = sea level) instead of on the ground, and a placement's `"water"` list (circles, boxes, hulls in model units) tells the demo where the model meets the water: they become the ocean's water bodies, so the rock, the pontoon piles and the boat get waterline foam and a calm lee like the island does, and a placement with a `hull` rides the swell (the ocean's own `Ocean.Floater`: heave, pitch and roll fitted to `SampleWater` over the hull's footprint); a layout's `"shelf"` sets how far out the sea bed drops to open-sea depth.
- `dev/` – the layout editor (`layout_editor.tscn`, `dev/editor/`), headless stage capture, renderer perf probe, Terrain3D comparison bridge, Blender generators for trees and the pontoon (`dev/blender/`). Not in Ship builds.

## Running

`godot` below is the Godot 4.7 .NET executable, e.g. `D:/Programming/GameDev/engines/Godot_v4.7-stable_mono_win64/Godot_v4.7-stable_mono_win64.exe` (the `_console.exe` next to it prints to the terminal), run from this folder.

```bash
dotnet run --project tests/Terrain.Tests
```

```bash
godot --headless --path . res://dev/stage_capture.tscn -- --out C:/temp/terrain --seed 77
```

Writes height, bands, zones, temperature, moisture and biome images, and prints how many regions each biome got. For a layout with a graph it also writes the laid-out plan (`_plan.png`: places by role, routes, roads, walls dimmed) and prints where each place landed.

```bash
godot --path . -- --level res://data/levels/coast_road.json
```

The layout graph prototype: a zone laid out anew for every seed (R rerolls), with a landing, a camp board, a loop to the exit, side roads and pockets. See DESIGN.md, "Layout graphs".

```bash
godot --path . res://dev/layout_editor.tscn -- --level res://data/levels/coast_road.json
```

The layout editor: the layout graph over the ground the seed makes of it. Drag places, rims and set pieces, right-click to add, Ctrl+click to connect, edit fields in the inspector, flip seeds ([ ], Seeds… for twelve at once), Tab for 3D, Ctrl+S to save. See DESIGN.md, "Layout editor".

```bash
godot --path . -- --shot C:/temp/shot.png --view 94,98,30,38,30
```

Demo flags: `--shot out.png` (settles 3 s, averages frame time over 3 s, saves, quits), `--view x,z,yaw,pitch,distance`, `--level path`, `--palette id`, `--lighting id`, `--nogrid`, `--nofoliage` (to review the ground paint), `--nossao`, `--noshadow`, `--nofog`, `--nodebugmenu`.

```bash
godot --path . res://dev/perf_probe.tscn -- --mode ground_foliage --view 94,98,30,38,30 --splits 2 --shadowdist 250
```

Probe modes: `none`, `flat`, `ground`, `ground_foliage`, `gpu_grass`, `t3d`, `t3d_lite`, `t3d_foliage`. GPU time only; no SSAO, decals or UI. `ground_foliage` prints instance counts per mesh; `--skip mesh,mesh` leaves meshes out to see what each costs; `--textures flat` uses the procedural colour set instead of the photo textures; `--shot path.png` saves the frame.

## What it does

- Generator: island shape (round, or square with rounded corners: `"shape": "square", "corner"`), stamps, detail, erosion (runevision-style filter: gullies, crests and a ridge map), playable zones (rounded corners, wandering blend edges) with height windows, bands, climate (temperature and moisture), Voronoi regions, a biome per region, rule checks (zone windows, touches-sea, zones and placements on the map). Optional layout graphs (prototype): authored places, paths, loops and pockets laid out per seed into open floors, wooded walls, roads, boards, pinned biomes and set pieces.
- Biomes: regional foliage sets (meadow, forest, pinewood, heath) chosen per region by climate, interleaving across borders; each tints its ground and lays patches of its own texture (dirt, leaf litter, dry grass). A global set (rocks, stones) grows everywhere.
- Ground: own renderer, up to 8 height-blended textures per palette, cliffs by slope and erosion crests (projected from all three axes on steep ground), scree in erosion creases, tints, macro variation, grass cover colour that fades in with distance. About 0.30 ms GPU at 1080p over an empty sky (Terrain3D was 0.53–0.73 ms).
- Foliage: generated blade grass in two layers (tall grass that holds to about 200 m, short grass that comes in as the camera gets close), flower beds, pack models with wind. Thinning keeps a share of instances far out and grows the survivors so coverage holds; thinning is measured shorter when looking down. Grass eases out toward the board instead of stopping on its edge.
- Lighting: presets per level (`default` procedural sky, `golden` and `pastel` CC0 sky panoramas turned to match the sun) on an ACES environment with sky reflections and aerial fog. Trees and bushes cast a shadow baked into the ground from a few canopy lobes each, dappled, softer the higher the canopy (about 80 ms per bake, 0.5 s for a low sun), instead of flickering realtime leaf shadows; grass and ground cover sit in it. Tree trunks hold still in the wind; leaves sway.
- Board: zone grid decals that follow the playable cells, pre-placed buildings fitted to their footprint. Trees, rocks and grass ease out toward the board along a wandering edge. Mountain rocks keep to the gullies, half buried and leaning with the slope.
- GPU, ground plus foliage: 0.64–0.69 ms at the board and mountain cameras (was 0.75–0.82 ms before baked shadows), 0.94 ms looking over meadow and forest. Trees are most of it (about 0.4 ms of leaf cards); grass is cheap. Full demo frame about 1.2 ms at the board camera.

## Tree and bush look

Round-crowned trees and bushes read as soft green blobs; pines were fine. Causes and what was done, all in `terrain/surface/foliage.gdshaderinc`:

- **Black leaf cards (fixed).** Godot flips the normal on the back of double-sided surfaces; with leaf normals bent outward from the canopy, back-facing cards pointed into the tree and went black. The flip is undone for every surface.
- **Mush up close (fixed).** Bending every leaf normal outward and wrapping the light far evened out the light and dark between cards. Now: half the bend (`leafNormals` 0.35), less wrap (0.4), soft **light bands** (lit, half, shade mixed 60% with the gradient, `bands`), and a **brightness and warmth shift per clump** of leaves (`clump_variation`, clumps of `clump_size` metres), so clusters separate even in flat light.
- **Blobs at distance (fixed).** Cut-out leaves thinned away in the smaller mip levels, so far canopies melted into soft shapes. Alpha is now scaled up by mip level (`mip_alpha`), so distant trees keep a leafy silhouette. Costs about 0.03 ms at the board camera (more leaf pixels survive).
- **Wind (fixed).** Trunks were treated as leaves (the pack cuts out its bark too); wood is now told apart by material name. Trees sway at about half the speed of grass, and leaf flutter is a slow 2–3 Hz drift.
- **Not the cause: draw distance.** Trees draw fully to 450 m with no fade. Longer distances would only help grass and flowers, at real GPU cost.

## Terrain3D (dev only)

Kept for comparisons, not used by the game, left out of Ship builds. Pinned to **v1.1.0-rc1** (MIT) for its generated C# bindings. Only the Windows x64 libraries are committed; for other platforms, copy `addons/terrain_3d/bin/` from the release zip. The release is missing the `Terrain3DAssetResource` wrapper; `dev/terrain3d/Terrain3DAssetResource.cs` supplies it. Delete that file when upgrading if the build reports a duplicate type.

## Ground style comparison

The photo-scanned ground textures clash with the stylized foliage up close: twigs and single leaves at real scale under painted or low-poly trees. A palette picks its ground texture set (`"textures"`, a file in `data/ground/`), so the same island can be compared:

- `meadow`: `textures.json`, the ambientCG photo textures.
- `meadow_soft`: `soft.json`, the same textures sampled 4 mip levels down (`mipBias`) with a weaker normal map: their colour variation stays, the photographic detail goes.
- `meadow_flat`: `flat.json`, near-solid colours like a low-poly kit, crisp edges between them (`blendDepth`) except rock and scree, which fade softly into the ground round them (their own `blendDepth`), and stone layers on steep rock (`strata`). Dirt (roads and dirt patches) is a handpainted texture at its painted scale (a 2 m repeat), hex-tiled (`hexTiling`) so the repeat doesn't show. The main levels use it, with the Kenney foliage.
- `meadow_painted`: `painted.json`, handpainted textures from one pack (grass, stone slabs for rock and, smaller, for scree, sand with rocks under water, dirt for roads and beaches, grass-and-dirt for forest floors, a second grass for heath), each near its painted scale and hex-tiled where it covers wide areas; the seabed turns only 15° (`hexTurn`) so its ripples keep one direction. The pack's own sand (orange dune ripples) read as desert, and hex-tiled as fur, so beaches are its dirt. The pack has no cliff rock, so cliffs are stone slabs. Roads are dirt with the same slabs showing here and there along their sides (the palette's `border`), fading over 3.6 m (`fade`) into grass-and-dirt (`verge`) and then grass, with rubble, rocks and grass tufts along them on `coast_road` (`kenney_roadside`, which the other palettes get too). Stones, verge and clutter keep to the grassy bands (`edgeBands`), so a road down to the beach just runs out onto the sand. About 0.09 ms more ground GPU than `meadow_flat` (0.44 vs 0.35 ms at the overview camera).

```bash
godot --path . -- --palette meadow_soft
```

P cycles the palettes in the demo.

## Third-party assets

- `assets/nature/`: Quaternius Stylized Nature MegaKit, free Standard version, CC0 (`assets/nature/LICENSE.txt`). 36 of its 68 models are used so far.
- `assets/textures/ground/`: ambientCG Ground037, Rock023, Ground103, ScatteredLeaves009 and Ground109, CC0 (packed with `dev/pack_texture.tscn`); the `handpainted_*` textures (dirt, grass 01 and 02, grass and dirt, sand, sand and rocks, stones 02) are from a "Stylized Grass and Dirt" pack, resized to 512² (source and licence not recorded yet).
- `assets/skies/`: Poly Haven "evening road 01" (CC0) and Screaming Brain Studios "Cloudy Skyboxes" 07 and 03 (CC0), copied from Tech_ocean; see `assets/skies/README.md`.
- `assets/buildings/`: Mushrook's shelter model.
- `assets/trees/`: generated by `dev/blender/make_tree.py` (Blender 5.2, headless): `blender -b --factory-startup --python dev/blender/make_tree.py -- --out assets/trees/round_tree_1.gltf --seed 1`.
- `assets/props/pontoon.glb`: generated by `dev/blender/make_pontoon.py` (same way, `--out assets/props/pontoon.glb --length 12`); `assets/props/sea_stack.glb` by `dev/blender/make_rock.py` (`--out assets/props/sea_stack.glb --height 14 --seed 3`).
- `assets/kenney_nature/`: Nature Kit by Kenney (https://www.kenney.nl), CC0 (`assets/kenney_nature/LICENSE.txt`), 45 of its models, used by the `kenney_*` foliage sets, which both levels use. Their flat material colours are remapped by the `kenney` colour scheme in `data/foliage/meshes.json`.
- `assets/boats/`: Pirate Kit 2.1 by Kenney (https://www.kenney.nl), CC0, copied from the ocean repo's demo.
- `ocean/`: our own FFT ocean (copied from Tech_ocean, see `ocean/VENDOR.txt`); its foam textures are credited in `ocean/assets/README.md`.
- `addons/debug_menu/`: Godot Debug Menu by Hugo Locurcio and contributors, MIT.
- `addons/terrain_3d/`: Terrain3D, MIT (dev only).

## Export notes

JSON under `data/` must be in the export filter (`*.json`).
