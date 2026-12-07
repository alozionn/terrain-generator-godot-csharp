using Godot;

namespace Terrain;

/// <summary>
/// The row builders the sections use: headings, info, text, numbers, pairs, toggles and choices.
/// </summary>
public partial class Inspector
{
    void Heading(string text)
    {
        var l = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        l.AddThemeFontSizeOverride("font_size", 19);
        l.AddThemeColorOverride("font_color", Accent);
        AddChild(l);
    }

    void Sub(string text)
    {
        Gap();
        var l = new Label { Text = text };
        l.AddThemeFontSizeOverride("font_size", 15);
        l.AddThemeColorOverride("font_color", Accent);
        AddChild(l);
    }

    void Info(string text)
    {
        var l = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(380, 0) };
        l.AddThemeColorOverride("font_color", Dim);
        l.AddThemeFontSizeOverride("font_size", 13);
        AddChild(l);
    }

    void Gap() => AddChild(new Control { CustomMinimumSize = new Vector2(0, 6) });

    HBoxContainer Row(string label)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = label, CustomMinimumSize = new Vector2(150, 0) });
        AddChild(row);
        return row;
    }

    void Action(string text, Action pressed)
    {
        var b = new Button { Text = text, Alignment = HorizontalAlignment.Left, ClipText = true };
        b.Pressed += pressed;
        AddChild(b);
    }

    /// <param name="apply">False: call <paramref name="set"/> as is (it makes its own edit), instead of inside
    /// one.</param>
    LineEdit Text(string label, string value, Action<string> set, string key, bool rebuild = false, bool apply = true)
    {
        var edit = new LineEdit { Text = value ?? "", SizeFlagsHorizontal = SizeFlags.ExpandFill };
        string last = value ?? "";
        void Commit()
        {
            string v = edit.Text;
            if (v == last) return;
            last = v;
            if (apply) Editor.Edit(key, () => set(v), rebuild);
            else Callable.From(() => set(v)).CallDeferred();
        }
        edit.TextSubmitted += _ => Commit();
        edit.FocusExited += Commit;
        Row(label).AddChild(edit);
        return edit;
    }

    SpinBox Spin(double value, double min, double max, double step, Action<double> set, string key)
    {
        var spin = new SpinBox
        {
            MinValue = min, MaxValue = max, Step = step, CustomArrowStep = step, AllowGreater = true,
                AllowLesser = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill, SelectAllOnFocus = true,
        };
        spin.SetValueNoSignal(value);
        spin.ValueChanged += v => Editor.Edit(key, () => set(v));
        return spin;
    }

    void Float(string label, float value, Action<float> set, float min, float max, float step, string key) =>
        Row(label).AddChild(Spin(value, min, max, step, v => set((float)v), key));

    void Int(string label, int value, Action<int> set, int min, int max, string key) =>
        Row(label).AddChild(Spin(value, min, max, 1, v => set((int)Math.Round(v)), key));

    void Pair(string label, float[] value, Action<float[]> set, float min, float max, float step, string key)
    {
        var row = Row(label);
        var v = value is { Length: >= 2 } ? (float[])value.Clone() : [min, min];
        row.AddChild(Spin(v[0], min, max, step, x => { v[0] = (float)x; set((float[])v.Clone()); }, key));
        row.AddChild(Spin(v[^1], min, max, step, x => { v[^1] = (float)x; set((float[])v.Clone()); }, key));
    }

    void IntPair(string label, int[] value, Action<int[]> set, int min, int max, string key)
    {
        var row = Row(label);
        var v = value is { Length: >= 2 } ? (int[])value.Clone() : [min, min];
        row.AddChild(Spin(v[0], min, max, 1, x => { v[0] = (int)Math.Round(x); set((int[])v.Clone()); }, key));
        row.AddChild(Spin(v[^1], min, max, 1, x => { v[^1] = (int)Math.Round(x); set((int[])v.Clone()); }, key));
    }

    void Bool(string label, bool value, Action<bool> set, bool rebuild = false)
    {
        var box = new CheckBox { ButtonPressed = value };
        box.Toggled += on => Editor.Edit(null, () => set(on), rebuild);
        Row(label).AddChild(box);
    }

    void Choice(string label, string[] options, string value, Action<string> set, bool rebuild = false)
    {
        var list = options.ToList();
        if (!list.Contains(value ?? "")) list.Add(value ?? "");
        var pick = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill, ClipText = true };
        foreach (var o in list) pick.AddItem(o == "" ? "(none)" : o);
        pick.Selected = list.IndexOf(value ?? "");
        pick.ItemSelected += i => Editor.Edit(null, () => set(list[(int)i]), rebuild);
        Row(label).AddChild(pick);
    }

    void Enum<T>(string label, T value, Action<T> set, params T[] leaveOut) where T : struct, System.Enum
    {
        var values = System.Enum.GetValues<T>().Where(v => !leaveOut.Contains(v) || v.Equals(value)).ToArray();
        var pick = new OptionButton { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        foreach (var v in values) pick.AddItem(RoleName(v));
        pick.Selected = Array.IndexOf(values, value);
        pick.ItemSelected += i => Editor.Edit(null, () => set(values[(int)i]), true);
        Row(label).AddChild(pick);
    }

    static string RoleName<T>(T value) where T : struct, System.Enum => value.ToString().ToLowerInvariant();
}
