using Godot;

namespace Terrain;

/// <summary>The field's side on the render thread: buffers, textures, indirect MultiMeshes and the compute passes.</summary>
public partial class GrassField
{
    void RtInit(RDShaderFile place, RDShaderFile finalize, GrassSpot spot, byte[] open)
    {
        _rd = RenderingServer.GetRenderingDevice();
        // WHY: headless and the Compatibility renderer have none; the level still runs, without blades
        if (_rd == null) return;
        _placeShader = Compile(place);
        _finShader = Compile(finalize);
        if (!_placeShader.IsValid || !_finShader.IsValid) return;
        _placePipe = _rd.ComputePipelineCreate(_placeShader);
        _finPipe = _rd.ComputePipelineCreate(_finShader);
        _params = _rd.StorageBufferCreate(ParamVec4 * 16);
        _counters = _rd.StorageBufferCreate(16, new byte[16]);
        _stats = _rd.StorageBufferCreate(16, new byte[16]);
        _sampler = _rd.SamplerCreate(new RDSamplerState
        {
            MinFilter = RenderingDevice.SamplerFilter.Linear, MagFilter = RenderingDevice.SamplerFilter.Linear,
            RepeatU = RenderingDevice.SamplerRepeatMode.ClampToEdge, RepeatV = RenderingDevice.SamplerRepeatMode.ClampToEdge,
        });
        var heights = new byte[_world.Height.Length * 4];
        Buffer.BlockCopy(_world.Height, 0, heights, 0, heights.Length);
        const RenderingDevice.DataFormat rgba8 = RenderingDevice.DataFormat.R8G8B8A8Unorm;
        Texture(heights, _world.Samples, RenderingDevice.DataFormat.R32Sfloat);
        foreach (var map in new[] { _maps.Field, _maps.Ground, _maps.Cover, _maps.Tall }) Texture(map, _world.Samples, rgba8);
        _cleared = Texture(open, _openSize, RenderingDevice.DataFormat.R8Unorm);

        var box = new Aabb(spot.Origin + new Vector3(0, -50, 0), new Vector3(_world.Size, 200, _world.Size));
        Rid[] blades = new Rid[2], commands = new Rid[2];
        for (int i = 0; i < 2; i++)
        {
            // REF: Waailand's notes: allocate with use_indirect, then set the mesh (which makes the command buffer), a custom
            // AABB, and never touch these MultiMeshes through the CPU-side API again
            _mm[i] = RenderingServer.MultimeshCreate();
            RenderingServer.MultimeshAllocateData(_mm[i], Capacity, RenderingServer.MultimeshTransformFormat.Transform3D, true, true, true);
            RenderingServer.MultimeshSetMesh(_mm[i], _meshes[i].GetRid());
            RenderingServer.MultimeshSetCustomAabb(_mm[i], box);
            _inst[i] = RenderingServer.InstanceCreate2(_mm[i], spot.Scenario);
            RenderingServer.InstanceSetVisible(_inst[i], spot.Visible);
            RenderingServer.InstanceGeometrySetMaterialOverride(_inst[i], Material.GetRid());
            RenderingServer.InstanceGeometrySetCastShadowsSetting(_inst[i], RenderingServer.ShadowCastingSetting.Off);
            RenderingServer.InstanceSetLayerMask(_inst[i], FoliageInstancer.FoliageLayer | ZoneGrid.GrassLayer);
            blades[i] = RenderingServer.MultimeshGetBufferRdRid(_mm[i]);
            commands[i] = RenderingServer.MultimeshGetCommandBufferRdRid(_mm[i]);
        }
        if (!blades.Concat(commands).All(r => r.IsValid))
        {
            GD.PushError("[Terrain] grass: a MultiMesh has no GPU buffers");
            return;
        }

        const RenderingDevice.UniformType storage = RenderingDevice.UniformType.StorageBuffer;
        var place0 = new Godot.Collections.Array<RDUniform> { Uniform(storage, 0, _params) };
        for (int i = 0; i < _textures.Count; i++)
            place0.Add(Uniform(RenderingDevice.UniformType.SamplerWithTexture, 1 + i, _sampler, _textures[i]));
        place0.AddRange([Uniform(storage, 7, _counters), Uniform(storage, 8, blades[0]), Uniform(storage, 9, blades[1])]);
        _placeSet = _rd.UniformSetCreate(place0, _placeShader, 0);
        _finSet = _rd.UniformSetCreate(
        [
            Uniform(storage, 0, _counters), Uniform(storage, 1, commands[0]), Uniform(storage, 2, commands[1]), Uniform(storage, 3, _stats),
        ], _finShader, 0);
        _live = true;
    }

