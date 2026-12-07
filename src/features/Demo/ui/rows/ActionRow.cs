using Godot;
using Ocean;

namespace Terrain;

public partial class ActionRow : Button, IParameterRow
{
    public void Bind(Parameter p)
    {
        Text = p.Label;
        Pressed += p.Invoke;
    }
}
