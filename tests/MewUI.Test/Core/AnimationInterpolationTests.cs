using System.Diagnostics;

using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Core;

/// <summary>
/// What a transition shows between its two values: colors mix in premultiplied alpha, the layout and
/// transform value types interpolate out of the box, and an easing that overshoots does not end the run.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class AnimationInterpolationTests
{
    [TestCleanup]
    public void Cleanup() => AnimationManager.Reset();

    [TestMethod]
    public void Color_FadingFromTransparent_KeepsTheOpaqueHue()
    {
        var transparentWhite = Color.FromArgb(0, 255, 255, 255);
        var opaqueBlack = Color.FromArgb(255, 0, 0, 0);

        var middle = Lerp.Color(transparentWhite, opaqueBlack, 0.5);

        Assert.AreEqual(128, middle.A);
        Assert.AreEqual(0, middle.R, "the transparent end contributes no color");
        Assert.AreEqual(0, middle.G);
        Assert.AreEqual(0, middle.B);
    }

    [TestMethod]
    public void Color_WithEqualAlpha_MixesPerChannel()
    {
        var from = Color.FromArgb(255, 0, 100, 200);
        var to = Color.FromArgb(255, 100, 200, 0);

        Assert.AreEqual(from.Lerp(to, 0.25), Lerp.Color(from, to, 0.25));
    }

    [TestMethod]
    public void LayoutAndTransformTypes_InterpolateByDefault()
    {
        Assert.IsTrue(TypeLerp.CanLerp(typeof(Vector)));
        Assert.IsTrue(TypeLerp.CanLerp(typeof(Size)));
        Assert.IsTrue(TypeLerp.CanLerp(typeof(Rect)));
        Assert.IsTrue(TypeLerp.CanLerp(typeof(CornerRadius)));
        Assert.IsTrue(TypeLerp.CanLerp(typeof(System.Numerics.Matrix3x2)));
        Assert.AreEqual(new CornerRadius(5, 10, 15, 20), Lerp.CornerRadius(new CornerRadius(0), new CornerRadius(10, 20, 30, 40), 0.5));
    }

    [TestMethod]
    public void Transition_WithOvershootingEasing_RunsItsWholeDuration()
    {
        AnimationManager.Reset();
        // Passes 1 at a quarter of the run, as a spring curve does, and settles at 1.
        static double Overshoot(double progress) => progress >= 1 ? 1 : 1 + Math.Sin(progress * Math.PI) * 0.5;
        var image = new Image
        {
            Transitions = [new Transition(UIElement.OpacityProperty, TimeSpan.FromMilliseconds(200), Overshoot)],
        };
        var root = new StackPanel();
        root.Add(image);
        var window = HeadlessWindow.Create();
        window.Content = root;
        window.PerformLayout();
        image.Opacity = 0.5;

        long start = Stopwatch.GetTimestamp();
        long millisecond = Stopwatch.Frequency / 1000;
        AnimationManager.Instance.UpdateAt(start);
        AnimationManager.Instance.UpdateAt(start + (100 * millisecond));

        Assert.AreEqual(1, AnimationManager.Instance.ActiveCount, "the run goes on past the eased value reaching 1");
        Assert.AreNotEqual(0.5, image.Opacity, "the overshoot is shown, not the target");

        AnimationManager.Instance.UpdateAt(start + (250 * millisecond));

        Assert.AreEqual(0, AnimationManager.Instance.ActiveCount);
        Assert.AreEqual(0.5, image.Opacity);
    }

    [TestMethod]
    public void Transition_StartedWhenThePreviousOneEnds_RunsToItsEnd()
    {
        AnimationManager.Reset();
        var border = new Border { Transitions = [Transition.Create(FrameworkElement.MinWidthProperty, 200)] };
        var window = HeadlessWindow.Create();
        window.Content = border;
        window.PerformLayout();
        border.MinWidth = 100;
        bool returned = false;
        border.AddPropertyBindingCallback(FrameworkElement.MinWidthProperty.Id, () =>
        {
            if (!returned && border.MinWidth == 100)
            {
                returned = true;
                border.MinWidth = 0;
            }
        });

        long start = Stopwatch.GetTimestamp();
        long millisecond = Stopwatch.Frequency / 1000;
        AnimationManager.Instance.UpdateAt(start);
        AnimationManager.Instance.UpdateAt(start + (250 * millisecond));
        Assert.IsTrue(returned);
        Assert.IsTrue(border.GetPropertyValueTrace(FrameworkElement.MinWidthProperty).IsAnimated);

        AnimationManager.Instance.UpdateAt(start + (300 * millisecond));
        AnimationManager.Instance.UpdateAt(start + (400 * millisecond));
        Assert.IsTrue(border.MinWidth is > 0 and < 100, $"half way back, at {border.MinWidth}");

        AnimationManager.Instance.UpdateAt(start + (600 * millisecond));
        Assert.AreEqual(0.0, border.MinWidth);
        Assert.AreEqual(0, AnimationManager.Instance.ActiveCount);
    }
}
