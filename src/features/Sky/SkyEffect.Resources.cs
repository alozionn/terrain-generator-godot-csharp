using Godot;

namespace Skies;

/// <summary>
/// The sky's GPU resources, all on the main RenderingDevice and made on the render thread at the first frame: the
/// kernels, the parameter buffer, the atmosphere LUTs, the cloud noise (generated once), and the half-resolution
/// cloud targets and their uniform sets, remade when the screen size or the scene's buffers change.
/// </summary>
public partial class SkyEffect
{
    const string Root = "res://src/features/Sky/shaders/";
    const RenderingDevice.TextureUsageBits Usage = RenderingDevice.TextureUsageBits.StorageBit
        | RenderingDevice.TextureUsageBits.SamplingBit;
    const RenderingDevice.DataFormat Rgba16 = RenderingDevice.DataFormat.R16G16B16A16Sfloat;
    const RenderingDevice.DataFormat Rgba8 = RenderingDevice.DataFormat.R8G8B8A8Unorm;
    // WHY: match SHADOW_SIZE and SHADOW_ROWS in shaders/sky_params.glslinc
    const int ShadowSize = 512, ShadowRows = 4;

    readonly record struct Kernel(Rid Shader, Rid Pipeline);

    RenderingDevice _rd;
    bool _failed;
    Kernel _transmittance, _multiscatter, _view, _noise, _weatherKernel, _shadow, _march, _resolve, _composite;
    Rid _ubo, _linear, _repeat, _nearest;
    Rid _transmittanceLut, _multiscatterLut, _skyLut, _shape, _detail, _weather, _shadowMap, _map;
    Rid _cloud, _dist;
    readonly Rid[] _history = new Rid[2];
    Rid _transmittanceSet, _multiscatterSet, _viewSet, _shadowSet, _marchSet;
    readonly Rid[] _resolveSets = new Rid[2], _compositeSets = new Rid[2];
    Vector2I _size;
    Rid _color, _depth;

    bool EnsureCreated()
    {
        if (_rd != null || _failed) return !_failed;
        _rd = RenderingServer.GetRenderingDevice();
        _transmittance = Compile("sky_transmittance");
        _multiscatter = Compile("sky_multiscatter");
        _view = Compile("sky_view");
        _noise = Compile("cloud_noise");
        _weatherKernel = Compile("cloud_weather");
        _shadow = Compile("clouds_shadow");
        _march = Compile("clouds_march");
        _resolve = Compile("clouds_resolve");
        _composite = Compile("clouds_composite");
        if (_failed) return false;
        _ubo = _rd.UniformBufferCreate((uint)_paramBytes.Length);
        _linear = Sampler(RenderingDevice.SamplerFilter.Linear, RenderingDevice.SamplerRepeatMode.ClampToEdge);
        _repeat = Sampler(RenderingDevice.SamplerFilter.Linear, RenderingDevice.SamplerRepeatMode.Repeat);
        _nearest = Sampler(RenderingDevice.SamplerFilter.Nearest, RenderingDevice.SamplerRepeatMode.ClampToEdge);
        _transmittanceLut = Texture(new Vector3I(256, 64, 1), Rgba16);
        _multiscatterLut = Texture(new Vector3I(32, 32, 1), Rgba16);
        _skyLut = Texture(new Vector3I(192, 108, 1), Rgba16);
        _shape = Texture(new Vector3I(128, 128, 128), Rgba8);
        _detail = Texture(new Vector3I(32, 32, 32), Rgba8);
        _weather = Texture(new Vector3I(512, 512, 1), Rgba8);
        _shadowMap = Texture(new Vector3I(ShadowSize, ShadowSize, 1), RenderingDevice.DataFormat.R16Sfloat);
        _map = Texture(new Vector3I(1, 1, 1), Rgba8, [0, 0, 0, 0]);
        Transmittance.TextureRdRid = _transmittanceLut;
        SkyView.TextureRdRid = _skyLut;
        _transmittanceSet = Set(_transmittance, Ubo(), Image(1, _transmittanceLut));
        _multiscatterSet = Set(_multiscatter, Ubo(), Sampled(1, _linear, _transmittanceLut),
            Image(2, _multiscatterLut));
        _viewSet = Set(_view, Ubo(), Sampled(1, _linear, _transmittanceLut), Sampled(2, _linear, _multiscatterLut),
            Image(3, _skyLut));
        MakeShadowSet();
        GenerateNoise();
        return true;
    }