    Rid Compile(RDShaderFile file)
    {
        var spirv = file.GetSpirV();
        if (string.IsNullOrEmpty(spirv.CompileErrorCompute)) return _rd.ShaderCreateFromSpirV(spirv);
        GD.PushError($"[Terrain] grass: {spirv.CompileErrorCompute}");
        return default;
    }

    Rid Texture(byte[] pixels, int size, RenderingDevice.DataFormat format)
    {
        var texture = _rd.TextureCreate(new RDTextureFormat
        {
            Width = (uint)size, Height = (uint)size, Format = format,
            UsageBits = RenderingDevice.TextureUsageBits.SamplingBit | RenderingDevice.TextureUsageBits.CanUpdateBit,
        }, new RDTextureView(), [pixels]);
        _textures.Add(texture);
        return texture;
    }

    static RDUniform Uniform(RenderingDevice.UniformType type, int binding, params Rid[] ids)
    {
        var u = new RDUniform { UniformType = type, Binding = binding };
        foreach (var id in ids) u.AddId(id);
        return u;
    }

    void RtPlace(byte[] parameters, byte[] open, (int Octave, Rect2I Tiles, Vector2I Size)[] passes)
    {
        if (!_live) return;
        _rd.BufferUpdate(_params, 0, (uint)parameters.Length, parameters);
        if (open != null) _rd.TextureUpdate(_cleared, 0, open);
        long list = _rd.ComputeListBegin();
        _rd.ComputeListBindComputePipeline(list, _placePipe);
        _rd.ComputeListBindUniformSet(list, _placeSet, 0);
        foreach (var (octave, tiles, size) in passes)
        {
            var push = Ints(tiles.Position.X, tiles.Position.Y, octave, 0);
            _rd.ComputeListSetPushConstant(list, push, (uint)push.Length);
            _rd.ComputeListDispatch(list, (uint)size.X, (uint)size.Y, 1);
        }
        _rd.ComputeListAddBarrier(list);
        _rd.ComputeListBindComputePipeline(list, _finPipe);
        _rd.ComputeListBindUniformSet(list, _finSet, 0);
        var caps = Ints(Capacity, Capacity, 0, 0);
        _rd.ComputeListSetPushConstant(list, caps, (uint)caps.Length);
        _rd.ComputeListDispatch(list, 1, 1, 1);
        _rd.ComputeListEnd();
    }

    static byte[] Ints(params int[] values)
    {
        var bytes = new byte[values.Length * 4];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    public override void _ExitTree()
    {
        RenderingServer.CallOnRenderThread(Callable.From(RtFree));
    }

    void RtShow(bool visible)
    {
        foreach (var r in _inst.Where(r => r.IsValid)) RenderingServer.InstanceSetVisible(r, visible);
    }

    void RtFree()
    {
        _live = false;
        if (_rd == null) return;
        // WHY: the uniform sets first: freeing a MultiMesh frees its buffers, and with them any set that uses them
        Rid[] own = [_placeSet, _finSet, .. _textures, _sampler, _params, _counters, _stats, _placePipe, _finPipe,
            _placeShader, _finShader];
        foreach (var r in own.Where(r => r.IsValid)) _rd.FreeRid(r);
        foreach (var r in _inst.Concat(_mm).Where(r => r.IsValid)) RenderingServer.FreeRid(r);
        // WHY: the field may enter the tree again and start over
        _placeSet = _finSet = _sampler = _params = _counters = _stats = _placePipe = _finPipe = _placeShader = _finShader = default;
        _textures.Clear();
        Array.Clear(_inst);
        Array.Clear(_mm);
    }
}
