using Godot;

namespace Terrain;

/// <summary>
/// <c>--flicker path.png [--frames n]</c>: measures temporal noise, which a still shot cannot show. The sky stands
/// still (time-lapse 0) so only noise changes between frames. After 4 s to settle, n consecutive frames (default 60)
/// are read back. Each pixel's mean brightness change from one frame to the next is the flicker the eye sees. It
/// prints the mean and 99th percentile over the frame and over its top half (the sky in a fly shot); <c>--shot</c>
/// prints the sky passes' GPU times. It saves a heat map: the frame darkened, with flicker in red (full red at 8
/// levels of 255).
/// </summary>
public partial class DemoRoot
{
    string _flickerPath;
    int _flickerFrames = 60, _flickerTaken = -1;
    double _flickerClock;
    float[] _flickerPrev, _flickerSum;
    Image _flickerLast;

    void ReadFlickerFlags(string[] args)
    {
        int i = Array.IndexOf(args, "--flicker");
        if (i >= 0 && i + 1 < args.Length) _flickerPath = args[i + 1];
        int n = Array.IndexOf(args, "--frames");
        if (n >= 0 && n + 1 < args.Length)
            _flickerFrames = int.Parse(args[n + 1], System.Globalization.CultureInfo.InvariantCulture);
    }

    void StepFlicker(double delta)
    {
        _flickerClock += delta;
        if (_flickerTaken < 0)
        {
            _sky?.Settings.TimeScale = 0f;
            if (_flickerClock < 4) return;
            _flickerTaken = 0;
        }
        var image = GetViewport().GetTexture().GetImage();
        image.Convert(Image.Format.Rgb8);
        byte[] data = image.GetData();
        int pixels = data.Length / 3;
        _flickerSum ??= new float[pixels];
        var luma = new float[pixels];
        for (int p = 0; p < pixels; p++)
            luma[p] = 0.2126f * data[p * 3] + 0.7152f * data[p * 3 + 1] + 0.0722f * data[p * 3 + 2];
        if (_flickerPrev != null)
            for (int p = 0; p < pixels; p++) _flickerSum[p] += MathF.Abs(luma[p] - _flickerPrev[p]);
        (_flickerPrev, _flickerLast) = (luma, image);
        if (++_flickerTaken <= _flickerFrames) return;
        ReportFlicker(image.GetWidth(), image.GetHeight());
        _flickerPath = null;
        GetTree().Quit();
    }

    void ReportFlicker(int width, int height)
    {
        int pixels = width * height;
        var mean = new float[pixels];
        for (int p = 0; p < pixels; p++) mean[p] = _flickerSum[p] / _flickerFrames;
        static (double mean, float p99) Stats(float[] values, int count)
        {
            var part = values[..count];
            double sum = 0;
            foreach (float v in part) sum += v;
            Array.Sort(part);
            return (sum / count, part[(int)(count * 0.99)]);
        }
        var all = Stats(mean, pixels);
        var top = Stats(mean, pixels / 2);
        GD.Print($"[Flicker] frame mean {all.mean:F2}, p99 {all.p99:F1}; top half mean {top.mean:F2}, " +
                 $"p99 {top.p99:F1} (levels of 255 per frame, {_flickerFrames} frames)");
        byte[] data = _flickerLast.GetData();
        for (int p = 0; p < pixels; p++)
        {
            float heat = Math.Clamp(mean[p] / 8f, 0f, 1f);
            for (int c = 0; c < 3; c++) data[p * 3 + c] = (byte)(data[p * 3 + c] * 0.35f * (1f - heat));
            data[p * 3] = (byte)Math.Max(data[p * 3], heat * 255f);
        }
        Image.CreateFromData(width, height, false, Image.Format.Rgb8, data).SavePng(_flickerPath);
    }
}
