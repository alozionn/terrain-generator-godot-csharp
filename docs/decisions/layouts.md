# Layouts: forest level and world map

## 2026-12-27: levels that are not islands, and a map to travel between them

Asked for: layouts that aren't small islands (a forest), a landscape with many things on it, and a world map to travel
between levels, as a general piece here rather than in mushrook-3d.

**Contract**

- Layout: `rivers` (`RiverDefinition`), `surround` (`SurroundDefinition`). Both optional; without them a level generates
  as before.
- `WorldData`: `Rivers`, `Bridge`, `Surround` and `Apron`, and `Origin` / `Hole` for those two. Positions are always the map's metres.
- `Terrain.World` is the map, `Terrain.Drawn` what is drawn and planted: the map with its apron. `Ground` and `Foliage` go with `Drawn`.
- `Terrain.Suspend()` / `Resume()`: put a generated level away and bring it back without generating.
- `src/features/WorldMap/`: `WorldMap.Open(definition, progress)`, `Close`, `WalkTo(point)`, `Enter()`, `Near`, `Traveller`,
  event `Entered`; `WorldProgress` (`At`: [x, z] in metres, `Cleared`) is plain data for the game's save. Definitions in `data/worlds/`.

**Decisions**

- The world map is a level with a layout graph, not a new kind of scene: the graph already has places, roads and checks.
- It is a feature of its own that uses the terrain, because travel and unlocking are game rules the terrain doesn't hold.
- The map gets a `Terrain` of its own next to the levels' one. Generating it takes about 4 s; coming back is instant.
  The price is the map's memory while a level is on.
- Rivers lie at sea level, so the existing ocean fills them and they cost nothing new. Streams above the sea would need
  a water surface of their own.
- **Free movement** (asked for after the first version moved along the roads only): roads are scenery. Water, steep
  ground and buildings stop the traveller, bridges cross. A level is entered by standing at its place; a locked place can
  be reached but not entered, so the lock is on the level and never on the land.
- The walk search is our own A* over the height samples and not Godot's `AStarGrid2D`: it lives in `Core/`, where tests
  check without the engine that every place of a world map can be reached on foot.
- The sea is the shared ocean with a preset of its own (`data/ocean_realm.json`: swell and surf). The river is the same
  surface and stays calm because it is shallow and sheltered.
- A click ray that meets the height map exactly on a sample can slip between its triangles, and markers stand on
  samples; `WorldMap` tries again a pixel over.
- Both levels use the brushed ground, relief, blade grass and fuller crowns. `brushed_snow` is the brushed set with snow
  in the place of dry grass, as a set holds eight textures; `painted_snow` went with it.
- World map trees are the same models at half size with their own entries in `meshes.json` (`small_*`): they switch to
  the light versions nearer and keep fewer cards. That took the board view from 5.3 to 3.2 ms of GPU.
- GPU at 1080p with the new look, other programs running: `realm` 2.6 board, 3.2 far, 3.1 mountains, 4.8 harbour (low,
  over grass and water); `deepwood` 2.3 to 3.0.

**Open**

- `deepwood` and `realm` are over the 1.4 ms board budget (`tools/perf_check.ps1` reports them, as it does `hollow` and
  `ember_crescent`): thousands of trees in view. Trees as one mesh per chunk or impostors (DESIGN.md, "What comes next")
  are the way down.
- The first load of the map (about 4 s) holds the main thread behind the fade; generating on a worker would free it.
- Placeholder art: the traveller is a plain game piece, places are rings and pennants. `WorldMap.Figure` takes a model.

## Painted lands

A layout with `land` takes its ground from a file instead of the generator: `data/layouts/{id}.land` holds heights (float), how
thick grass grows (byte) and the ground's colours (sRGB, their own finer grid), and `land` lists the plants, stones and models
standing on it. The level's size and sample spacing must match its `samples`.

- Why: a scene composed and painted in Blender can be brought over as it is. Grass still grows in the engine, in the ground's colours.
- The whole land is lifted above 0, so no sea shows. Zones and cells work as on any other land.
- A placement with `at` (metres) stands free of the cells and may carry a `light`. Material names pick shaders: `Glow_*`, `Petals_*` (`PaintedModel`); `Water_*` becomes the ocean's inland water in a look of `data/water` (`DemoRoot.Water`).
- A lighting preset with `sky.ambient` lights a level with one flat colour; `LevelSky` then hides the volumetric sky, whose sun would win,
  unless the preset names a sky (`sky.volumetric`): that one only shows, and the preset keeps lighting the level. `sky.reflects` keeps
  the sky and its mirror image in the water with the flat colour: without it a deep sea is black.
- Terrains sharing an environment each copy it when they enter the scene. Copied at a terrain's first level, it held the light of
  another terrain's level: a world map opened from a dusk scene had no sky in its sea (2027-01-01).
- The land beyond the map begins with an apron (60 m at most) as fine as the map, painted, planted, shaded and grassed in one go with it
  (2027-01-01). Before, the 5 m ring started on the map's edge, and everything changed on that line: shore, blades, lawn colours, tree
  shadows, the kind of wood. Heights go on turned about the edge, so slopes and coasts keep their direction. The map's own trees and
  paint stay as they were. `SurroundStage.Floor` is the sea's ground with that land. A painted land gets no apron: its picture ends with it.
- `surround` works for a painted land too: the wood goes on past the map (`painted_far`). Its ground is the palette's, not the
  painting, so the band's `tint` brings it near the painted edge. Its trees are entries of their own (`*_far`) that turn into pictures sooner.
- Trees on the map keep `lightBeyond` 45: at 20 the board view cost 40% less, but crowns turned into soft pictures 30 m from the camera.
- Drawn at 1.25 times the size, not 1.5 (2026-12-28): side by side at full size no difference showed; about a third less GPU time.
- Smooth edges come from supersampling: with MSAA, single pixels came out black or infinitely bright (glow made one a white ball). Cause not found.
- Open: several zones joined by forced roads are an idea only; nothing here rules them out.
- A zone on a painted land counts only cells that grass covers wholly, so tracks, rock and water stay free without listing them;
  `"level": 0` keeps the ground as painted. The cell grid is drawn on the grass as well as the ground.
- Levels belong to the game that plays them, so this repo has only `painted_sample`, small and neutral, to try and test all of this on
  (2026-12-28).

## Water that comes with a model (2026-12-28)

- `data/water/*.json` are the looks: `storybook` (chosen for a brook at dusk; its values are written out and stay as they are),
  `storybook_day`, `painted`, `painted_dusk`. A model's `Water_Day` surface gets `storybook_day`, any other `Water_*` gets `storybook`.
- `--water <look>`, `--sea-style painted`, `--reflections 0..4` or F1, "Water" show the others. New looks are added, never blended in.
