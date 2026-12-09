using System.Reflection;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Styling;

/// <summary>
/// A type rule for an element that is not a control reaches the elements the application wrote, and stops
/// at the elements a control built for itself.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class TypeRuleBoundaryTests
{
    private const double MARK = 0.4375;

    private static StyleSheet MarkingSheet()
    {
        var sheet = new StyleSheet();
        sheet.Define<FrameworkElement>(new Style(typeof(FrameworkElement))
        {
            Setters = [Setter.Create(UIElement.OpacityProperty, MARK)],
        });
        return sheet;
    }

    private static bool IsMarked(FrameworkElement element)
        => element.GetStyleCascadeTrace(UIElement.OpacityProperty).HasStyleCandidate;

    private static IEnumerable<Type> PublicControls()
        => typeof(Control).Assembly.GetTypes()
            .Where(type => type.IsPublic
                && !type.IsAbstract
                && !type.IsGenericTypeDefinition
                && type.IsSubclassOf(typeof(Control))
                && type != typeof(Window)
                && type.GetConstructor(Type.EmptyTypes) != null)
            .OrderBy(type => type.Name, StringComparer.Ordinal);

    public static IEnumerable<object[]> Controls()
        => PublicControls().Select(type => new object[] { type });

    public static string ControlName(MethodInfo method, object[] data)
        => $"{method.Name}({((Type)data[0]).Name})";

    private static Window Show(Element content)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var window = HeadlessWindow.Create(400, 300);
        window.StyleSheet = MarkingSheet();
        window.Content = content;
        window.PerformLayout();
        return window;
    }

    private static List<string> Leaks(Element root, params FrameworkElement[] written)
    {
        var leaks = new List<string>();
        VisualTree.Visit(root, element =>
        {
            if (element is FrameworkElement framework and not Control &&
                !written.Contains(framework) &&
                IsMarked(framework))
            {
                leaks.Add($"{framework.GetType().Name} under {framework.Parent?.GetType().Name}");
            }
        });
        return leaks.Distinct().ToList();
    }

    [TestMethod]
    [DynamicData(nameof(Controls), DynamicDataDisplayName = nameof(ControlName))]
    public void ARuleDoesNotReachWhatAControlBuilt(Type controlType)
    {
        var control = (Control)Activator.CreateInstance(controlType)!;
        var window = Show(control);

        var leaks = Leaks(control);

        Assert.IsEmpty(leaks, $"{controlType.Name}: the rule reached {string.Join(", ", leaks)}");
        window.Close();
    }

    [TestMethod]
    public void ARuleReachesWhatTheApplicationWrote()
    {
        var text = new TextBlock { Text = "Written" };
        var panel = new StackPanel().Children(text);
        var window = Show(panel);

        Assert.IsTrue(IsMarked(text), "the rule did not reach a TextBlock the application wrote");
        Assert.IsTrue(IsMarked(panel), "the rule did not reach a panel the application wrote");
        window.Close();
    }

    [TestMethod]
    public void ARuleReachesContentTheApplicationGaveAControl()
    {
        var text = new TextBlock { Text = "Written" };
        var button = new Button { Content = text };
        var window = Show(button);

        Assert.IsTrue(IsMarked(text), "the rule did not reach content the application wrote");
        Assert.IsEmpty(Leaks(button, text));
        window.Close();
    }

    [TestMethod]
    public void ARuleDoesNotReachStringContent()
    {
        var button = new Button().Content("Text");
        var check = new CheckBox().Content("Text");
        var group = new GroupBox().Header("Header");
        var page = new TextBlock { Text = "Page" };
        var tabs = new TabControl();
        tabs.AddTab(new TabItem { Content = page }.Header("Tab"));
        var panel = new StackPanel().Children(button, check, group, tabs);
        var window = Show(panel);

        var leaks = Leaks(panel, panel, page);

        Assert.IsEmpty(leaks, $"the rule reached {string.Join(", ", leaks)}");
        window.Close();
    }

    [TestMethod]
    public void TextGivenAsAToolTipBelongsToTheElement()
    {
        var button = new Button().ToolTip("Tip");

        Assert.AreSame(button, (button.ToolTip as FrameworkElement)?.TemplatedParent);
    }

    [TestMethod]
    public void ARuleDoesNotReachAMessageBox()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var box = new MessageBoxWindow(
            "Message",
            PromptIconKind.Warning,
            MessageBoxWindow.ButtonsOkCancel,
            detail: "Detail");
        box.AttachBackend(new HeadlessWindowBackend());
        box.SetClientSizeDip(400, 300);
        box.StyleSheet = MarkingSheet();
        box.PerformLayout();

        // The window itself is the owner, so its own sheet is the one scope that reaches what it built.
        var marked = new List<FrameworkElement>();
        VisualTree.Visit(box, element =>
        {
            if (element is FrameworkElement framework and not Control && IsMarked(framework))
            {
                marked.Add(framework);
            }
        });
        Assert.IsNotEmpty(marked, "the window's own sheet did not reach what the window built");

        foreach (var element in marked)
        {
            Assert.IsNotNull(element.TemplatedParent, $"{element.GetType().Name} in the message box has no owner recorded");
        }

        box.Close();
    }

    [TestMethod]
    public void ARuleDoesNotReachItemsAControlBuilt()
    {
        var list = new ListBox();
        list.ItemsSource = ItemsView.Create(new[] { "One", "Two" });
        var combo = new ComboBox();
        combo.ItemsSource = ItemsView.Create(new[] { "One", "Two" });
        combo.SelectedIndex = 0;
        var panel = new StackPanel().Children(list, combo);
        var window = Show(panel);

        var leaks = Leaks(panel, panel);

        Assert.IsEmpty(leaks, $"the rule reached {string.Join(", ", leaks)}");
        window.Close();
    }

    [TestMethod]
    public void ASheetOnTheOwnerReachesWhatItBuilt()
    {
        var button = new Button().Content("Text");
        button.StyleSheet = MarkingSheet();
        var window = Show(button);

        var marked = new List<FrameworkElement>();
        VisualTree.Visit(button, element =>
        {
            if (element is FrameworkElement framework and not Control && IsMarked(framework))
            {
                marked.Add(framework);
            }
        });

        Assert.IsNotEmpty(marked, "a rule on the owner did not reach the text the owner built");
        window.Close();
    }
}
