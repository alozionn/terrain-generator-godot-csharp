# Tech_terrain: design

The terrain generator for Mushrook. It makes the board a level is played on: a smooth heightmap with playable zones, ground bands, and later resources and foliage. It is built the way Tech_ocean is: a core in plain C# with no Godot types, a Godot node that draws it, and parameter sets for the UI.

## The game this serves

Mushrook is a builder card game. A level hands the player a board and a deck. The goal is usually to build a specific arrangement of buildings, sometimes with specific qualities. Everything here serves that:

- The **playable** part of the board must be readable, buildable and predictable.
- The rest of the map is **decor**: it can be as dramatic as the layout wants.
- Levels are authored. The seed fills in detail and variation, never the rules.

Mushrook is the first user, not the only one: the terrain has to stay reusable for a different game. So it holds no gameplay state (cards, resources, occupancy, saves). It generates and draws the world, answers queries (heights, cells, zones, bands) and offers edits a game calls; the game keeps its own state and re-applies its edits when it loads.

## Units and contracts

- Metres everywhere. Sea level is y = 0, and the ocean simply covers everything below it. Heights can go below 0 so the seabed continues under the water.
- The heightmap is a grid of float samples, `sampleSpacing` metres apart (default 1 m).
- A playable cell is `cellSize` metres square (default 2 m, i.e. 2 × 2 samples). Buildings cover 1–4 cells.
- Map size and playable size are set per level (for example 30 × 30 cells on a 500 m map, or 100 × 100 cells on 200 m).

## Data: what a level is made of

The level picks a layout, a palette, a lighting preset and its foliage sets by id.

**Level** (`data/levels/*.json`): seed, map size, cell size, the layout, palette and lighting ids, the playable zones, its foliage sets, and its climate (temperature, moisture) and region size.

**Layout** (`data/layouts/*.json`): the silhouette, like a Path of Exile zone. It's the same shape every time, with seeded detail on top.
- `falloff`: island shape (or `none` for land to the edges).
- `stamps`: mountain, hill, plateau, valley, cove, at normalised positions with a radius and height.
- `detail`: noise amplitude and frequency layered over everything.
- `erosion`: the erosion filter (strength, gully weight, frequency, octaves, detail, slope range, valley height); off when absent.
- `graph` (optional, prototype): authored flow, laid out anew per seed: places, paths, pockets and walls. See "Layout graphs".

**Palette** (`data/palettes/*.json`): which ground band each height range uses, its colour now, and its texture later. Switching palettes changes the look without touching the layout.

**Lighting** (`data/lighting/*.json`): sun direction, colour, energy and angular size, sky colours and ambient energy, fog, and the decor shadow bake (texel size, blur, strength). See "Lighting and shadows".

**Foliage sets** (`data/foliage/sets/*.json`): species and their rules. A set with a `climate` is a biome and grows only in the regions it is chosen for; a set without one grows everywhere. See "Climate, regions and biomes".

### Playable zones

"Playable" is not tied to grass, and it is part of the terrain rather than cut into it. A zone is an **area** (a rectangle of cells with rounded `corner`s and an outline that wanders by `ragged` metres) plus a **height window**. The area gently levels the ground under it: heights are pulled toward a copy of the terrain smoothed over `smooth` metres, held inside the window, with the pull (`level`, 0..1) fading out over `blend` metres, so the land keeps its own gentle rolls. Then every cell in the area qualifies on its own ground: it is buildable when it lies in the window and is no steeper than `maxSlope` (rise over run across the cell), and only the largest connected patch is kept. The board's outline therefore follows the land. A level gets an issue when fewer than `minBuildable` of the area's cells qualify. A zone's levelling never disturbs another zone's fully levelled ground, so zones can sit side by side (the board and its port). Slanted buildings on slopes are a later idea: zones with a higher `maxSlope` and buildings that fit a slope.

```jsonc
"zones": [
  { "id": "village", "origin": [35, 35], "cells": [30, 30], "height": [1.0, 1.4], "corner": 6, "ragged": 5, "maxSlope": 0.25 },
  { "id": "port",    "origin": [76, 64], "cells": [10, 8],  "height": [0.1, 0.3], "touchesSea": true, "minBuildable": 0.2 }
]
```

