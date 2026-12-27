using System.Diagnostics;
using Aprillz.MewUI;
using Aprillz.MewUI.Animation;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// A template binding gives a part the owner's effective value at the binding tier, commits what the part commits
/// to the owner, writes other changes of the part back as a current value, and takes its value with it when the
/// template is released.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class TemplateBindingTests
{
    private const string PART_STYLE = "template-binding-part";

    private static readonly Color OWNER = Color.FromRgb(10, 20, 30);
    private static readonly Color STYLED = Color.FromRgb(200, 10, 30);
    private static readonly Color DIRECT = Color.FromRgb(10, 200, 30);

    private static Window Show(Element content, StyleSheet? sheet = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var window = HeadlessWindow.Create(300, 200);
        if (sheet != null)
        {
            window.StyleSheet = sheet;
        }

        window.Content = content;
        window.PerformLayout();
        return window;
    }

    private static StyleSheet PartSheet()
    {
        var sheet = new StyleSheet();
        sheet.Define(PART_STYLE, static () => new Style(typeof(Border))
        {
            Setters = [Setter.Create(Border.BackgroundProperty, STYLED)],
        });
        return sheet;
    }

    [TestMethod]
    public void TheOwnersInheritedValueIsRead()
    {
        Border? part = null;
        var owner = new ContentControl
        {
            Template = new DelegateControlTemplate<ContentControl>((control, context) =>
            {
                part = new Border();
                context.Bind(part, FrameworkElement.WidthProperty, TextElement.FontSizeProperty, static (double size) => size);
                return part;
            }),
        };
        var panel = new StackPanel().Children(owner);
        panel.SetValue(TextElement.FontSizeProperty, 31.0);

        var window = Show(panel);
        Assert.AreEqual(31, part!.Width, "the owner has no font size of its own; the binding reads the inherited one");

        panel.SetValue(TextElement.FontSizeProperty, 17.0);
        Assert.AreEqual(17, part.Width, "a change of the inherited value did not reach the part");
        window.Close();
    }

    [TestMethod]
    public void TheBoundValueOverridesThePartsStyle()
    {
        Border? part = null;
        var owner = new ContentControl
        {
            Background = OWNER,
            Template = new DelegateControlTemplate<ContentControl>((control, context) =>
            {
                part = new Border { StyleName = PART_STYLE };
                context.Bind(part, Control.BackgroundProperty);
                return part;
            }),
        };

        var window = Show(owner, PartSheet());

        Assert.AreEqual(OWNER, part!.Background);
        window.Close();
    }

    [TestMethod]
    public void AValueSetOnThePartOverridesTheBoundValue()
    {
        Border? part = null;
        var owner = new ContentControl
        {
            Background = OWNER,
            Template = new DelegateControlTemplate<ContentControl>((control, context) =>
            {
                part = new Border { Background = DIRECT };
                context.Bind(part, Control.BackgroundProperty);
                return part;
            }),
        };

        var window = Show(owner);
        Assert.AreEqual(DIRECT, part!.Background);

        owner.Background = STYLED;
        Assert.AreEqual(DIRECT, part.Background, "an owner change replaced the value set on the part");

        part.ClearLocalValue(Border.BackgroundProperty);
        Assert.AreEqual(STYLED, part.Background, "clearing the part's own value did not reveal the bound value");
        window.Close();
    }

    [TestMethod]
    public void ReleasingTheTemplateReturnsThePartToItsStyle()
    {
        Border? part = null;
        var owner = new ContentControl
        {
            Background = OWNER,
            Template = new DelegateControlTemplate<ContentControl>((control, context) =>
            {
                part = new Border { StyleName = PART_STYLE };
                context.Bind(part, Control.BackgroundProperty);
                return part;
            }),
        };
        var window = Show(owner, PartSheet());
        var released = part!;

        // The released part is kept in a tree so its style still resolves.
        owner.Template = null;
        owner.Content = released;
        window.PerformLayout();

        Assert.AreEqual(STYLED, released.Background, "the bound value stayed after the template was released");

        owner.Background = DIRECT;
        Assert.AreEqual(STYLED, released.Background, "a released binding still forwards");
        window.Close();
    }

    private static (ProgressBar Owner, Slider Part, Window Window) TwoWayValue()
    {
        Slider? part = null;
        var owner = new ProgressBar
        {
            Maximum = 100,
            Value = 10,
            Template = new DelegateControlTemplate<ProgressBar>((control, context) =>
            {
                part = new Slider { Maximum = 1000 };
                context.Bind(part, RangeBase.ValueProperty, BindingMode.TwoWay);
                return part;
            }),
        };

        var window = Show(owner);
        return (owner, part!, window);
    }

    [TestMethod]
    public void ATwoWayBindingWritesThePartsChangeBack()
    {
        var (owner, part, window) = TwoWayValue();
        Assert.AreEqual(10, part.Value);

        part.SetCurrentValue(RangeBase.ValueProperty, 30);
        Assert.AreEqual(30, owner.Value, "the part's change did not reach the owner");

        owner.Value = 55;
        Assert.AreEqual(55, part.Value, "the binding stopped following the owner after a write-back");
        window.Close();
    }

    [TestMethod]
    public void ThePartFollowsWhatTheOwnerKeptOfAWriteBack()
    {
        var (owner, part, window) = TwoWayValue();

        part.SetCurrentValue(RangeBase.ValueProperty, 400);

        Assert.AreEqual(100, owner.Value, "the owner did not coerce the value to its range");
        Assert.AreEqual(100, part.Value, "the part kept a value the owner rejected");
        window.Close();
    }

    [TestMethod]
    public void AWriteBackKeepsTheApplicationsBindingOnTheOwner()
    {
        var (owner, part, window) = TwoWayValue();
        var source = new ObservableValue<double>(20);
        owner.SetBinding(RangeBase.ValueProperty, source, BindingMode.OneWay);
        Assert.AreEqual(20, part.Value);

        part.SetCurrentValue(RangeBase.ValueProperty, 30);
        Assert.AreEqual(30, owner.Value);

        source.Value = 70;
        Assert.AreEqual(70, owner.Value, "the write-back replaced the application's binding");
        Assert.AreEqual(70, part.Value);
        window.Close();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void WhatThePartCommits_PassesThroughTheOwnersBinding(bool converted)
    {
        Slider? part = null;
        var owner = new ProgressBar
        {
            Maximum = 100,
            Template = new DelegateControlTemplate<ProgressBar>((control, context) =>
            {
                part = new Slider { Maximum = 1000 };
                if (converted)
                {
                    context.Bind(
                        part,
                        RangeBase.ValueProperty,
                        RangeBase.ValueProperty,
                        static (double value) => value * 2,
                        static value => value / 2,
                        BindingMode.TwoWay);
                }
                else
                {
                    context.Bind(part, RangeBase.ValueProperty, BindingMode.TwoWay);
                }

                return part;
            }),
        };
        int scale = converted ? 2 : 1;
        var source = new ObservableValue<double>(20);
        owner.SetBinding(RangeBase.ValueProperty, source, BindingMode.TwoWay);
        var window = Show(owner);

        part!.CommitFromAutomation(RangeBase.ValueProperty, 30.0 * scale);
        Assert.AreEqual((30, 30), (owner.Value, source.Value), "the value stopped at the owner");

        source.Value = 70;
        Assert.AreEqual((70, 70 * scale), (owner.Value, part.Value), "the commit replaced the application's binding");

        part.CommitFromAutomation(RangeBase.ValueProperty, 400.0);
        Assert.AreEqual((100, 100 * scale), (source.Value, part.Value), "the owner's range did not reach both ends");
        window.Close();
    }

    [TestMethod]
    public void WhatThePartCommits_KeepsAOneWayBindingOfTheOwner()
    {
        var (owner, part, window) = TwoWayValue();
        var source = new ObservableValue<double>(20);
        owner.SetBinding(RangeBase.ValueProperty, source, BindingMode.OneWay);

        part.CommitFromAutomation(RangeBase.ValueProperty, 30.0);
        Assert.AreEqual((30, 20), (owner.Value, source.Value));

        source.Value = 70;
        Assert.AreEqual((70, 70), (owner.Value, part.Value));
        window.Close();
    }

    [TestMethod]
    public void AChangeThePartDidNotCommit_StopsAtTheOwner()
    {
        var (owner, part, window) = TwoWayValue();
        var source = new ObservableValue<double>(20);
        owner.SetBinding(RangeBase.ValueProperty, source, BindingMode.TwoWay);

        part.SetCurrentValue(RangeBase.ValueProperty, 30);

        Assert.AreEqual((30, 20), (owner.Value, source.Value));
        window.Close();
    }

    [TestMethod]
    public void WhatAPartInsideAnotherPartCommits_PassesThroughBothTemplates()
    {
        Slider? inner = null;
        var owner = new ProgressBar
        {
            Maximum = 100,
            Template = new DelegateControlTemplate<ProgressBar>((control, context) =>
            {
                var middle = new ProgressBar
                {
                    Maximum = 100,
                    Template = new DelegateControlTemplate<ProgressBar>((_, innerContext) =>
                    {
                        inner = new Slider { Maximum = 100 };
                        innerContext.Bind(inner, RangeBase.ValueProperty, BindingMode.TwoWay);
                        return inner;
                    }),
                };
                context.Bind(middle, RangeBase.ValueProperty, BindingMode.TwoWay);
                return middle;
            }),
        };
        var source = new ObservableValue<double>(20);
        owner.SetBinding(RangeBase.ValueProperty, source, BindingMode.TwoWay);
        var window = Show(owner);
        Assert.AreEqual(20, inner!.Value);

        inner.CommitFromAutomation(RangeBase.ValueProperty, 30.0);

        Assert.AreEqual((30, 30), (owner.Value, source.Value));
        window.Close();
    }

    [TestMethod]
    public void ACommitThatCannotBeConvertedBack_IsReportedOnThePart()
    {
        Slider? part = null;
        var owner = new ProgressBar
        {
            Maximum = 100,
            Value = 10,
            Template = new DelegateControlTemplate<ProgressBar>((control, context) =>
            {
                part = new Slider { Maximum = 1000 };
                context.Bind(
                    part,
                    RangeBase.ValueProperty,
                    RangeBase.ValueProperty,
                    static (double value) => value,
                    static value => value > 50 ? throw new FormatException() : value,
                    BindingMode.TwoWay);
                return part;
            }),
        };
        var window = Show(owner);

        part!.CommitFromAutomation(RangeBase.ValueProperty, 60.0);
        Assert.AreEqual((10, 60), (owner.Value, part.Value), "the input is kept for the user to correct");
        Assert.AreEqual(BindingErrorStage.ConvertBack, part.GetBindingState(RangeBase.ValueProperty.Id)?.Error?.Stage);

        part.CommitFromAutomation(RangeBase.ValueProperty, 40.0);
        Assert.AreEqual(40, owner.Value);
        Assert.IsNull(part.GetBindingState(RangeBase.ValueProperty.Id)?.Error);
        window.Close();
    }

    [TestMethod]
    public void AnOwnerBoundToItsOwnPart_SettlesOnTheCommittedValue()
    {
        var (owner, part, window) = TwoWayValue();
        owner.SetBinding(RangeBase.ValueProperty, part, RangeBase.ValueProperty);

        part.CommitFromAutomation(RangeBase.ValueProperty, 30.0);

        Assert.AreEqual((30, 30), (owner.Value, part.Value));
        window.Close();
    }

    [TestMethod]
    [DataRow("owner")]
    [DataRow("commit")]
    [DataRow("current")]
    public void APartsTransition_DoesNotWriteItsStepsBack(string changedBy)
    {
        const int TRANSITION_MS = 200;
        Border? part = null;
        var owner = new ContentControl
        {
            MinWidth = 10,
            Template = new DelegateControlTemplate<ContentControl>((control, context) =>
            {
                part = new Border
                {
                    Transitions = [Transition.Create(FrameworkElement.MinWidthProperty, TRANSITION_MS, Easing.Linear)],
                };
                context.Bind(part, FrameworkElement.MinWidthProperty, BindingMode.TwoWay);
                return part;
            }),
        };
        var window = Show(owner);

        switch (changedBy)
        {
            case "owner":
                owner.MinWidth = 50;
                break;
            case "commit":
                part!.CommitFromAutomation(FrameworkElement.MinWidthProperty, 50.0);
                break;
            default:
                part!.SetCurrentValue(FrameworkElement.MinWidthProperty, 50.0);
                break;
        }

        long start = Stopwatch.GetTimestamp();
        AnimationManager.Instance.UpdateAt(start);
        AnimationManager.Instance.UpdateAt(start + TRANSITION_MS / 2 * Stopwatch.Frequency / 1000);
        Assert.AreEqual(50, owner.MinWidth, "a step of the transition reached the owner");
        Assert.AreEqual(30, part!.MinWidth, 3);

        AnimationManager.Instance.UpdateAt(start + TRANSITION_MS * 2 * Stopwatch.Frequency / 1000);
        Assert.AreEqual((50, 50), (owner.MinWidth, part.MinWidth));
        window.Close();
    }

    [TestMethod]
    public void AOneWayBindingDoesNotWriteBack()
    {
        Slider? part = null;
        var owner = new ProgressBar
        {
            Value = 10,
            Template = new DelegateControlTemplate<ProgressBar>((control, context) =>
            {
                part = new Slider();
                context.Bind(part, RangeBase.ValueProperty);
                return part;
            }),
        };
        var window = Show(owner);

        part!.SetCurrentValue(RangeBase.ValueProperty, 30);

        Assert.AreEqual(10, owner.Value);
        window.Close();
    }

    [TestMethod]
    public void AReadOnlyTargetIsRejected()
    {
        var owner = new ContentControl
        {
            Template = new DelegateControlTemplate<ContentControl>((control, context) =>
            {
                var part = new Button();
                context.Bind(part, Control.IsPressedProperty, UIElement.IsEnabledProperty);
                return part;
            }),
        };

        Assert.ThrowsExactly<InvalidOperationException>(() => Show(owner));
    }

    [TestMethod]
    public void AReadOnlySourceIsReadButNotWritten()
    {
        Border? part = null;
        var owner = new Button
        {
            Template = new DelegateControlTemplate<Button>((control, context) =>
            {
                part = new Border();
                context.Bind(part, UIElement.IsHitTestVisibleProperty, Control.IsPressedProperty);
                return part;
            }),
        };
        var window = Show(owner);
        Assert.IsFalse(part!.IsHitTestVisible);
        window.Close();

        var twoWay = new Button
        {
            Template = new DelegateControlTemplate<Button>((control, context) =>
            {
                var target = new Border();
                context.Bind(target, UIElement.IsHitTestVisibleProperty, Control.IsPressedProperty, BindingMode.TwoWay);
                return target;
            }),
        };
        Assert.ThrowsExactly<InvalidOperationException>(() => Show(twoWay));
    }

    [TestMethod]
    public void ATwoWayConversionNeedsTheWayBack()
    {
        var owner = new ContentControl
        {
            Template = new DelegateControlTemplate<ContentControl>((control, context) =>
            {
                var part = new Border();
                context.Bind(
                    part,
                    FrameworkElement.WidthProperty,
                    TextElement.FontSizeProperty,
                    static (double size) => size,
                    mode: BindingMode.TwoWay);
                return part;
            }),
        };

        Assert.ThrowsExactly<ArgumentException>(() => Show(owner));
    }
}
