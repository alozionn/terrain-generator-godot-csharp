using Godot;

namespace Skies;

/// <summary>
/// The volumetric sky's GPU work, run by the environment's compositor after the transparent pass: the atmosphere
/// LUTs (the sky shader reads <see cref="SkyView"/> and <see cref="Transmittance"/>), then the clouds marched at half
/// resolution, accumulated over frames and laid over the scene. <see cref="Skyscape"/> feeds it each frame.
/// Resources and uniform sets are in SkyEffect.Resources.cs.
/// </summary>
public partial class SkyEffect : CompositorEffect
{
    // WHY: 3 mat4, 3 frame vec4s, the cloud map and the settings block, as in shaders/sky_params.glslinc
    const int ParamFloats = 48 + 16 + SkySettings.PackedFloats;

    public float[] Packed { get; set; } = new SkySettings().Pack();
    public float SunIntensity { get; set; } = 14f;
    public Vector3 SunDirection { get; set; } = Vector3.Up;
    /// <summary>Seconds of sky time: the clouds drift with it.</summary>
    public float Time { get; set; }
    /// <summary>Set when the atmosphere's settings change: the transmittance and multi-scatter LUTs redo.</summary>
    public bool LutsDirty { get; set; } = true;
    /// <summary>The cloud shadow map is needed (cloud shadows or light shafts are on); off skips its pass.</summary>
    public bool Shadows { get; set; } = true;
    public Texture2Drd SkyView { get; } = new();
    public Texture2Drd Transmittance { get; } = new();

    /// <summary>A painted cloud map's pixels (rgba8, rows from -z) and its <see cref="CloudMap.Pack"/>.</summary>
    sealed record MapUpload(byte[] Rgba, int Width, int Height, float[] Place);

    MapUpload _pendingMap;
    float[] _mapPlace = [0f, 0f, 1f, 0f];
    readonly float[] _params = new float[ParamFloats];
    readonly byte[] _paramBytes = new byte[ParamFloats * 4];
    Transform3D _prevCam;
    Projection _prevProj;
    bool _hasPrev;
    int _frame;
    readonly Dictionary<string, double> _passMs = [];
    int _profiled;

    /// <summary>Times each pass on the GPU with timestamps; <see cref="ProfileReport"/> averages them.</summary>
    public bool Profile { get; set; }

    public SkyEffect()
    {
        EffectCallbackType = EffectCallbackTypeEnum.PostTransparent;
    }

    public override void _RenderCallback(int effectCallbackType, RenderData renderData)
    {
        if (renderData.GetRenderSceneBuffers() is not RenderSceneBuffersRD buffers || !EnsureCreated()) return;
        var size = buffers.GetInternalSize();
        if (size.X < 2 || size.Y < 2) return;
        if (System.Threading.Interlocked.Exchange(ref _pendingMap, null) is { } map) UploadMap(map);
        if (PrepareTargets(size, buffers.GetColorLayer(0), buffers.GetDepthLayer(0))) _hasPrev = false;
        var scene = renderData.GetRenderSceneData();
        WriteParams(scene, size);
        var half = HalfSize(size);
        if (Profile) ReadTimestamps();
        if (LutsDirty)
        {
            Run("transmittance", _transmittance.Pipeline, _transmittanceSet, new Vector2I(256, 64));
            Run("multiscatter", _multiscatter.Pipeline, _multiscatterSet, new Vector2I(32, 32));
            LutsDirty = false;
        }
        Run("view", _view.Pipeline, _viewSet, new Vector2I(192, 108));
        if (Shadows) Run("shadow", _shadow.Pipeline, _shadowSet, new Vector2I(ShadowSize, ShadowSize / ShadowRows));
        Run("march", _march.Pipeline, _marchSet, half);
        int k = _frame & 1;
        Run("resolve", _resolve.Pipeline, _resolveSets[k], half);
        Run("composite", _composite.Pipeline, _compositeSets[k], size);
        if (Profile) _rd.CaptureTimestamp("sky:end");
        _prevCam = scene.GetCamTransform();
        _prevProj = scene.GetCamProjection();
        _hasPrev = true;
        _frame++;
    }

