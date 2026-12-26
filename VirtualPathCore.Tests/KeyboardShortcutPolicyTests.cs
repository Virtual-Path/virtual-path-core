using Avalonia.Controls;
using Avalonia.Input;
using VirtualPathCore.Controls;
using VirtualPathCore.Helpers;

namespace VirtualPathCore.Tests;

public class KeyboardShortcutPolicyTests
{
    // ---------- text editing detection ----------

    [Fact]
    public void IsTextEditingTarget_RecognisesTextBoxesAndNumericBoxes_ButNotOtherControls()
    {
        Assert.False(KeyboardShortcutPolicy.IsTextEditingTarget(null));
        Assert.False(KeyboardShortcutPolicy.IsTextEditingTarget(new Button()));
        Assert.False(KeyboardShortcutPolicy.IsTextEditingTarget(new Border()));
        Assert.True(KeyboardShortcutPolicy.IsTextEditingTarget(new TextBox()));
        Assert.True(KeyboardShortcutPolicy.IsTextEditingTarget(new NumericBox()));
    }

    // ---------- typing in a text box never triggers scene shortcuts ----------

    [Theory]
    [InlineData(Key.Z, KeyModifiers.None)]
    [InlineData(Key.Y, KeyModifiers.None)]
    [InlineData(Key.N, KeyModifiers.None)]
    [InlineData(Key.O, KeyModifiers.None)]
    [InlineData(Key.F, KeyModifiers.None)]
    [InlineData(Key.W, KeyModifiers.None)]
    [InlineData(Key.A, KeyModifiers.None)]
    [InlineData(Key.S, KeyModifiers.None)]
    [InlineData(Key.D, KeyModifiers.None)]
    [InlineData(Key.Q, KeyModifiers.None)]
    [InlineData(Key.E, KeyModifiers.None)]
    [InlineData(Key.X, KeyModifiers.None)]
    [InlineData(Key.M, KeyModifiers.None)]
    [InlineData(Key.D1, KeyModifiers.None)]
    [InlineData(Key.Delete, KeyModifiers.None)]
    [InlineData(Key.Space, KeyModifiers.None)]
    [InlineData(Key.Escape, KeyModifiers.None)]
    [InlineData(Key.OemPlus, KeyModifiers.None)]
    public void TextEditing_UnmodifiedKeys_AreNeverHandledByTheWindow(Key key, KeyModifiers modifiers)
    {
        Assert.False(KeyboardShortcutPolicy.ShouldWindowHandle(key, modifiers, isTextEditingTarget: true, isPlaybackMode: false));
        Assert.False(KeyboardShortcutPolicy.ShouldWindowHandle(key, modifiers, isTextEditingTarget: true, isPlaybackMode: true));
    }

    [Theory]
    [InlineData(Key.Z, KeyModifiers.Control)]
    [InlineData(Key.Y, KeyModifiers.Control)]
    [InlineData(Key.Z, KeyModifiers.Control | KeyModifiers.Shift)]
    [InlineData(Key.N, KeyModifiers.Control)]
    [InlineData(Key.O, KeyModifiers.Control)]
    [InlineData(Key.A, KeyModifiers.Control)]
    [InlineData(Key.X, KeyModifiers.Control)]
    [InlineData(Key.C, KeyModifiers.Control)]
    [InlineData(Key.V, KeyModifiers.Control)]
    [InlineData(Key.OemComma, KeyModifiers.Control)]
    public void TextEditing_CtrlShortcuts_StayWithTheTextBox(Key key, KeyModifiers modifiers)
    {
        // Ctrl+Z inside a station/tree text box must undo text, not the scene (and Ctrl+N/O must not open dialogs).
        Assert.False(KeyboardShortcutPolicy.ShouldWindowHandle(key, modifiers, isTextEditingTarget: true, isPlaybackMode: false));
        Assert.False(KeyboardShortcutPolicy.ShouldWindowHandle(key, modifiers, isTextEditingTarget: true, isPlaybackMode: true));
    }

    [Theory]
    [InlineData(Key.S, KeyModifiers.Control)]
    [InlineData(Key.S, KeyModifiers.Control | KeyModifiers.Shift)]
    public void TextEditing_SafeSaveShortcuts_PassThrough(Key key, KeyModifiers modifiers)
    {
        Assert.True(KeyboardShortcutPolicy.ShouldWindowHandle(key, modifiers, isTextEditingTarget: true, isPlaybackMode: false));
        Assert.True(KeyboardShortcutPolicy.ShouldWindowHandle(key, modifiers, isTextEditingTarget: true, isPlaybackMode: true));
    }

