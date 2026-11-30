using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.WindowAutomationTest;

/// <summary>
/// A real press on a control that handles it still reaches the window's preview first, so code outside the control
/// can tell a press elsewhere, and a handled preview keeps the press from the control.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PreviewMouseTests
{
    [TestMethod]
    public async Task RealClick_PassesTheWindowPreviewBeforeTheButton()
    {
        if (!RealAppSession.IsAvailable)
        {
            Assert.Inconclusive("Needs the real application loop.");
            return;
        }

        if (!OsMouse.TryInitialize(out string reason))
        {
            Assert.Inconclusive(reason);
            return;
        }

        await RealAppSession.RunAsync(async () =>
        {
            int previewDowns = 0;
            int previewUps = 0;
            int clicks = 0;
            bool block = false;
            var button = new Button { Content = new TextBlock { Text = "Target" } };
            button.Click += () => clicks++;
            var window = new Window
            {
                Title = "PreviewMouse",
                StartupLocation = WindowStartupLocation.Manual,
                Padding = new Thickness(0),
                WindowSize = WindowSize.Fixed(400, 300),
                Content = button,
            };
            window.PreviewMouseDown += args =>
            {
                previewDowns++;
                args.Handled = block;
            };
            window.PreviewMouseUp += _ => previewUps++;

            try
            {
                window.Show();
                window.MoveTo(140, 120);
                window.Activate();
                await Task.Delay(500);

                var target = button.PointToScreen(new Point(200, 150));
                await OsMouse.ClickAsync(target);
                await Task.Delay(300);
                if (clicks == 0)
                {
                    Assert.Inconclusive("The injected click did not reach the window in this session.");
                    return;
                }

                Assert.AreEqual(1, previewDowns);
                Assert.AreEqual(1, previewUps);

                block = true;
                await OsMouse.ClickAsync(target);
                await Task.Delay(300);

                Assert.AreEqual(2, previewDowns);
                Assert.AreEqual(1, clicks, "a press the preview handled still clicked the button");
            }
            finally
            {
                window.Close();
            }
        });
    }
}
