# Layouts: forest level and world map

## 2026-12-27: levels that are not islands, and a map to travel between them

Asked for: layouts that aren't small islands (a forest), a landscape with many things on it, and a world map to travel
between levels, as a general piece here rather than in mushrook-3d.

**Contract**

- Layout: `rivers` (`RiverDefinition`), `surround` (`SurroundDefinition`). Both optional; without them a level generates
  as before.
- `WorldData`: `Rivers`, `Bridge`, `Surround`, and `Origin` / `Hole` for the ring itself.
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
