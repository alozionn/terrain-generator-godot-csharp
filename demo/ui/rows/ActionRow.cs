using Godot;
using Ocean;

namespace Terrain.Demo.UI;

public partial class ActionRow : Button, IParameterRow
{
    public void Bind(Parameter p)
    {
        Text = p.Label;
        Pressed += p.Invoke;
    }
}
