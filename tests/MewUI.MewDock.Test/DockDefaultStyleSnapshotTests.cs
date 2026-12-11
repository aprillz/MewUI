using System.Globalization;
using System.Runtime.CompilerServices;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.MewDock;
using Aprillz.MewUI.MewDock.Controls;

using static MewUI.MewDock.Test.DockTestSupport;

namespace MewUI.MewDock.Test;

/// <summary>
/// The values the default styles of the dock parts resolve to in a laid-out dock, kept as a file so a change of a
/// default style shows up as a difference. Set MEWUI_UPDATE_STYLE_SNAPSHOT=1 to write the file after an intended change.
/// </summary>
[TestClass]
public sealed class DockDefaultStyleSnapshotTests
{
    private const string SNAPSHOT_FILE = "DockDefaultStyleSnapshot.txt";
    private const string UPDATE_VARIABLE = "MEWUI_UPDATE_STYLE_SNAPSHOT";

    private const string LAYOUT = """
        {
          "borders": [ { "location": "left", "children": [
            { "type": "tab", "name": "Search", "component": "tool", "isDocument": false }
          ] } ],
          "layout": { "type": "row", "children": [
            { "type": "tabset", "children": [
              { "type": "tab", "name": "One", "component": "document" },
              { "type": "tab", "name": "Two", "component": "document" }
            ] },
            { "type": "tabset", "children": [
              { "type": "tab", "name": "Three", "component": "document" }
            ] }
          ]},
          "subLayouts": {
            "dock-right": {
              "type": "dock", "edge": "right", "size": 200, "dockRank": 0,
              "layout": { "type": "row", "children": [
                { "type": "tabset", "children": [
                  { "type": "tab", "name": "Explorer", "component": "tool", "isDocument": false },
                  { "type": "tab", "name": "Outline", "component": "tool", "isDocument": false }
                ] }
              ]}
            }
          }
        }
        """;

    [TestMethod]
    public void ResolvedValues_MatchTheSnapshot()
    {
        string actual = Write();
        string path = Path.Combine(SourceDirectory(), SNAPSHOT_FILE);
        if (Environment.GetEnvironmentVariable(UPDATE_VARIABLE) == "1")
        {
            File.WriteAllText(path, actual);
            return;
        }

        if (!File.Exists(path))
        {
            Assert.Inconclusive($"{path} is not available.");
        }

        string[] expectedLines = File.ReadAllText(path).Split('\n');
        string[] actualLines = actual.Split('\n');
        var differences = expectedLines.Except(actualLines).Select(static line => "- " + line)
            .Concat(actualLines.Except(expectedLines).Select(static line => "+ " + line))
            .Take(20)
            .ToArray();
        Assert.IsEmpty(differences, string.Join('\n', differences));
    }

    private static string SourceDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    private static string Write()
    {
        var manager = Load(LAYOUT);
        var activeGuide = new DockGuideButton(DockEdge.Top);
        activeGuide.SetActive(true);
        var overlayParts = new StackPanel();
        overlayParts.Add(new DockGuideButton(DockEdge.Left));
        overlayParts.Add(activeGuide);
        overlayParts.Add(new DockDropIndicator());
        overlayParts.Add(DockDragPreview.Build("Preview"));
        var root = new DockPanel { LastChildFill = true };
        root.Add(overlayParts.DockBottom());
        root.Add(manager);

        // Activated before the window lays out, so the first style resolution already sees the active group.
        Pane(manager, "One").Activate();
        DockWindow.Create(root);

        // One line per part and situation: the same kind of part in the same situation resolves the same values.
        var lines = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var element in Descendants(root).OfType<Control>())
        {
            string? situation = Situation(element);
            if (situation is not null)
            {
                lines.Add($"{PartName(element)} [{situation}] {Values(element)}");
            }
        }
        return string.Join('\n', lines) + "\n";
    }

    // The auto-hide strip and its tabs are internal subclasses that take the default style of the public part.
    private static string PartName(Control element)
    {
        var type = element.GetType();
        while (!type.IsPublic)
        {
            type = type.BaseType!;
        }
        return type.Name;
    }

    /// <summary>What decides the look of a dock part, or null for an element that is not one.</summary>
    private static string? Situation(Control element) => element switch
    {
        DockTabButton tab => Join(tab.IsDocument ? "document" : "tool", tab.IsSelected ? "selected" : null, tab.IsSelected && IsActiveGroup(tab.Pane) ? "active" : null),
        DockEdgeTabButton tab => Join(tab.Edge.ToString(), tab.IsSelected ? "selected" : null),
        DockTabStrip strip => Join(strip.IsDocument ? "document" : "tool", strip.Edge.ToString()),
        DockGroupView view => Join(view.IsDocument ? "document" : "tool", ReferenceEquals(view.Group, view.Group.ActivePane?.Group) && IsActiveGroup(view.Group.ActivePane) ? "active" : null),
        DockEdgeBar bar => Join(bar.Edge.ToString(), bar.IsExpanded ? "expanded" : null),
        DockCaption caption => Join(caption.IsAutoHidden ? "auto-hidden" : "docked"),
        DockSplitter splitter => Join(splitter.Orientation.ToString()),
        DockGlyphButton button => Join(button.Kind.ToString()),
        DockGuideButton guide => Join(guide.Edge.ToString()),
        DockDropIndicator => string.Empty,
        DockDragPreview => string.Empty,
        _ => null,
    };

    private static bool IsActiveGroup(DockPane? pane) => pane is not null && pane.IsActive;

    private static string Join(params string?[] parts) => string.Join(' ', parts.Where(static part => part is not null));

    private static string Values(Control element)
    {
        var values = new List<string>
        {
            "Background=" + element.Background,
            "BorderBrush=" + element.BorderBrush,
            "Foreground=" + element.Foreground,
            "BorderThickness=" + Number(element.BorderThickness),
            "CornerRadius=" + Number(element.CornerRadius),
            "Padding=" + element.Padding,
            "Margin=" + element.Margin,
            "MinWidth=" + Number(element.MinWidth),
            "MinHeight=" + Number(element.MinHeight),
            "Width=" + Number(element.Width),
            "Height=" + Number(element.Height),
            "HorizontalAlignment=" + element.HorizontalAlignment,
            "VerticalAlignment=" + element.VerticalAlignment,
        };
        if (element is DockTabStrip strip)
        {
            values.Add("Spacing=" + Number(strip.Spacing));
        }
        if (element is DockGroupView view)
        {
            values.Add("JoinsSelectedTab=" + view.JoinsSelectedTab);
        }
        return string.Join("; ", values);
    }

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