- A level may have one zone or many. How separate zones connect (ramps, paths or nothing) is undecided.
- Buildings sit at a height fitted to the ground under their footprint. The ground is not flattened per building.
- Which band a building may stand on is a building rule (`allowedTerrain` by band name), not a zone rule.
- `touchesSea` is a constraint: at least one cell must border water. Generation reports it when it fails. A sea zone keeps the natural coastline: it never lifts water into land, and only its all-land cells are playable, so its edge follows the shore. Port buildings are meant to stand on those cells and reach out over the water beyond them (as Age of Empires ports do).

### Default bands (to be tuned in the engine)

| band | from (m) | notes |
|---|---|---|
| seabed | −∞ | under the ocean |
| shore | −1.0 | ports go here; a port cell probably wants 0.1–0.3 with a pier model reaching out |
| sand | 0.3 | |
| grass | 1.0 | the typical playable band (1.0–1.4) |
| rock / hill / mountain | higher | per palette |

The palette is the **only** place these numbers live. Mushrook currently has three different waterlines (`TerrainRange`, the shader bands, and the remembered −1), and this replaces all of them.

## Generator

A pipeline of pure stages. Each takes the world data and fills in one more layer:

```
Shape (falloff) → Stamps → (Graph) → Detail → Erosion → (Graph settle) → Zones → Bands → Climate → Regions → Biomes → (Graph biomes) → [Resources] → Foliage → Shadow bake
```

Parenthesised stages run only for a layout with a graph (see "Layout graphs").

Bracketed stages come later.

- Each stage gets its own seed, derived from the world seed and the stage's name (`Seeds.Derive(seed, "detail")`). Rerolling or tuning one stage leaves the others untouched.
- After generating, constraints are checked (zone height windows, `touchesSea`, and later resource counts). Failures are reported as issues, not exceptions.
- Every stage can output an image (height, bands, zones, temperature, moisture, biomes) for review, like the ocean captures.
- Saves store the seed, the level id and the player's edits, never the generated world.
- **Erosion** (`ErosionStage`): a filter, not a water simulation, after runevision's "fast and gorgeous erosion filter" (blog.runevision.com, March 2026; the exact shader wasn't reachable, so details are reconstructed from the article). Each octave lays Phacelle stripes (cosine and sine waves from 4x4 jittered cells, blended, then stretched x2 and clamped to unit length) that run down the current flow direction. A fade target (-1 valley .. +1 peak, from altitude) says what the ground is without gullies; a mask (0 below `slopeStart`, eased to 1 at `assumedSlope`) says how much gully pattern is allowed. Each octave blends the fade target toward its stripes by the mask and becomes the next fade target; the mask then narrows to where this octave's stripes are themselves sloped (`detail` widens it), and the flow direction gains this octave's gully slopes by sign only, so finer gullies branch cleanly. The summed offset, minus the starting fade target so untouched ground keeps its height, times gully weight and strength, is added below Zones (crests only partly raised, `crestLift`, and the result softened once, so ridges stay rounded instead of turning 1 m samples into spikes); land below `valleyHeight` and the coast are left alone, and land is never cut below 0.4 m. The same offset, normalised, is the **ridge map** (`WorldData.Ridge`, +1 crest, -1 crease) that the ground painting and rock placement read; zones clear it where they flatten.
- **Resources (iron, wood…):** things sitting on the ground, placed with per-resource rules. They are not height bands.

## Layout graphs (prototype)

Stamps give a level its silhouette but not its flow, and they sit in the same spot every seed. A layout graph is the authored flow of a Path of Exile 2 outdoor zone: where you come in and leave, the main route between, a loop, side areas, landmarks. Each seed lays it out anew. Sample: `data/layouts/coast_road.json`, played by `data/levels/coast_road.json`.

