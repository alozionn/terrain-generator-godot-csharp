using Godot;
using Ocean.Core.Parameters;

namespace Terrain.Demo.UI;

public partial class ActionRow : Button, IParameterRow
{
    public void Bind(Parameter p)
    {
        Text = p.Label;
        Pressed += p.Invoke;
    }
}