    // ---------- normal editing shortcuts ----------

    [Theory]
    [InlineData(Key.Z, KeyModifiers.Control, true)]
    [InlineData(Key.Y, KeyModifiers.Control, true)]
    [InlineData(Key.S, KeyModifiers.Control, true)]
    [InlineData(Key.Delete, KeyModifiers.None, true)]
    [InlineData(Key.F, KeyModifiers.None, true)]
    [InlineData(Key.Space, KeyModifiers.None, true)]
    // While editing, the window only acts on its known shortcuts; unknown chords are ignored by the switch.
    [InlineData(Key.Q, KeyModifiers.Alt, true)]
    public void EditingMode_WindowReceivesKeys_WhenNoTextControlHasFocus(Key key, KeyModifiers modifiers, bool expected)
    {
        Assert.Equal(expected, KeyboardShortcutPolicy.ShouldWindowHandle(key, modifiers, isTextEditingTarget: false, isPlaybackMode: false));
    }

    // ---------- playback mode ----------

    [Theory]
    [InlineData(Key.Space, KeyModifiers.None, true)]
    [InlineData(Key.Escape, KeyModifiers.None, true)]
    [InlineData(Key.F, KeyModifiers.None, true)]
    [InlineData(Key.W, KeyModifiers.None, true)]
    [InlineData(Key.S, KeyModifiers.Control, true)]
    [InlineData(Key.Z, KeyModifiers.Control, false)]
    [InlineData(Key.Y, KeyModifiers.Control, false)]
    [InlineData(Key.N, KeyModifiers.Control, false)]
    [InlineData(Key.O, KeyModifiers.Control, false)]
    [InlineData(Key.S, KeyModifiers.Control | KeyModifiers.Shift, false)]
    [InlineData(Key.OemComma, KeyModifiers.Control, false)]
    [InlineData(Key.Delete, KeyModifiers.Control, false)]
    public void PlaybackMode_OnlyPlaybackKeysAndSaveReachTheWindow(Key key, KeyModifiers modifiers, bool expected)
    {
        Assert.Equal(expected, KeyboardShortcutPolicy.ShouldWindowHandle(key, modifiers, isTextEditingTarget: false, isPlaybackMode: true));
    }

    // ---------- Delete routing ----------

    [Fact]
    public void ResolveDeleteTarget_PlaybackNeverDeletes()
    {
        Assert.Equal(DeleteTarget.None, KeyboardShortcutPolicy.ResolveDeleteTarget(true, true, true, true));
    }

    [Fact]
    public void ResolveDeleteTarget_PlantNodeWinsInPlantContext_ElseSceneSelection()
    {
        // Plant tree focused / Plant tab active with a plant node selected: delete the plant node.
        Assert.Equal(DeleteTarget.PlantNode, KeyboardShortcutPolicy.ResolveDeleteTarget(false, isPlantContext: true, hasPlantSelection: true, hasSceneSelection: false));
        Assert.Equal(DeleteTarget.PlantNode, KeyboardShortcutPolicy.ResolveDeleteTarget(false, isPlantContext: true, hasPlantSelection: true, hasSceneSelection: true));

        // Plant context but no plant selection: fall back to a scene selection when there is one.
        Assert.Equal(DeleteTarget.SceneSelection, KeyboardShortcutPolicy.ResolveDeleteTarget(false, isPlantContext: true, hasPlantSelection: false, hasSceneSelection: true));

        // Scene context: a plant selection is never deleted from the Scene tab.
        Assert.Equal(DeleteTarget.None, KeyboardShortcutPolicy.ResolveDeleteTarget(false, isPlantContext: false, hasPlantSelection: true, hasSceneSelection: false));
        Assert.Equal(DeleteTarget.SceneSelection, KeyboardShortcutPolicy.ResolveDeleteTarget(false, isPlantContext: false, hasPlantSelection: true, hasSceneSelection: true));

        // Nothing selected: no-op.
        Assert.Equal(DeleteTarget.None, KeyboardShortcutPolicy.ResolveDeleteTarget(false, isPlantContext: false, hasPlantSelection: false, hasSceneSelection: false));
    }
}