- **Authored** (`graph` in the layout, `GraphDefinition`): **places** (id, role: entrance, exit, board, landmark, clearing; a rough position as a map fraction with a jitter, a radius, a floor height; optionally `shore`, `facing` (`plan`: the plan's axes; `path`: out along its first path, so a gate's stones flank the road), a `biome`, a `board` zone and set-piece `placements` with offsets in the place's frame, and a `note`), **paths** between places (corridor `width`, `road` width, `wander`, and `loop`: two routes bowing out either side, as in Dormans' cyclic generation), **pockets** (how many, how far off the main route, how big, how much higher, and a weighted pool of contents), and **walls** (height above the floor beside them, width, `ragged` outline, height `noise`, how much detail the floor keeps, and `openDecor`, the share of trees, bushes and rocks still allowed on open ground).
- **Laid out** (`GraphPlanner`, before the heights are shaped, after the stamps): the whole plan turns by quarter turns and mirrors per seed (`orient`: fixed, flip, any), and the layout's stamps turn with it. Places move within their jitter; shore places slide outward from the map centre to the coast, face the sea down the land's slope there, and measure their placements and road from the coast point. Overlapping places are pushed apart. Paths become routes by midpoint displacement and corner cutting; the floor holds each end's height across its open ground and climbs between. Roads make one network: a road that doesn't join the entrance's roads through other roads is a problem and is left out (its corridor stays), and a pocket's spur only gets a road off a path that has one. Then the plan is checked (grade over `maxGrade`, a path through another place, in the sea or off the map, corridors closer than a wall's half-width, no path from entrance to exit) and, if anything failed, tried again with a new sub-seed, up to `attempts`; the attempt with the fewest problems is kept and its problems are level issues. Pockets branch off the main route (entrance to exit, both routes of a loop) where they fit; one that finds no room is a note, not an issue. Boards become zones centred on their places; set pieces become placements (decor, needing no zone, unless their place has a board). Random choices are seeded by place, path or pocket id.
- **Shaped** (`GraphStage.Shape`, before detail): a signed distance to the open ground (place discs and path capsules), its outline wandered by `ragged` but never across a road. The floor is each feature's height, mixed between nearby features by how much farther each is (over about 5 m), so junctions and climbs stay smooth. Walls rise beside it, `smoothstep` over `width` to `height` (times 0.25–1.8 by noise), relative to the floor beside them, so a corridor that climbs has walls that climb with it. This replaces the falloff's land height wherever there is land, so the coast and the stamps still apply. `WorldData.Wall` (0 open, 1 half a wall width in) and `WorldData.Path` (1 on a road, fading 3 m past its edge) and `WorldData.RoadEdge` (metres past the nearest road edge) are written here. Each path's road is measured on its own and the paths are then merged by a smooth minimum over 4 m, so where two leave a place at an angle the inside of the corner fills in a curve instead of meeting at a notch.
- **Settled** (`GraphStage.Settle`, after erosion): open ground keeps `floorDetail` of what detail and erosion added (roads half that), easing back to all of it into the walls, and roads lose their erosion paint. Walls keep their gullies.
- **Downstream:** zones level the boards as for any zone; after the biomes, a place's `biome` pins the region under it (and any region centred on its open ground); the palette's `path` paints roads (`tex`, `tint`, `amount`, `playable` on board cells; `meadow_flat` keeps them at full strength so they run on across the camp; `ragged`, metres noise moves the edge in and out; an optional `border`, a texture in a band `borderWidth` wide (a third either way by noise) inside each edge, with `tex` down the middle; and an optional `verge`, a texture laid along the sides, under the edge and out past it by `vergeWidth` on average, none to twice that by noise, with its own `vergeAmount` and `vergeTint`), over whatever band edge or patch is there, so nothing cuts a road in two; foliage species gain `pathDensity` (share kept on a road, default 0), `roadEdge` (allowed range of metres past the nearest road's edge, negative on the road, thinning over the outer quarter at each end; `kenney_roadside` puts rubble on [-0.3, 1.2], tufts on [-0.4, 1.6] and a few rocks on [0.3, 2.4]) and `wall` (allowed wall range, e.g. `kenney_wall` grows thick wood only on [0.5, 1]); species that keep off the board keep `openDecor` of themselves on open ground, except those with a wall or road edge rule, which say where they go themselves. All of these are no-ops without a graph: the wall and path fields stay 0 and `openDecor` only applies when there is a plan.
- **Checks:** besides the plan's problems, the generator reports when the entrance can't reach the exit on foot (`GraphStage.Reachable`: a flood fill over samples above the sea, off the walls, no steeper than 0.6 between neighbours). `WorldData.Plan` keeps the laid-out plan (places, routes, main route, pockets) for gameplay: spawn at the entrance, the exit, what each pocket holds.
- **Measured** on `coast_road`, seeds 1–12: no issues on any; 7 passed on the first attempt, the worst took 6; 7 of 8 orientations; 2–3 pockets each. Generation about 445 ms (352 ms for `harbour_village`), shadow bake 360–390 ms (165 ms; the walls carry many more trees), 12k–17k foliage instances (30.5k), demo frame at the overview camera 0.94–0.97 ms (0.99 ms).
- **Editing:** `dev/layout_editor.tscn` (see "Layout editor").
- **Not yet:** several graphs per layout to pick from, mission rules (a gate on one arc of a loop, its key in a pocket), water or sheer cliffs as walls, an exit that does anything, local structure inside places (WFC or height stamps for a village or a ruin).

## Layout editor

`dev/layout_editor.tscn` edits a level's layout graph over the ground the generator makes of it, for whoever authors zones: what goes where (places, paths, set pieces, pockets) and how it is filled in (biomes, walls, pocket contents). Dev only, like the rest of `dev/`.

```bash
godot --path . res://dev/layout_editor.tscn -- --level res://data/levels/coast_road.json
```

- **Map:** the ground as the current seed lays it out (bands, walls dimmed, roads), the plan over it: places as circles in their role's colour with a diamond at the authored spot (dashed ring: jitter), paths as corridors with their route (main route white), pockets cyan, boards outlined, the selected place's or pocket's set pieces as footprints with their facing. A place named in an issue gets a red ring. LMB selects and drags: a place moves its authored spot (turned back through the seed's orientation, so it works on any seed), the handle on a selected place's rim sets its radius, a set piece moves in its place's frame. Ctrl+LMB connects the selected place to another, RMB adds places or splits, unroads and deletes things, Q/E turn a set piece, Del deletes, wheel and MMB zoom and pan.
- **Inspector:** every field of the selection (the graph with its walls, pockets and contents; a place; a path; a pocket and the content it picked; a set piece), with notes. A place's biome is picked from the level's regional foliage sets.
- **Seeds:** [ and ] step the seed, Random picks one, Seeds… shows twelve side by side with their orientation, attempt and issues (click one to edit at it), Authored lays the plan out as drawn (not turned, no jitter).
- **Every change** is one undo step (Ctrl+Z, Ctrl+Shift+Z; a spin box's clicks merge) and is laid out again in the background (about half a second), issues and notes listed below the map (click one to select what it names).
- **3D** (Tab): the demo scene with the edited layout at the editor's seed, its own keys (R reroll, P palette, L lighting, G grid, orbit camera); Update 3D lays it out again after edits.
- **Save** (Ctrl+S) writes the layout JSON with fields at their defaults left out (`LevelJson.SerializeCompact`). JSON comments are not kept; places, paths, contents and the graph have a `note` for that. Save as… writes the layout and a copy of the level under a new id, which is how a new zone starts.
- `--seed N`, `--select place` or `--select place/piece`, `--sheet`, `--3d` open it in that state (with the demo's `--shot` for reviews).

## Climate, regions and biomes

One foliage set for a whole island looked the same everywhere. Now the island is split into regions, and each region grows the set its climate suits.

- **Climate** (`ClimateStage`, on the finished heights): temperature and moisture per sample, 0..1. Temperature is the level's base plus a gradient across the map, minus a lapse per metre of height (mountains are cold), plus slow noise. Moisture is a base plus a bonus near the coast (a distance transform from the sea) plus its own noise. All of it is in the level, so a cold level or a dry one is data.
- **Regions** (`RegionStage`): Voronoi cells, one jittered centre per `regions.size` square, looked up through a domain warp so borders wander. Small stranded pieces of a region (land only, so a region joined across water counts as two) are handed to the region around them. Each region records the mean climate of its land.
- **Biomes** (`BiomeStage`): a set with a `climate` window (temperature and moisture ranges, and a weight) is a biome. A region picks among the biomes whose windows hold its climate, weighted toward those it sits in the middle of, with its own roll, so neighbours with the same climate can still differ; when none fits, the nearest window wins. Sample sets: meadow (tall grass drifts, flower beds, lone oaks), forest (oak groves, ferns, mushrooms, litter), pinewood (cold slopes, pines, stones, wispy grass), heath (warm and dry: golden grass, twisted and dead trees).
- **Borders:** a biome's species look their region up from a randomly nudged position (up to `regions.blend` metres), so neighbouring biomes interleave instead of meeting on a line.
- **Ground:** a biome's `ground` tints the bands it lists and lays patches of its own texture (dirt, leaf litter, dry grass) by noise where no band edge or cliff already uses the overlay slot; fewer on the board. Tint and patch strength are blurred across borders.
- **Global sets** (no climate) grow everywhere their rules allow, as before. Rocks and stones live in one, placed first so every biome flows around them.

## Rendering

Our own renderer (`terrain/surface/`): at board scale (200–500 m) it costs about half of what Terrain3D did (GPU about 0.30 ms over an empty sky with cover and the baked shadow, against 0.53–0.73 ms; see `dev/PerfProbe.cs`). Terrain3D stays in the repo as a dev-only comparison (`dev/terrain3d/`, excluded from Ship builds) for when a much larger world might need its clipmap.

- **Ground mesh** (`GroundRenderer`): 64×64-quad chunks, one vertex per height sample, no LOD. Collision is one `HeightMapShape3D`.
- **Ground painting** (`GroundMaps`, plain C#): per sample, how much of each of up to eight textures shows. Band edges blend the lower band into the upper; biome patches, the palette's cliff texture on steep ground, the erosion crease texture and roads (last, so nothing breaks them up) then each lay their texture over what is there by an amount, so a texture fades in and out with what drives it. It used to be a base and an overlay texture per sample chosen by rules, so a third texture claiming the overlay dropped the rock, and neighbouring samples switched textures over small differences. The erosion ridge map (palette `erosion`) pushes crests toward the cliff texture, lays a scree texture down the creases and lightens crests and darkens creases, which is where most of the eroded look comes from. Slope and ridges are derivatives of the height and wobble from sample to sample, so they are smoothed over a sample each way before they lay anything. Gullies the erosion cuts into a cliff have gentler floors than the walls round them, so by slope alone they showed the band under them, grass running down the cliff; where the ground within 3 m is mostly cliff, creases fill with the crease texture instead (`erosion.gullies`). The renderer blends the paint per vertex over square quads cut into triangles, about six round each vertex, so a few samples showing another texture than everything round them paint a small hard-edged polygon (one sample: a hexagon; sand on a cliff foot or grass plates on a cliff face with the flat set's crisp blend). Two last passes mend them: a sample sharing the texture it shows with at most one of its eight neighbours takes a neighbour's paint, and an area showing one texture over fewer than 12 samples takes the paint of what it borders most (`coast_road` had 78 such areas, `harbour_village` 37; none now). Roads fade linearly over 2.5 samples across their true edge (`RoadEdge`), so each triangle the edge crosses holds the distance to it and the crisp blend draws the edge along the road; they used to fade over 0.4 m, which made every sample road or not and drew the edge as a zigzag along the triangles. Their tint changes over the middle half of that, so the road is not tinted green, nor the grass road-coloured, metres either side of the edge. A road with a border and a verge (`meadow_painted`: a dirt road lined with stones, worn into grass and dirt beyond them, as Path of Exile's roads wear into the ground beside them) lays the verge first, then the border over the whole road, then the road texture inside the border, each fading over the same ramp, so by the height blend the verge shows between the outer stones and dirt between the inner ones. A band of stones needs about 1.3 m to show as one at 1 m samples (at 0.9 m the stones came out faint and see-through, never quite winning over the dirt and verge either side), so `coast_road`'s roads are 4.5-5.5 m wide. The road's tint keeps to where the road shows fully, or the verge between the edge stones would take it (a bright line along the edge), and the edge stones take the verge's tint instead, like moss. Terrain3D's control map takes the two textures showing most.
- **Ground shader** (`ground.gdshader`, `ground_flat.gdshader` for a set of procedural colours: their normal maps are flat, so it skips the normal taps and the normal mapping, same image, about 0.02 ms less; both are `ground.gdshaderinc`): up to eight textures splatted by per-vertex weights (two RGBA8 attributes), blended by their height maps; only textures present at a pixel are sampled, usually one or two. Each texture can set its own softness (`blendDepth`); a pixel blends with the average of its textures', weighted by how much each shows, so the flat set keeps crisp painted areas while its rock and scree fade into them. Steep ground samples each texture from all three axes (triplanar), so cliffs keep their detail instead of stretching; flat ground stays a single top-down sample. A texture can be hex-tiled from above (`hexTiling`, turning each copy up to `hexTurn` degrees, Mikkelsen 2022, `hex_tiling.gdshaderinc`): copies on a hex grid, each turned and shifted at random and blended across the triangles between hex centres, so a texture repeating every 2 m down a 3 m road doesn't line up into a lattice. Three samples instead of one; on the flat set's dirt no measurable cost (ground 0.287 ms with and without at a road close-up). A third attribute carries the colour grass paints under itself; it fades in with distance (a little up close, most of the way far out), so where blades thin out a meadow still reads as one. Textures sample with the position's gradients taken before the loop (`textureGrad`): inside its branches implicit derivatives are undefined; on the photo set that costs about 0.02 ms. A custom `light()` applies the baked decor shadow to the sun only.
- **Tint:** per vertex, the band tint (so one grass texture serves "grass1" and "grass2") times the biome tint, times a large-scale brightness drift.
- **Ground textures:** `data/ground/textures.json`, packed as albedo + height and normal + roughness. Files load through the importer so exports work; entries with `procedural` colours are noise stand-ins until real textures land (sand and seabed). Biome patches and scree are ambientCG textures (Ground103, ScatteredLeaves009, Ground109), packed with `dev/pack_texture.tscn`.
- **Playable grid:** one decal per zone, drawn over the zone's own buildable cells only, its lines fading out over the last three cells toward the edge (no border line), projected onto render layer 1 only. Foliage is on layer 2, so it never gets grid lines.
- POM can be an option later, but at a board-game camera distance and under dense grass it would barely show.

## Foliage

- **Sets** (`data/foliage/sets/*.json`, listed by the level): species with rules for band, height range, maximum slope, playable cells (avoid, with a margin, or allow, as grass does), cluster noise for groves and flower beds, density and spacing, scale, tilt and tint jitter. Regional sets are biomes (see "Climate, regions and biomes").
- **Placement** (`FoliageStage`, plain C#): a jittered grid per species, each species seeded from the world seed and its own name. Species placed earlier claim footprints that later ones avoid: rocks, then trees, then bushes, then ground cover.
- **Meshes** (`data/foliage/meshes.json`): mostly Quaternius Stylized Nature MegaKit models (free version, CC0, `assets/nature/`). A mesh with `wind` gets `foliage.gdshader`, or `foliage_cutout.gdshader` on surfaces whose imported material cuts out (both `foliage.gdshaderinc`; Godot puts any shader that writes `ALPHA_SCISSOR_THRESHOLD` on the alpha-clip path, so opaque models such as the Kenney kit stay off it): the imported texture, colour, cut-out and normal map, plus sway with height, leaf flutter, soft canopy normals, optional `recolor` (palette colours by height, used for the pack grass, the bushes and the twisted trees' leaves) and optional `fade` (distance thinning, below). Species pick from several `meshes` per instance. `procedural:` grass and flowers are generated blade clumps with `grass.gdshader`: root-to-tip gradient, rolling wind gusts, sky-bent normals lit the same on both sides, light through the blades from behind.
- **Two grass layers.** Tall grass (`grass_tall`, `grass_dry`) and flower beds are what the board camera sees: they hold out to about 200 m. Short grass (`grass_short`) is close-up detail: it thins out by 30 m and grows back in as the camera comes down, so detail arrives as you get closer instead of leaving.
- **Distance** (`foliage_common.gdshaderinc`, shared by both shaders): instances thin out rather than shrink, each at its own random cut-off, so the edge is a soft circle around the camera. Between `thin[0]` and `thin[1]` the kept fraction falls to `thinMin`; the survivors grow (`compensate`) so the ground stays as covered, and the last ones fade just before `range`. Distance is measured shorter when looking down (`top_down`, 0.6): from above the camera sees between blades, at a grazing angle they overlap. Within a clump, blades drop out between `bladeThin[0]` and `[1]` down to `bladeMin` and the survivors widen; past that the instancer swaps in a light mesh holding exactly those blades, so the switch never shows.
- **Ground cover colour:** species with a `cover` colour paint it onto the ground under them (`FoliageResult.CoverColor` / `CoverAmount`, softened over a few samples). The ground shader fades it in with distance, so a meadow far away is still a meadow after most of its blades are gone.
- **Board:** `playableDensity` and `playableScale` keep only a few small tufts on playable cells. A per-sample distance field to the nearest playable cell plus a slow wobble drives every edge rule: board values ease back to normal over `playableFade` metres along a wandering, ragged edge, and species that avoid the board (trees, rocks) never come within half their `playableMargin`, then thin in over `playableFade`. A meadow or a wood thins toward the board instead of stopping on a straight line.
- **Rocks:** `ridge` limits a species to part of the erosion ridge map (mountain boulders and scree only in the gullies, where loose rock collects, never perched on crests), `sink` buries instances by a random depth, and `alignToSlope` leans them with the ground. The Rock_Medium models are about 3 m across, so they stay at a fraction of their size on mountains.
- **Wind on trees:** the pack also cuts out its bark, so wood is told from leaves by material name first. `stiffness` (0.9 for trees, with gentler `wind`) keeps trunks nearly still, lets leaves sway a little more than the wood they hang on, and slows the sway to about half the speed of grass (heavy things move slowly); leaf flutter is a slow 2–3 Hz drift, not a buzz. Back faces of leaf cards keep the outward canopy normal (Godot flips it on double-sided surfaces, which turned the far side of canopies black); bushes and ground cover keep their full sway.
- **Rendering** (`FoliageInstancer`): per mesh, per 32 m chunk (64 m for long-range meshes other than grass), one `MultiMeshInstance3D` per LOD with Godot visibility ranges; a sparse mesh (other than grass clumps) doubles its chunk size, up to 256 m, until its chunks hold 16 instances on average, so a rare species is a handful of draws (583 draws became 225 at the probe view, render CPU 0.24 to 0.15 ms). Instances are written once per chunk as one MultiMesh buffer. Chunks are frustum-culled by Godot; only rocks, dead trees and buildings cast realtime shadows, so the shadow pass sees no foliage cards.
- **Assets:** Quaternius Stylized Nature MegaKit; textures from Poly Haven, 3dtextures.me and freestylized (check its licence). The target look is painterly, anime, a bit Warcraft.

## Lighting and shadows

**The problem.** Tree shadows flickered with the camera still: hundreds of alpha-cut leaf cards, each a shadow texel or two, fluttering in the wind, so texels flipped on and off every frame. Smaller shadow texels made the sparkle finer, not stable. Leaf cards in the shadow pass were also the most expensive part of it (about 0.5 ms with 4 cascades).

**Lighting presets per level** (`data/lighting/*.json`, built). Sun direction and colour, angular size (soft realtime shadows), the sky (a procedural gradient, or a panorama turned so its painted sun lines up with the light), ambient energy, fog, and the bake settings live in data, named by the level like a palette. Sun angle plus palette is the main mood and art-direction tool: a few angles and colours make a new-feeling level (`default` is late morning, `golden` a low warm afternoon sun with long shadows). The terrain node points its `Sun` and sets its `Environment` from the preset; `SetLighting(id)` switches and re-bakes. The sun is fixed while a level is played.

**Split by what can change during play:**

- **Fixed decor (trees, bushes): baked** (built). `ShadowBake`, plain C#, after foliage placement. Each mesh with `bakedShadow` gets proxies: a few canopy lobes (`lobes`, k-means clusters of its leaf vertices, each a squashed sphere sized to its leaves' spread; or one `canopy` given in data) and a thin one for the trunk. For each proxy, every texel its shadow can reach is tested with a ray from the ground toward the sun; light falls off with the length of canopy crossed (`shadowDensity`, so leaves let some through), broken up by a slow 3D noise for dapples of light (`dapple`), then blurred: a texel for shadows cast close to the ground, more the higher the canopy (`softness`, a penumbra), via a summed-area table. The map is 0.5 m per texel, in its own R8 texture behind global shader uniforms (`terrain_shadow.gdshaderinc`). Ground, grass and ground cover apply it to the sun only, in their `light()` functions; trees themselves get a little canopy darkening instead of self-shadowing. Zero per-frame cost, zero flicker. About 80 ms for a board-sized level at 45°, about 0.5 s for a sun 15° up (longer shadow boxes per lobe).
- **Anything solid: realtime.** Buildings, rocks, dead trees and the ground itself (hills shadow what is behind them). Solid, opaque, not swaying, so they don't flicker. No leaf cards are in the shadow pass any more.
- **A sun that moves during play** (time of day, a sunrise level): not built. Canopy proxy meshes would cast realtime shadows instead of the bake. Same soft look, one switch per level.

**Gameplay foliage and cleanup.** Cutting a tree must remove its shadow, and planting or building must add one.

- The baked shadow is its **own texture**, not vertex colours, so a change uploads one small texture instead of rebuilding mesh chunks.
- Each tree's shadow covers a known box (its proxy projected along the sun, about 10–20 m). `Terrain.RebakeShadows(area)` re-bakes just that rectangle from the instances still in `Foliage` (built): remove or add the instance, then re-bake its box. Terrain edits can re-bake their area the same way.
- **Game-owned objects** (not built). A game that owns its clearables (Mushrook keys its wood by cell) asks the terrain to clear decor under an area and to place or remove single instances that look and shade like decor; the terrain only draws them.
- **Stable foliage IDs** (not built), derived from species and scatter grid slot, so they are identical every time the level regenerates. Only for a game that makes generated decor itself interactive: it picks, removes and hides instances by ID and saves its own list of changes. A per-species `interactive` flag would limit IDs and pick shapes to those species; plain decor skips all of it.

## Performance budget

The goal is a terrain-plus-foliage cost well under 1 ms of GPU at 1080p, with water still to come. Lessons so far:

- A simple scene sank about 2 ms through work nobody could see: four shadow cascades of alpha-cut leaf cards, a 4096 shadow map, SSAO, per-chunk LOD swaps, foliage on every cell. Measure first (`dev/PerfProbe.cs` prints GPU time per mode), and judge by GPU time, not fps: at over 1,000 fps the engine loop and present take a large share of the frame.
- Current: ground about 0.36 ms GPU with the photo set, 0.29 ms with the flat set the demo levels use; ground plus foliage 0.58 ms at the probe view; full demo frame about 1.05 ms at the board camera, SSAO at Very Low (`rendering/environment/ssao/quality`) about 0.08 ms of that (Medium about 0.1 ms; off is barely visible at board distance). Trees on the old leaf-card packs were most of the foliage cost (about 0.4 ms of overdraw, see `--skip` on the probe); grass, with tens of thousands of clumps, is cheap.
- **Tripwire:** if adding the ocean drops the full scene to around 200–300 fps, the foliage system gets rebuilt rather than tuned. Likely direction: a camera-following GPU grass field driven by a density map (grass cost no longer scales with map size or instance lists), baked decor shadows as above, opaque or alpha-to-coverage leaves, and far fewer instances overall.