    /// <summary>The cloud textures never change: made once, with a timing in the log.</summary>
    void GenerateNoise()
    {
        var started = Godot.Time.GetTicksMsec();
        var shapeSet = Set(_noise, Image(0, _shape));
        var detailSet = Set(_noise, Image(0, _detail));
        var weatherSet = Set(_weatherKernel, Image(0, _weather));
        long list = _rd.ComputeListBegin();
        _rd.ComputeListBindComputePipeline(list, _noise.Pipeline);
        foreach (var (set, size, mode) in new[] { (shapeSet, 128u, 0), (detailSet, 32u, 1) })
        {
            _rd.ComputeListBindUniformSet(list, set, 0);
            var push = new byte[16];
            BitConverter.GetBytes(mode).CopyTo(push, 0);
            _rd.ComputeListSetPushConstant(list, push, (uint)push.Length);
            _rd.ComputeListDispatch(list, size / 4, size / 4, size / 4);
        }
        _rd.ComputeListBindComputePipeline(list, _weatherKernel.Pipeline);
        _rd.ComputeListBindUniformSet(list, weatherSet, 0);
        _rd.ComputeListDispatch(list, 64, 64, 1);
        _rd.ComputeListEnd();
        GD.Print($"[Sky] cloud noise queued in {Godot.Time.GetTicksMsec() - started} ms");
    }

    /// <summary>Remakes what depends on the screen; true when the cloud history had to start over.</summary>
    bool PrepareTargets(Vector2I size, Rid color, Rid depth)
    {
        bool resized = size != _size;
        if (!resized && color == _color && depth == _depth) return false;
        if (resized)
        {
            _size = size;
            foreach (var rid in new[] { _cloud, _dist, _history[0], _history[1] }) FreeRid(rid);
            var half = HalfSize(size);
            _cloud = Texture(new Vector3I(half.X, half.Y, 1), Rgba16);
            _dist = Texture(new Vector3I(half.X, half.Y, 1), RenderingDevice.DataFormat.R32G32Sfloat);
            _history[0] = Texture(new Vector3I(half.X, half.Y, 1), Rgba16);
            _history[1] = Texture(new Vector3I(half.X, half.Y, 1), Rgba16);
            for (int k = 0; k < 2; k++)
                _resolveSets[k] = Set(_resolve, Ubo(), Image(1, _cloud), Image(2, _dist),
                    Sampled(3, _linear, _history[1 - k]), Image(4, _history[k]));
        }
        (_color, _depth) = (color, depth);
        MakeMarchSet();
        for (int k = 0; k < 2; k++)
            _compositeSets[k] = Set(_composite, Ubo(), Sampled(1, _nearest, depth), Sampled(2, _linear, _history[k]),
                Image(3, _dist), Image(4, color), Sampled(5, _linear, _shadowMap), Sampled(6, _linear, _skyLut),
                Sampled(7, _linear, _transmittanceLut));
        return resized;
    }

    void MakeShadowSet() => _shadowSet = Set(_shadow, Ubo(), Sampled(2, _repeat, _shape), Sampled(3, _repeat, _detail),
        Sampled(4, _repeat, _weather), Image(9, _shadowMap), Sampled(10, _linear, _map));

    void MakeMarchSet() => _marchSet = Set(_march, Ubo(), Sampled(1, _nearest, _depth), Sampled(2, _repeat, _shape),
        Sampled(3, _repeat, _detail), Sampled(4, _repeat, _weather), Sampled(5, _linear, _skyLut),
        Sampled(6, _linear, _transmittanceLut), Image(7, _cloud), Image(8, _dist), Sampled(9, _linear, _shadowMap),
        Sampled(10, _linear, _map));

