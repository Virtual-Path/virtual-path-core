using Avalonia.Controls;
using Avalonia.Input;

namespace VirtualPathCore.Helpers;

/// <summary>Which selection the Delete key (or Edit → Delete) should remove.</summary>
public enum DeleteTarget
{
    None,
    SceneSelection,
    PlantNode
}

/// <summary>
/// UI-free key routing rules for the main window. The window asks this policy whether it may act on a key
/// press, given what currently has keyboard focus, so typing and text-editing shortcuts inside editable
/// controls are never hijacked by scene shortcuts (undo, new/open, delete, gizmo keys, playback keys...).
/// </summary>
public static class KeyboardShortcutPolicy
{
    /// <summary>
    /// True when <paramref name="focusedElement"/> is an editable text control or lives inside one.
    /// <see cref="TextBox"/> covers <see cref="Controls.NumericBox"/> (which derives from TextBox) and the
    /// inner text boxes of composite controls.
    /// </summary>
    public static bool IsTextEditingTarget(object? focusedElement)
    {
        for (var current = focusedElement as Control; current != null; current = current.Parent as Control)
        {
            if (current is TextBox)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Decide whether the main window should process the key press. While an editable text control has focus,
    /// only the safe save shortcuts (Ctrl+S, Ctrl+Shift+S) pass through; typing keys, Delete, Esc, Space and
    /// text-editing shortcuts (Ctrl+Z / Ctrl+Y / Ctrl+A / Ctrl+N / Ctrl+O ...) stay with the text control.
    /// </summary>
    public static bool ShouldWindowHandle(Key key, KeyModifiers modifiers, bool isTextEditingTarget, bool isPlaybackMode)
    {
        bool control = (modifiers & KeyModifiers.Control) != 0;
        bool alt = (modifiers & KeyModifiers.Alt) != 0;
        bool meta = (modifiers & KeyModifiers.Meta) != 0;

        if (isTextEditingTarget)
        {
            if (!control || alt || meta || key != Key.S)
                return false;
            return modifiers == KeyModifiers.Control || modifiers == (KeyModifiers.Control | KeyModifiers.Shift);
        }

        if (isPlaybackMode)
        {
            // Playback: editing shortcuts are paused; Ctrl+S saves, unmodified keys drive playback / camera.
            if (modifiers == KeyModifiers.Control)
                return key == Key.S;
            return modifiers == KeyModifiers.None;
        }

        return true;
    }

    /// <summary>
    /// Route Delete consistently for the keyboard and the Edit menu: a selected plant node wins while the
    /// Plant tab is active (or focus is inside the plant tree), otherwise the scene selection is deleted.
    /// Playback mode never deletes anything.
    /// </summary>
    public static DeleteTarget ResolveDeleteTarget(bool isPlaybackMode, bool isPlantContext, bool hasPlantSelection, bool hasSceneSelection)
    {
        if (isPlaybackMode)
            return DeleteTarget.None;
        if (isPlantContext && hasPlantSelection)
            return DeleteTarget.PlantNode;
        return hasSceneSelection ? DeleteTarget.SceneSelection : DeleteTarget.None;
    }
}
