using System;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media.Transformation;
using Avalonia.Styling;

namespace VirtualPathCore.Services;

/// <summary>Subtle Apple-like fade/slide entrance for dialogs.</summary>
public static class UiMotion
{
    public static void AttachDialogEntrance(Window window)
    {
        try
        {
            window.Opacity = 0;
            window.Transitions = new Transitions
            {
                new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(170), Easing = new CubicEaseOut() }
            };
            window.Opened += (_, _) => window.Opacity = 1;
        }
        catch
        {
            window.Opacity = 1;
        }
    }
}
