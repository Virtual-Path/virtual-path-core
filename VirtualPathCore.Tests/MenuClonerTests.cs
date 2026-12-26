using System.Collections.Generic;
using System.Linq;
using Avalonia.Input;
using VirtualPathCore.Helpers;

namespace VirtualPathCore.Tests;

/// <summary>UI-free tests for the single-source-of-truth mapping that powers the collapsed hamburger menu.</summary>
public class MenuClonerTests
{
    private sealed class TestNode
    {
        public MenuEntryModel Entry { get; }
        public List<TestNode> Children { get; } = new();
        public TestNode(MenuEntryModel entry) => Entry = entry;
    }

    private static List<TestNode> Map(IEnumerable<MenuEntryModel> entries)
        => MenuCloner.Map(entries, e => new TestNode(e), (parent, child) => parent.Children.Add(child));

    [Fact]
    public void Map_PreservesOrderSeparatorsNestingAndCopiesCommandsGesturesEnabledState()
    {
        int commandRuns = 0;
        var command = new CommunityToolkit.Mvvm.Input.RelayCommand<string>(_ => commandRuns++);
        var gesture = new KeyGesture(Key.N, KeyModifiers.Control);

        var newItem = new MenuEntryModel
        {
            Header = "New",
            InputGesture = gesture,
            Command = command,
            CommandParameter = "new",
            IsEnabled = true
        };
        var export = new MenuEntryModel { Header = "Export" };
        export.Children.Add(new MenuEntryModel { Header = "STL", Command = command, CommandParameter = "stl" });
        export.Children.Add(new MenuEntryModel { IsSeparator = true });
        export.Children.Add(new MenuEntryModel { Header = "Hidden child", IsHidden = true });
        export.Children.Add(new MenuEntryModel { Header = "OBJ", Command = command, CommandParameter = "obj" });

        var file = new MenuEntryModel { Header = "File" };
        file.Children.Add(newItem);
        file.Children.Add(export);
        file.Children.Add(new MenuEntryModel { Header = "Disabled", Command = command, IsEnabled = false });
        file.Children.Add(new MenuEntryModel { Header = "Action" }); // click-handled entry: no command

        var entries = new List<MenuEntryModel>
        {
            file,
            new() { IsSeparator = true },
            new() { Header = "Hidden top level", IsHidden = true },
            new() { Header = "Help" }
        };

        var mapped = Map(entries);

        // Top level: File, Separator, Help — hidden entries never reach the collapsed menu.
        Assert.Equal(3, mapped.Count);
        Assert.Equal("File", mapped[0].Entry.Header);
        Assert.True(mapped[1].Entry.IsSeparator);
        Assert.Equal("Help", mapped[2].Entry.Header);
        Assert.Empty(mapped[2].Children);

        var fileChildren = mapped[0].Children;
        Assert.Equal(4, fileChildren.Count);

        var newClone = fileChildren[0].Entry;
        Assert.Equal("New", newClone.Header);
        Assert.Same(command, newClone.Command);
        Assert.Equal("new", newClone.CommandParameter);
        Assert.Equal(gesture, newClone.InputGesture);
        Assert.True(newClone.IsEnabled);
        Assert.True(newClone.Command!.CanExecute(newClone.CommandParameter));
        newClone.Command.Execute(newClone.CommandParameter);
        Assert.Equal(1, commandRuns);

        var exportClone = fileChildren[1];
        Assert.Equal("Export", exportClone.Entry.Header);
        // STL, Separator, OBJ — the hidden child is dropped and separators stay in place.
        Assert.Equal(3, exportClone.Children.Count);
        Assert.Equal("STL", exportClone.Children[0].Entry.Header);
        Assert.True(exportClone.Children[1].Entry.IsSeparator);
        Assert.Equal("OBJ", exportClone.Children[2].Entry.Header);
        Assert.Same(command, exportClone.Children[2].Entry.Command);
        Assert.Equal("obj", exportClone.Children[2].Entry.CommandParameter);

        var disabledClone = fileChildren[2].Entry;
        Assert.Equal("Disabled", disabledClone.Header);
        Assert.False(disabledClone.IsEnabled);

        var actionClone = fileChildren[3].Entry;
        Assert.Equal("Action", actionClone.Header);
        Assert.Null(actionClone.Command);
    }

    [Fact]
    public void Map_ReadsTheLatestStateEveryTimeTheFlyoutIsRebuilt()
    {
        var command = new CommunityToolkit.Mvvm.Input.RelayCommand(() => { });
        var undo = new MenuEntryModel { Header = "Undo", Command = command, IsEnabled = true };
        var entries = new List<MenuEntryModel> { undo };

        var first = Map(entries);
        Assert.True(first.Single().Entry.IsEnabled);
        Assert.Equal("Undo", first.Single().Entry.Header);

        // The view model updates (history cleared, language switched, entry hidden): the next mapping matches.
        var updated = new List<MenuEntryModel>
        {
            new() { Header = "撤销", Command = command, IsEnabled = false },
            new() { IsHidden = true, Header = "Hidden" }
        };
        var second = Map(updated);
        var only = Assert.Single(second);
        Assert.False(only.Entry.IsEnabled);
        Assert.Equal("撤销", only.Entry.Header);
        Assert.Same(command, only.Entry.Command);
    }
}
