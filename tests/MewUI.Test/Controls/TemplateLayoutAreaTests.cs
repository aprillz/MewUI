using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// Under a template, a control lays out its content in an element of the host part; a change the control
/// makes to its own layout reaches that element even when the template keeps its size.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class TemplateLayoutAreaTests
{
    private static DelegateControlTemplate<T> HostTemplate<T>(string part) where T : Control
        => new((_, ctx) =>
        {
            var host = new Border();
            ctx.Register(part, host);
            return host;
        });

    private static List<T> Find<T>(Element root) where T : Element
    {
        var found = new List<T>();
        VisualTree.Visit(root, element =>
        {
            if (element is T match)
            {
                found.Add(match);
            }
        });
        return found;
    }

    [TestMethod]
    public void ATemplatedCalendar_ShowsTheMonthItMovesTo()
    {
        // Selecting a date also shows its month, so the month in view is set after it.
        var calendar = new Calendar
        {
            SelectedDate = new DateTime(2027, 3, 10),
            DisplayDate = new DateTime(2026, 12, 1),
            Template = HostTemplate<Calendar>(Calendar.PART_VIEW_HOST),
        };
        var window = HeadlessWindow.Create(400, 400);
        window.Content = calendar;
        window.PerformLayout();
        var accent = calendar.ThemeInternal.Palette.Accent;
        Assert.AreEqual(0, Find<CalendarCell>(calendar).Count(cell => cell.Background == accent), "December does not show the selected day");

        calendar.DisplayDate = new DateTime(2027, 3, 1);
        window.PerformLayout();
        window.UpdateVisualStates();

        Assert.AreEqual(1, Find<CalendarCell>(calendar).Count(cell => cell.Background == accent));
    }

    [TestMethod]
    public void ATemplatedScrollViewer_MovesItsContentWithTheOffset()
    {
        var content = new Border { Height = 600 };
        var viewer = new ScrollViewer
        {
            Height = 120,
            VerticalScroll = ScrollMode.Auto,
            Content = content,
            Template = HostTemplate<ScrollViewer>(ScrollViewer.PART_CONTENT_HOST),
        };
        var window = HeadlessWindow.Create(300, 300);
        window.Content = viewer;
        window.PerformLayout();
        double top = content.Bounds.Y;

        viewer.SetScrollOffsets(0, 100);
        window.PerformLayout();

        Assert.AreEqual(top - 100, content.Bounds.Y, 0.5);
    }

    [TestMethod]
    public void ATemplatedMultiLineTextBox_ScrollsTextSetAfterLayout()
    {
        var memo = new MultiLineTextBox
        {
            Width = 300,
            Height = 100,
            Template = HostTemplate<MultiLineTextBox>(TextBase.PART_CONTENT_HOST),
        };
        var window = HeadlessWindow.Create(400, 300);
        window.Content = memo;
        window.PerformLayout();

        memo.Text = string.Join(Environment.NewLine, Enumerable.Range(1, 40).Select(line => $"Line {line}"));
        window.PerformLayout();
        window.SendMouseWheel(memo.CenterOf(), -120);
        window.PerformLayout();

        Assert.IsGreaterThan(0, memo.VerticalOffset);
    }
}
