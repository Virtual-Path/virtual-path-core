using System.Linq;
using Avalonia;
using Avalonia.Rendering;
using VirtualPathCore.Graphics.OpenGL;

namespace VirtualPathCore.Tests;

public class RendererInputTests
{
    [Fact]
    public void Renderer_ImplementsCustomHitTest_SoViewportReceivesPointerInput()
    {
        // Avalonia 12 only hit-tests controls that draw geometry or implement
        // ICustomHitTest; OpenGlControlBase draws via GL only. Without this the
        // viewport never receives orbit / zoom / picking / gizmo pointer events.
        Assert.Contains(typeof(ICustomHitTest), typeof(Renderer).GetInterfaces());
    }

    [Fact]
    public void Renderer_HitTest_AcceptsPointsInsideItsBounds()
    {
        var renderer = new Renderer { Width = 200, Height = 100 };
        renderer.Measure(new Size(200, 100));
        renderer.Arrange(new Rect(0, 0, 200, 100));

        Assert.True(renderer.HitTest(new Point(1, 1)));
        Assert.True(renderer.HitTest(new Point(100, 50)));
        Assert.False(renderer.HitTest(new Point(250, 50)));
        Assert.False(renderer.HitTest(new Point(50, -5)));
    }
}
