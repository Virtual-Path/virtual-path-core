using System;
using System.Collections;
using System.Collections.Generic;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace VirtualPathCore.Helpers;

/// <summary>UI-free description of one entry in the expanded menu bar (see <see cref="MenuCloner.Capture"/>).</summary>
public sealed class MenuEntryModel
{
    public bool IsSeparator { get; init; }
    public bool IsHidden { get; init; }
    public string? Header { get; init; }
    public KeyGesture? InputGesture { get; init; }
    public ICommand? Command { get; init; }
    public object? CommandParameter { get; init; }
    public bool IsEnabled { get; init; } = true;
    /// <summary>The live source item (used to replay Click-handled entries); null for pure test models.</summary>
    public MenuItem? Source { get; init; }
    public List<MenuEntryModel> Children { get; } = new();
}

/// <summary>
/// Builds the collapsed hamburger menu from the expanded menu bar's live items so both modes share a single
/// definition: headers, commands, command parameters, enabled states, separators, input gestures and
/// click-handled actions are all cloned from the source <see cref="MenuItem"/> tree.
/// </summary>
public static class MenuCloner
{
    /// <summary>Capture the live expanded menu items into UI-free descriptors (hidden entries are dropped).</summary>
    public static List<MenuEntryModel> Capture(IEnumerable sourceItems)
    {
        var result = new List<MenuEntryModel>();
        foreach (var entry in sourceItems)
        {
            switch (entry)
            {
                case Separator:
                    result.Add(new MenuEntryModel { IsSeparator = true });
                    break;
                case MenuItem source:
                    if (!source.IsVisible) break;
                    var model = new MenuEntryModel
                    {
                        Header = source.Header as string,
                        InputGesture = source.InputGesture,
                        Command = source.Command,
                        CommandParameter = source.CommandParameter,
                        IsEnabled = source.IsEnabled,
                        Source = source
                    };
                    model.Children.AddRange(Capture(source.Items));
                    result.Add(model);
                    break;
            }
        }
        return result;
    }

    /// <summary>
    /// Map captured entries to target nodes (separators, items and their children in order) using the supplied
    /// factory. Hidden entries are skipped so the collapsed flyout never shows anything the menu bar hides.
    /// </summary>
    public static List<T> Map<T>(IEnumerable<MenuEntryModel> entries, Func<MenuEntryModel, T> create, Action<T, T> addChild) where T : class
    {
        var result = new List<T>();
        foreach (var entry in entries)
        {
            if (entry.IsHidden) continue;
            var node = create(entry);
            foreach (var child in Map(entry.Children, create, addChild))
                addChild(node, child);
            result.Add(node);
        }
        return result;
    }

    /// <summary>Replace <paramref name="target"/>'s items with clones of the live expanded menu.</summary>
    public static void Populate(IList target, IEnumerable sourceItems)
    {
        target.Clear();
        foreach (var node in Map(Capture(sourceItems), CreateControl, AddChild))
            target.Add(node);
    }

    private static Control CreateControl(MenuEntryModel entry)
    {
        if (entry.IsSeparator) return new Separator();
        var item = new MenuItem
        {
            Header = entry.Header,
            InputGesture = entry.InputGesture,
            Command = entry.Command,
            CommandParameter = entry.CommandParameter,
            IsEnabled = entry.IsEnabled
        };
        if (entry.Command == null && entry.Source != null)
        {
            // Click-handled entries (menu actions wired in AppMenu code-behind) replay the same Click event.
            var source = entry.Source;
            item.Click += (_, _) => source.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        return item;
    }

    private static void AddChild(Control parent, Control child)
    {
        if (parent is MenuItem menuItem)
            menuItem.Items.Add(child);
    }
}
