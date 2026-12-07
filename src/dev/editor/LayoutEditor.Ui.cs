using Godot;

namespace Terrain;

/// <summary>
/// The editor's panels, toolbar and level picker.
/// </summary>
public partial class LayoutEditor
{
    void BuildUi()
    {
        var layer = new CanvasLayer { Layer = 5 };
        AddChild(layer);
        var root = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        root.AddThemeConstantOverride("separation", 0);
        layer.AddChild(root);

        var toolbar = new HBoxContainer();
        toolbar.AddThemeConstantOverride("separation", 6);
        root.AddChild(Panel(toolbar, new Vector2(0, 0)));
        _levels = new OptionButton { TooltipText = "Level to edit (its layout is what gets edited)" };
        _levels.ItemSelected += OnLevelPicked;
        toolbar.AddChild(_levels);
        _saveButton = ToolButton(toolbar, "Save", Save, "Write the layout back to its JSON (Ctrl+S)");
        ToolButton(toolbar, "Save as…", AskSaveAs, "Save the layout and a copy of the level under a new id");
        toolbar.AddChild(new VSeparator());
        ToolButton(toolbar, "Undo", Undo, "Ctrl+Z");
        ToolButton(toolbar, "Redo", Redo, "Ctrl+Shift+Z / Ctrl+Y");
        toolbar.AddChild(new VSeparator());
        toolbar.AddChild(new Label { Text = "Seed" });
        _seedBox = new SpinBox { MinValue = 1, MaxValue = uint.MaxValue, Step = 1, Rounded = true,
            CustomMinimumSize = new Vector2(110, 0), TooltipText = "[ and ] step the seed" };
        _seedBox.ValueChanged += v => SetSeed((uint)v);
        toolbar.AddChild(_seedBox);
        ToolButton(toolbar, "◀", () => SetSeed(Math.Max(1, Seed - 1)), "Previous seed ([)");
        ToolButton(toolbar, "▶", () => SetSeed(Seed + 1), "Next seed (])");
        ToolButton(toolbar, "Random", () => SetSeed(GD.Randi() % 100000 + 1), "A random seed");
        ToolButton(toolbar, "Seeds…", () => _sheet.Open(Seed), "Twelve seeds side by side");
        _authoredBox = new CheckBox { Text = "Authored",
            TooltipText = "Lay the plan out as authored: not turned or mirrored, no jitter" };
        _authoredBox.Toggled += SetAuthored;
        toolbar.AddChild(_authoredBox);
        toolbar.AddChild(new VSeparator());
        _mapButton = ToolButton(toolbar, "Map", () => Show3D(false), "Tab switches map and 3D");
        _3dButton = ToolButton(toolbar, "3D", () => Show3D(true),
            "Tab switches map and 3D; in 3D: RMB orbit, MMB pan, wheel zoom, R reroll, P palette, L lighting, G grid");
        _mapButton.ToggleMode = _3dButton.ToggleMode = true;
        _update3D = ToolButton(toolbar, "Update 3D", Build3D, "Lay the edited layout out in 3D again");
        toolbar.AddChild(new VSeparator());
        _status = new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true };
        toolbar.AddChild(_status);

        var body = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore };
        body.AddThemeConstantOverride("separation", 0);
        root.AddChild(body);
        var centre = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore };
        body.AddChild(centre);
        Map = new MapView { Editor = this };
        Map.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        centre.AddChild(Map);
        _sheet = new SeedSheet { Editor = this, Visible = false };
        _sheet.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        centre.AddChild(_sheet);

        _inspector = new Inspector { Editor = this, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _inspector.AddThemeConstantOverride("separation", 4);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var margin = new MarginContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        margin.AddThemeConstantOverride("margin_right", 10);
        margin.AddChild(_inspector);
        scroll.AddChild(margin);
        body.AddChild(Panel(scroll, new Vector2(430, 0)));

        _issues = new ItemList { CustomMinimumSize = new Vector2(0, 104),
            TooltipText = "Issues (red) and notes for this seed; click one to select what it names" };
        _issues.ItemSelected += OnIssueClicked;
        root.AddChild(Panel(_issues, Vector2.Zero));

        _sceneDialog = new FileDialog
        {
            FileMode = FileDialog.FileModeEnum.OpenFile, Access = FileDialog.AccessEnum.Resources,
                Title = "Choose a model or scene",
            CurrentDir = "res://assets", Filters = ["*.glb, *.gltf, *.tscn ; Models and scenes"],
        };
        _sceneDialog.FileSelected += path => _sceneChosen?.Invoke(path);
        AddChild(_sceneDialog);
    }

    static PanelContainer Panel(Control content, Vector2 minSize)
    {
        var panel = new PanelContainer { CustomMinimumSize = minSize };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.11f, 0.12f, 0.14f, 0.97f), ContentMarginLeft = 8, ContentMarginRight = 8,
                ContentMarginTop = 6, ContentMarginBottom = 6,
        });
        panel.AddChild(content);
        return panel;
    }

    static Button ToolButton(Container bar, string text, Action pressed, string tip)
    {
        var b = new Button { Text = text, TooltipText = tip };
        b.Pressed += pressed;
        bar.AddChild(b);
        return b;
    }

    void FillLevels()
    {
        _levels.Clear();
        _levelPaths.Clear();
        var files = DirAccess.GetFilesAt($"{DataRoot}/levels");
        foreach (var file in files.Where(f => f.EndsWith(".json", StringComparison.Ordinal)).Order())
        {
            _levelPaths.Add($"{DataRoot}/levels/{file}");
            _levels.AddItem(file[..^5]);
        }
        _levels.Select(_levelPaths.IndexOf(_levelPath));
    }

    void OnLevelPicked(long index)
    {
        string path = _levelPaths[(int)index];
        if (path == _levelPath) return;
        if (!Dirty) { Load(path); return; }
        _levels.Select(_levelPaths.IndexOf(_levelPath));
        string next = System.IO.Path.GetFileNameWithoutExtension(path);
        var ask = new ConfirmationDialog
        {
            Title = "Unsaved changes", DialogText = $"Drop the unsaved changes to '{Layout.Id}' and open '{next}'?",
        };
        ask.Confirmed += () => Load(path);
        AddChild(ask);
        ask.PopupCentered();
    }

    void AskSaveAs()
    {
        var ask = new ConfirmationDialog { Title = "Save as",
            DialogText = "New id for the layout and its level (lower-case, digits, _):" };
        var edit = new LineEdit { Text = Layout.Id + "_copy", CustomMinimumSize = new Vector2(320, 0) };
        ask.AddChild(edit);
        ask.RegisterTextEnter(edit);
        ask.Confirmed += () => SaveAs(edit.Text);
        AddChild(ask);
        ask.PopupCentered();
        edit.GrabFocus();
    }

    void UpdateTitle()
    {
        if (Level == null) return;
        _saveButton.Text = Dirty ? "Save *" : "Save";
        GetWindow().Title = $"Layout editor · {Level.Id}{(Dirty ? " *" : "")}";
    }
}