    /// <summary>Frees everything; call on the render thread when the sky goes away.</summary>
    public void Release()
    {
        if (_rd == null) return;
        SkyView.TextureRdRid = default;
        Transmittance.TextureRdRid = default;
        // WHY: freeing a texture frees the uniform sets built on it, so only textures, buffers and kernels go here
        foreach (var rid in new[]
                 {
                     _cloud, _dist, _history[0], _history[1], _transmittanceLut, _multiscatterLut, _skyLut, _shape,
                     _detail, _weather, _shadowMap, _map, _ubo, _linear, _repeat, _nearest,
                 })
            FreeRid(rid);
        foreach (var k in new[]
                 {
                     _transmittance, _multiscatter, _view, _noise, _weatherKernel, _shadow, _march, _resolve,
                     _composite,
                 })
        {
            FreeRid(k.Pipeline);
            FreeRid(k.Shader);
        }
        _rd = null;
        _size = default;
    }

    void FreeRid(Rid rid)
    {
        if (rid.IsValid) _rd.FreeRid(rid);
    }

    Kernel Compile(string name)
    {
        var spirv = GD.Load<RDShaderFile>($"{Root}{name}.glsl")?.GetSpirV();
        if (spirv == null || !string.IsNullOrEmpty(spirv.CompileErrorCompute))
        {
            GD.PushError($"[Sky] compiling {name}.glsl failed: {spirv?.CompileErrorCompute}");
            _failed = true;
            return default;
        }
        var shader = _rd.ShaderCreateFromSpirV(spirv, name);
        return new Kernel(shader, _rd.ComputePipelineCreate(shader));
    }

    Rid Texture(Vector3I size, RenderingDevice.DataFormat format, byte[] data = null) => _rd.TextureCreate(
        new RDTextureFormat
        {
            Format = format, Width = (uint)size.X, Height = (uint)size.Y, Depth = (uint)size.Z, ArrayLayers = 1,
            Mipmaps = 1, UsageBits = Usage,
            TextureType = size.Z > 1 ? RenderingDevice.TextureType.Type3D : RenderingDevice.TextureType.Type2D,
        }, new RDTextureView(), data == null ? null : [data]);

    /// <summary>Swaps in a new painted cloud map; the sets that read it are made again.</summary>
    void UploadMap(MapUpload map)
    {
        var old = _map;
        _map = Texture(new Vector3I(map.Width, map.Height, 1), Rgba8, map.Rgba);
        _mapPlace = map.Place;
        MakeShadowSet();
        if (_depth.IsValid) MakeMarchSet();
        // WHY: freeing the old map frees the sets built on it, which nothing uses any more
        FreeRid(old);
    }

    Rid Sampler(RenderingDevice.SamplerFilter filter, RenderingDevice.SamplerRepeatMode repeat) =>
        _rd.SamplerCreate(new RDSamplerState
        {
            MinFilter = filter, MagFilter = filter, RepeatU = repeat, RepeatV = repeat, RepeatW = repeat,
        });

    Rid Set(Kernel kernel, params RDUniform[] uniforms) => _rd.UniformSetCreate([.. uniforms], kernel.Shader, 0);

    RDUniform Ubo()
    {
        var u = new RDUniform { UniformType = RenderingDevice.UniformType.UniformBuffer, Binding = 0 };
        u.AddId(_ubo);
        return u;
    }

    static RDUniform Image(int binding, Rid texture)
    {
        var u = new RDUniform { UniformType = RenderingDevice.UniformType.Image, Binding = binding };
        u.AddId(texture);
        return u;
    }

    static RDUniform Sampled(int binding, Rid sampler, Rid texture)
    {
        var u = new RDUniform { UniformType = RenderingDevice.UniformType.SamplerWithTexture, Binding = binding };
        u.AddId(sampler);
        u.AddId(texture);
        return u;
    }
}
