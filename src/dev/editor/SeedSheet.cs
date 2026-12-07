using Godot;

namespace Terrain;

/// <summary>
/// Twelve seeds of the edited layout side by side (laid out in the background, the plan drawn over each), to judge
/// how much the seeds vary and spot the ones with issues. Click one to edit at that seed.
/// </summary>
public partial class SeedSheet : PanelContainer
{
    const int Count = 12;

    public LayoutEditor Editor { get; set; }

    uint _first = 1;
    int _ticket;
    Label _title;
    readonly List<(TextureRect image, Label label)> _cells = [];
    readonly uint[] _seeds = new uint[Count];

    public override void _Ready()
    {
        AddThemeStyleboxOverride("panel",
            new StyleBoxFlat { BgColor = new Color(0.07f, 0.08f, 0.1f, 0.98f), ContentMarginLeft = 12,
            ContentMarginRight = 12, ContentMarginTop = 10, ContentMarginBottom = 10 });
        var box = new VBoxContainer();
        AddChild(box);
        var bar = new HBoxContainer();
        box.AddChild(bar);
        _title = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        bar.AddChild(_title);
        bar.AddChild(MakeButton("◀ Previous 12", () => Open(_first > Count ? _first - Count : 1)));
        bar.AddChild(MakeButton("Next 12 ▶", () => Open(_first + Count)));
        bar.AddChild(MakeButton("Close", Close));
        var grid = new GridContainer { Columns = 4, SizeFlagsVertical = SizeFlags.ExpandFill,
            SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddChild(grid);
        for (int k = 0; k < Count; k++)
        {
            int index = k;
            var cell = new Button { SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill, ClipContents = true };
            cell.Pressed += () => { Editor.SetSeed(_seeds[index]); Close(); };
            var inner = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            inner.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, LayoutPresetMode.Minsize, 4);
            var image = new TextureRect
            {
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                SizeFlagsVertical = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore,
            };
            var label = new Label { HorizontalAlignment = HorizontalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore, ClipText = true };
            inner.AddChild(image);
            inner.AddChild(label);
            cell.AddChild(inner);
            grid.AddChild(cell);
            _cells.Add((image, label));
        }
    }

    static Button MakeButton(string text, Action pressed)
    {
        var b = new Button { Text = text };
        b.Pressed += pressed;
        return b;
    }

    public void Open(uint first)
    {
        if (Editor.Layout == null) return;
        _first = Math.Max(1u, first);
        Visible = true;
        int ticket = ++_ticket;
        string authored = Editor.Authored ? " (authored view)" : "";
        _title.Text = $"Seeds {_first} to {_first + Count - 1}{authored}: click one to edit at that seed";
        var palette = Editor.Palette;
        for (int k = 0; k < Count; k++)
        {
            int index = k;
            uint seed = _seeds[k] = _first + (uint)k;
            _cells[k].image.Texture = null;
            _cells[k].label.Text = $"seed {seed} · laying out…";
            _cells[k].label.RemoveThemeColorOverride("font_color");
            var (level, layout) = Editor.Inputs(seed);
            Editor.Background(() =>
            {
                var result = LevelGenerator.Generate(level, layout, Editor.Palette, Editor.Sets);
                var rgb = StageImages.Plan(result.World, palette, 2);
                return () => { if (ticket == _ticket && Visible) Show(index, seed, result, rgb); };
            });
        }
    }

    void Show(int index, uint seed, GenerationResult result, StageImages.Rgb rgb)
    {
        var plan = result.World.Plan;
        _cells[index].image.Texture = ImageTexture.CreateFromImage(
            Image.CreateFromData(rgb.Width, rgb.Height, false, Image.Format.Rgb8, rgb.Pixels));
        string turned = plan == null ? ""
            : $" · {plan.Turns}×90°{(plan.Mirrored ? " mirrored" : "")} · try {plan.Attempt + 1}";
        string issues = result.Issues.Count == 0 ? "ok" : $"{result.Issues.Count} issues";
        _cells[index].label.Text = $"seed {seed}{turned} · {issues}";
        _cells[index].label.AddThemeColorOverride("font_color",
            result.Issues.Count == 0 ? new Color(0.6f, 0.9f, 0.6f) : new Color(1f, 0.5f, 0.4f));
    }

    public void Close()
    {
        Visible = false;
        _ticket++;
    }
}
