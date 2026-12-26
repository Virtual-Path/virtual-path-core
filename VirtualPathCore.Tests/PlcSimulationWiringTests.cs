using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace VirtualPathCore.Tests;

/// <summary>Static wiring checks for the PLC 3D simulation window: menu entry, handlers, renderer host and localization keys.</summary>
public class PlcSimulationWiringTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "VirtualPathCore", "Views")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Repository root not found.");
    }

    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { RepoRoot() }.Concat(parts).ToArray()));

    [Fact]
    public void ToolsMenu_EntryAndMainWindowHandler_OpenThePlcSimulationWindow()
    {
        string menu = Read("VirtualPathCore", "Views", "Components", "AppMenu.axaml");
        Assert.Contains("Header=\"{DynamicResource ToolPlcSimulation}\" Click=\"OpenPlcSimulation\"", menu);

        string menuCode = Read("VirtualPathCore", "Views", "Components", "AppMenu.axaml.cs");
        Assert.Contains("public event EventHandler<RoutedEventArgs>? PlcSimulationClicked;", menuCode);
        Assert.Contains("PlcSimulationClicked?.Invoke(this, e);", menuCode);

        string mainWindow = Read("VirtualPathCore", "Views", "MainWindow.axaml");
        Assert.Contains("PlcSimulationClicked=\"OpenPlcSimulation\"", mainWindow);

        string mainCode = Read("VirtualPathCore", "Views", "MainWindow.axaml.cs");
        Assert.Contains("private void OpenPlcSimulation(object? sender, RoutedEventArgs e)", mainCode);
        Assert.Contains("new PlcSimulationWindow()", mainCode);
    }

    [Fact]
    public void PlcSimulationWindow_HostsRendererAndRoutesAsyncWorkThroughSafeUiAction()
    {
        string xaml = Read("VirtualPathCore", "Views", "PlcSimulationWindow.axaml");
        Assert.Contains("<opengl:Renderer x:Name=\"PlcRenderer\"/>", xaml);
        Assert.Contains("Opened=\"OnPlcWindowOpened\"", xaml);
        Assert.Contains("Click=\"OnPlcRun\"", xaml);
        Assert.Contains("Click=\"OnPlcRefreshExamples\"", xaml);
        Assert.Contains("Click=\"OnPlcPlayPause\"", xaml);
        Assert.Contains("Click=\"OnPlcRestart\"", xaml);
        Assert.Contains("Click=\"OnPlcStepScan\"", xaml);
        Assert.Contains("ValueChanged=\"OnPlcTimelineChanged\"", xaml);
        Assert.Contains("SelectionChanged=\"OnPlcSpeedChanged\"", xaml);

        string code = Read("VirtualPathCore", "Views", "PlcSimulationWindow.axaml.cs");
        Assert.Contains("SafeUiAction.Run(() => LoadExamplesAsync(autoRun: true), OnPlcActionError)", code);
        Assert.Contains("SafeUiAction.Run(RunSelectedAsync, OnPlcActionError)", code);
        Assert.Contains("private void OnPlcWindowClosed(object? sender, EventArgs e)", code);
        Assert.Contains("private void OnPlcRendererLoaded()", code);
        Assert.DoesNotContain("async void", code);
        Assert.DoesNotContain(".Wait()", code);
    }

    [Fact]
    public void PlcLocalizationKeys_ExistInBothDictionaries()
    {
        string[] keys =
        {
            "ToolPlcSimulation", "PlcTitle", "PlcSubtitle", "PlcViewportBadge", "PlcNoScenario", "PlcEmptyHint",
            "PlcSourceHeader", "PlcServerUrl", "PlcExample", "PlcRefresh", "PlcRun", "PlcLoadingExamples",
            "PlcLoadingRun", "PlcLoadedFormat", "PlcLoadFailedPrefix", "PlcNoExamples", "PlcLiveHeader",
            "PlcDevicesHeader", "PlcOutputsHeader", "PlcNoDevices", "PlcKpiHeader", "PlcKpiEmpty", "PlcHintText",
            "PlcPlay", "PlcPause", "PlcPlayPauseA11y", "PlcRestart", "PlcStepScan", "PlcSpeed", "PlcTimeFormat",
            "PlcHudFormat"
        };
        foreach (string languageFile in new[] { "Strings.en.axaml", "Strings.zh-CN.axaml" })
        {
            XDocument doc = XDocument.Load(Path.Combine(RepoRoot(), "VirtualPathCore", "Resources", "Localization", languageFile));
            var entries = doc.Root!.Elements()
                .Where(e => e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) != null)
                .ToDictionary(
                    e => e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))!.Value,
                    e => e.Value,
                    StringComparer.Ordinal);
            var missing = keys.Where(k => !entries.TryGetValue(k, out string? value) || string.IsNullOrWhiteSpace(value)).ToList();
            Assert.True(missing.Count == 0, $"{languageFile} is missing PLC keys: {string.Join(", ", missing)}");
        }
    }
}
