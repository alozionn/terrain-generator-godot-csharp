using Godot;

namespace Terrain;

/// <summary>What grows: the land beyond the map with its plants, and the grass blades.</summary>
public partial class Terrain
{
    List<FoliageSetDefinition> ReadSets(List<string> ids) =>
        [.. ids.Select(id => Read<FoliageSetDefinition>($"{DataRoot}/foliage/sets/{id}.json")).Where(s => s != null)];

    /// <summary>Draws the land beyond the map, if any; returns the map's plants with that land's added.</summary>
    async Task<FoliageResult> WithBeyond(uint seed, Pace pace)
    {
        _beyond?.Clear();
        if (World.Surround is not { } ring) return Foliage;
        var sets = ReadSets(Layout.Surround.Foliage);
        var plants = await pace.Work(() => SurroundStage.Plant(World, Layout.Surround, sets, seed));
        var paint = await pace.Work(() =>
        {
            var made = GroundMaps.Build(ring, Palette, _textures.Ids, seed);
            SurroundStage.Match(ring, made, Drawn, Ground, (plants, Foliage));
            return made;
        });
        _beyond ??= new GroundRenderer(this);
        await _beyond.Build(ring, paint, _textures, pace, plants);
        // WHY: a list of its own: Foliage stays what stands on and next to the map, which a game edits and the shadow bake reads
        var all = new FoliageResult();
        foreach (var (mesh, list) in Foliage.ByMesh.Concat(plants.ByMesh))
            all.ByMesh[mesh] = [.. all.ByMesh.GetValueOrDefault(mesh, []), .. list];
        return all;
    }

    async Task GrowGrass(GrassDefinition def, GrassPaint paint, Pace pace)
    {
        Grass?.QueueFree();
        Grass = null;
        if (def == null) return;
        var maps = await pace.Work(() => GrassMaps.Build(Drawn, Ground, Foliage, paint, _meshes));
        Grass = new GrassField { Name = "Grass" };
        AddChild(Grass);
        Grass.Build(Drawn, maps, def);
        foreach (var p in Placements.Where(p => p.At.Length == 0)) SetGrass(new Rect2I(p.Cell[0], p.Cell[1], p.Cells[0], p.Cells[1]), 0f);
    }

    /// <summary>How much grass these cells keep, 0..1, from now on: 0 under a building that was just placed, 1 when it goes.</summary>
    public void SetGrass(Rect2I cells, float amount) =>
        Grass?.SetOpen(new Rect2((Vector2)cells.Position * World.CellSize, (Vector2)cells.Size * World.CellSize), amount);
}
