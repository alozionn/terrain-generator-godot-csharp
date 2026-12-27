# Layouts: forest level and world map

## 2026-12-27: levels that are not islands, and a map to travel between them

Asked for: layouts that aren't small islands (a forest), a landscape with many things on it, and a world map to travel
between levels, as a general piece here rather than in mushrook-3d.

**Contract**

- Layout: `rivers` (`RiverDefinition`), `surround` (`SurroundDefinition`). Both optional; without them a level generates
  as before.
- `WorldData`: `Rivers`, `Bridge`, `Surround`, and `Origin` / `Hole` for the ring itself.
- `Terrain.Suspend()` / `Resume()`: put a generated level away and bring it back without generating.
- `src/features/WorldMap/`: `WorldMap.Open(definition, progress)`, `Close`, `Select`, `TravelTo`, events `Entered` and
  `Arrived`; `WorldProgress` is plain data for the game's save. Definitions in `data/worlds/`.

**Decisions**

- The world map is a level with a layout graph, not a new kind of scene: the graph already has places, roads and checks.
- It is a feature of its own that uses the terrain, because travel and unlocking are game rules the terrain doesn't hold.
- The map gets a `Terrain` of its own next to the levels' one. Generating it takes about 4 s; coming back is instant.
  The price is the map's memory while a level is on.
- Rivers lie at sea level, so the existing ocean fills them and they cost nothing new. Streams above the sea would need
  a water surface of their own.
- World map trees are the same models at half size with their own entries in `meshes.json` (`small_*`): they switch to
  the light versions nearer and keep fewer cards. That took the board view from 5.3 to 3.2 ms of GPU.

**Open**

- `deepwood` and `realm` are over the 1.4 ms board budget (`tools/perf_check.ps1` reports them, as it does `hollow` and
  `ember_crescent`): thousands of trees in view. Trees as one mesh per chunk or impostors (DESIGN.md, "What comes next")
  are the way down.
- The first load of the map (about 4 s) holds the main thread behind the fade; generating on a worker would free it.
- Placeholder art: the traveller is a plain game piece, places are rings and pennants. `WorldMap.Figure` takes a model.
