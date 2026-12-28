using Godot;

namespace Terrain;

/// <summary>What grows: the land beyond the map with its plants, and the grass blades.</summary>
public partial class Terrain
{
    /// <summary>Draws the land beyond the map, if any; returns the map's plants with that land's added.</summary>
    async Task<FoliageResult> WithBeyond(uint seed, Pace pace)
    {
        _beyond?.Clear();
        if (World.Surround is not { } ring) return Foliage;
        var sets = Layout.Surround.Foliage.Select(id => Read<FoliageSetDefinition>($"{DataRoot}/foliage/sets/{id}.json"))
            .Where(s => s != null).ToList();
        var plants = await pace.Work(() => SurroundStage.Plant(ring, Layout.Surround, sets, seed));
        var paint = await pace.Work(() =>
        {
            var made = GroundMaps.Build(ring, Palette, _textures.Ids, seed);
            SurroundStage.Match(ring, made, World, Ground, (plants, Foliage));
            return made;
        });
        _beyond ??= new GroundRenderer(this) { Collides = false };
        await _beyond.Build(ring, paint, _textures, pace, plants);
        // WHY: a list of its own: Foliage stays the map's plants, which a game edits and the shadow bake reads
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
        var maps = await pace.Work(() => GrassMaps.Build(World, Ground, Foliage, paint, _meshes));
        Grass = new GrassField { Name = "Grass" };
        AddChild(Grass);
        Grass.Build(World, maps, def);
        foreach (var p in Placements.Where(p => p.At.Length == 0)) SetGrass(new Rect2I(p.Cell[0], p.Cell[1], p.Cells[0], p.Cells[1]), 0f);
    }

    /// <summary>How much grass these cells keep, 0..1, from now on: 0 under a building that was just placed, 1 when it goes.</summary>
    public void SetGrass(Rect2I cells, float amount) =>
        Grass?.SetOpen(new Rect2((Vector2)cells.Position * World.CellSize, (Vector2)cells.Size * World.CellSize), amount);
}
