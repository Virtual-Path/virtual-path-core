using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Services.UndoRedo;

namespace VirtualPathCore.Services.UndoRedo.Commands;

public class LightChangeCommand : IMergeableCommand
{
    private readonly Light _light;
    private readonly float _oldIntensity;
    private readonly Vector3D<float> _oldColor;

    private float _newIntensity;
    private Vector3D<float> _newColor;

    public string Description => $"Light {_light.Name}";
    public string MergeKey => $"light:{_light.GetHashCode()}";

    public LightChangeCommand(Light light,
        float oldIntensity, Vector3D<float> oldColor,
        float newIntensity, Vector3D<float> newColor)
    {
        _light = light;
        _oldIntensity = oldIntensity;
        _oldColor = oldColor;
        _newIntensity = newIntensity;
        _newColor = newColor;
    }

    public void Execute()
    {
        _light.Intensity = _newIntensity;
        _light.Color = _newColor;
    }

    public void Undo()
    {
        _light.Intensity = _oldIntensity;
        _light.Color = _oldColor;
    }

    public bool TryMerge(IUndoableCommand next)
    {
        if (next is not LightChangeCommand command || command._light != _light)
            return false;

        _newIntensity = command._newIntensity;
        _newColor = command._newColor;
        return true;
    }
}