    /// <summary>
    /// Lays a painted cloud map over the world from the next frame: rgba8 pixels, rows from -z to +z, placed by
    /// <see cref="CloudMap.Pack"/>. Null pixels take the map away. Call from any thread.
    /// </summary>
    public void SetCloudMap(byte[] rgba, int width, int height, float[] place)
    {
        var upload = rgba == null || width < 1 || height < 1 || rgba.Length < width * height * 4
            ? new MapUpload([0, 0, 0, 0], 1, 1, [0f, 0f, 1f, 0f])
            : new MapUpload(rgba, width, height, place);
        System.Threading.Interlocked.Exchange(ref _pendingMap, upload);
    }

    static Vector2I HalfSize(Vector2I size) => new((size.X + 1) / 2, (size.Y + 1) / 2);

    // WHY: a compute list per pass: the render graph orders them, and a timestamp cannot go inside a list
    void Run(string name, Rid pipeline, Rid set, Vector2I texels)
    {
        if (Profile) _rd.CaptureTimestamp("sky:" + name);
        long list = _rd.ComputeListBegin();
        _rd.ComputeListBindComputePipeline(list, pipeline);
        _rd.ComputeListBindUniformSet(list, set, 0);
        _rd.ComputeListDispatch(list, (uint)((texels.X + 7) / 8), (uint)((texels.Y + 7) / 8), 1);
        _rd.ComputeListEnd();
    }

    /// <summary>Adds up the time between this effect's timestamps in the last frame the GPU finished.</summary>
    void ReadTimestamps()
    {
        string pass = null;
        ulong start = 0;
        bool any = false;
        for (uint i = 0, n = _rd.GetCapturedTimestampsCount(); i < n; i++)
        {
            ulong t = _rd.GetCapturedTimestampGpuTime(i);
            if (pass != null) _passMs[pass] = _passMs.GetValueOrDefault(pass) + (t - start) / 1e6;
            string name = _rd.GetCapturedTimestampName(i);
            pass = name.StartsWith("sky:", StringComparison.Ordinal) && name != "sky:end" ? name[4..] : null;
            start = t;
            any |= pass != null;
        }
        if (any) _profiled++;
    }

    /// <summary>GPU milliseconds per pass, averaged over the frames timed so far.</summary>
    public string ProfileReport()
    {
        if (_profiled == 0) return "no timestamps";
        double total = 0;
        var parts = new List<string>();
        foreach (var (pass, ms) in _passMs)
        {
            parts.Add($"{pass} {ms / _profiled:F3}");
            total += ms / _profiled;
        }
        return $"{string.Join(", ", parts)} = {total:F2} ms over {_profiled} frames";
    }

    void WriteParams(RenderSceneData scene, Vector2I size)
    {
        var proj = scene.GetCamProjection();
        var cam = scene.GetCamTransform();
        var viewProj = proj * new Projection(cam.AffineInverse());
        int i = 0;
        PutProjection(ref i, proj.Inverse());
        PutProjection(ref i, new Projection(cam));
        PutProjection(ref i, _hasPrev ? _prevProj * new Projection(_prevCam.AffineInverse()) : viewProj);
        var sun = SunDirection.Normalized();
        Put(ref i, cam.Origin.X, cam.Origin.Y, cam.Origin.Z, Time);
        Put(ref i, sun.X, sun.Y, sun.Z, SunIntensity);
        Put(ref i, size.X, size.Y, _frame % 4096, _hasPrev ? 1f : 0f);
        Put(ref i, _mapPlace[0], _mapPlace[1], _mapPlace[2], _mapPlace[3]);
        Array.Copy(Packed, 0, _params, i, SkySettings.PackedFloats);
        Buffer.BlockCopy(_params, 0, _paramBytes, 0, _paramBytes.Length);
        _rd.BufferUpdate(_ubo, 0, (uint)_paramBytes.Length, _paramBytes);
    }

    void PutProjection(ref int i, Projection p)
    {
        Put(ref i, p.X.X, p.X.Y, p.X.Z, p.X.W);
        Put(ref i, p.Y.X, p.Y.Y, p.Y.Z, p.Y.W);
        Put(ref i, p.Z.X, p.Z.Y, p.Z.Z, p.Z.W);
        Put(ref i, p.W.X, p.W.Y, p.W.Z, p.W.W);
    }

    void Put(ref int i, float a, float b, float c, float d)
    {
        _params[i++] = a;
        _params[i++] = b;
        _params[i++] = c;
        _params[i++] = d;
    }
}
