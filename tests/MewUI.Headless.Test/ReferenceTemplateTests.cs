using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Headless;

namespace MewUI.Headless.Test;

/// <summary>
/// A template and style written against the public API alone draw the same pixels as the built-in ones,
/// in each state a pointer and the keyboard put a control in.
/// </summary>
[TestClass]
public sealed class ReferenceTemplateTests
{
    private const int WIDTH = 220;
    private const int HEIGHT = 90;

    private static readonly Color BACKGROUND = Color.FromArgb(255, 255, 255, 255);

    public enum ControlState
    {
        Rest,
        Hot,
        Pressed,
        Focused,
        Disabled,
    }

    public static IEnumerable<object[]> Cases()
    {
        foreach (string control in new[] { "DropDownButton", "SplitButton", "NumericUpDown", "CheckBox", "CheckBoxChecked", "RadioButton", "RadioButtonChecked" })
        {
            foreach (var state in Enum.GetValues<ControlState>())
            {
                foreach (uint dpi in new[] { 96u, 120u, 144u })
                {
                    yield return [control, state, dpi];
                }
            }
        }
    }

    private static Control Create(string control) => control switch
    {
        "DropDownButton" => new DropDownButton { Content = new TextBlock { Text = "Options" } },
        "SplitButton" => new SplitButton { Content = new TextBlock { Text = "Save" } },
        "NumericUpDown" => new NumericUpDown { Value = 12, Width = 120 },
        "CheckBox" => new CheckBox { Content = new TextBlock { Text = "Check" } },
        "CheckBoxChecked" => new CheckBox { Content = new TextBlock { Text = "Check" }, IsChecked = true },
        "RadioButton" => new RadioButton { Content = new TextBlock { Text = "Radio" } },
        "RadioButtonChecked" => new RadioButton { Content = new TextBlock { Text = "Radio" }, IsChecked = true },
        _ => throw new ArgumentOutOfRangeException(nameof(control)),
    };

    [TestMethod]
    [DynamicData(nameof(Cases))]
    public void AReferenceTemplateDrawsWhatTheBuiltInOneDraws(string control, ControlState state, uint dpi)
    {
        HeadlessTestHost.WithSession(new HeadlessOptions { Rendering = HeadlessRendering.Offscreen, Dpi = dpi }, session =>
        {
            var builtIn = Capture(session, control, state, sheet: null);
            var reference = Capture(session, control, state, ReferenceTemplates.CreateSheet());
            if (state != ControlState.Rest)
            {
                var rest = Capture(session, control, ControlState.Rest, sheet: null);
                Assert.IsTrue(Differ(rest, builtIn), $"{control} {state}: the state did not change what the built-in control draws");
            }

            int differing = 0;
            string first = "";
            for (int pixelY = 0; pixelY < builtIn.Height; pixelY++)
            {
                for (int pixelX = 0; pixelX < builtIn.Width; pixelX++)
                {
                    var expected = builtIn.GetPixel(pixelX, pixelY);
                    var actual = reference.GetPixel(pixelX, pixelY);
                    if (expected != actual)
                    {
                        if (differing == 0)
                        {
                            first = $"first at ({pixelX}, {pixelY}): built-in {expected}, reference {actual}";
                        }

                        differing++;
                    }
                }
            }

            Assert.AreEqual(0, differing, $"{control} {state} at {dpi} DPI: {differing} pixels differ; {first}");
        });
    }

    private static bool Differ(HeadlessFrame left, HeadlessFrame right)
    {
        for (int pixelY = 0; pixelY < left.Height; pixelY++)
        {
            for (int pixelX = 0; pixelX < left.Width; pixelX++)
            {
                if (left.GetPixel(pixelX, pixelY) != right.GetPixel(pixelX, pixelY))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static HeadlessFrame Capture(HeadlessSession session, string control, ControlState state, StyleSheet? sheet)
    {
        Control target = null!;
        var window = session.Run(() =>
        {
            target = Create(control);
            target.HorizontalAlignment = HorizontalAlignment.Left;
            target.VerticalAlignment = VerticalAlignment.Top;
            if (state == ControlState.Disabled)
            {
                target.IsEnabled = false;
            }

            var shown = new Window
            {
                WindowSize = WindowSize.Resizable(WIDTH, HEIGHT),
                Background = BACKGROUND,
                Padding = new Thickness(20),
                Content = target,
            };
            if (sheet != null)
            {
                shown.StyleSheet = sheet;
            }

            shown.Show();
            return shown;
        });
        session.RunJobs();

        var point = session.Run(() => new Point(target.Bounds.X + 12, target.Bounds.Y + (target.Bounds.Height / 2)));
        switch (state)
        {
            case ControlState.Hot:
                window.SendMouseMove(point);
                break;
            case ControlState.Pressed:
                window.SendMouseMove(point);
                window.SendMouseDown(point);
                break;
            case ControlState.Focused:
                session.Run(() =>
                {
                    window.Activate();
                    target.Focus();
                });
                break;
        }

        session.RunJobs();
        session.AdvanceTime(TimeSpan.FromSeconds(1));
        session.RunJobs();
        var frame = window.CaptureFrame();

        if (state == ControlState.Pressed)
        {
            window.SendMouseUp(new Point(WIDTH - 2, HEIGHT - 2));
        }

        session.Run(window.Close);
        session.RunJobs();
        return frame;
    }
}
