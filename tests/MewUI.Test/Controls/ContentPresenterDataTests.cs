using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// A presenter that shows no slot shows its own content: an element as it is, other data through the
/// content template or as text, with the view built once and bound again for each value.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ContentPresenterDataTests
{
    private sealed class CountingTemplate : IDataTemplate
    {
        public int Builds { get; private set; }

        public List<object?> Bound { get; } = [];

        public List<object?> Unbound { get; } = [];

        public FrameworkElement Build(TemplateContext context)
        {
            Builds++;
            return new TextBlock();
        }

        public void Bind(FrameworkElement view, object? item, int index, TemplateContext context)
        {
            Bound.Add(item);
            ((TextBlock)view).Text = $"<{item}>";
        }

        public void Unbind(FrameworkElement view, object? item, int index, TemplateContext context)
            => Unbound.Add(item);
    }

    private static Window Show(Element content)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var window = HeadlessWindow.Create(300, 200);
        window.Content = content;
        window.PerformLayout();
        return window;
    }

    private static Element? Shown(ContentPresenter presenter)
    {
        Element? shown = null;
        ((IVisualTreeHost)presenter).VisitChildren(child =>
        {
            shown = child;
            return true;
        });
        return shown;
    }

    [TestMethod]
    public void AnElementIsShownAsItIs()
    {
        var template = new CountingTemplate();
        var element = new Border();
        var presenter = new ContentPresenter { Content = element, ContentTemplate = template };
        var window = Show(presenter);

        Assert.AreSame(element, Shown(presenter));
        Assert.AreEqual(0, template.Builds, "an element went through the content template");
        window.Close();
    }

    [TestMethod]
    public void DataWithoutATemplateIsShownAsText()
    {
        var presenter = new ContentPresenter { Content = 42 };
        var window = Show(presenter);

        Assert.AreEqual("42", (Shown(presenter) as TextBlock)?.Text);

        var view = Shown(presenter);
        presenter.Content = "next";
        Assert.AreSame(view, Shown(presenter), "the text view was built again");
        Assert.AreEqual("next", ((TextBlock)view!).Text);
        window.Close();
    }

    [TestMethod]
    public void TheViewIsBuiltOnceAndBoundForEachValue()
    {
        var template = new CountingTemplate();
        var presenter = new ContentPresenter { ContentTemplate = template, Content = "one" };
        var window = Show(presenter);
        var view = Shown(presenter);
        Assert.AreEqual("<one>", (view as TextBlock)?.Text);

        presenter.Content = "two";

        Assert.AreEqual(1, template.Builds);
        Assert.AreSame(view, Shown(presenter));
        CollectionAssert.AreEqual(new object?[] { "one", "two" }, template.Bound);
        CollectionAssert.AreEqual(new object?[] { "one" }, template.Unbound);
        window.Close();
    }

    [TestMethod]
    public void NullUnbindsAndHidesTheViewAndTheNextValueReusesIt()
    {
        var template = new CountingTemplate();
        var presenter = new ContentPresenter { ContentTemplate = template, Content = "one" };
        var window = Show(presenter);
        var view = Shown(presenter);

        presenter.Content = null;
        Assert.IsNull(Shown(presenter), "the view stayed in the tree without data");
        CollectionAssert.AreEqual(new object?[] { "one" }, template.Unbound);

        presenter.Content = "two";
        Assert.AreSame(view, Shown(presenter), "the view was not reused");
        Assert.AreEqual(1, template.Builds);
        window.Close();
    }

    [TestMethod]
    public void ANewTemplateBuildsANewView()
    {
        var first = new CountingTemplate();
        var second = new CountingTemplate();
        var presenter = new ContentPresenter { ContentTemplate = first, Content = "one" };
        var window = Show(presenter);
        var view = Shown(presenter);

        presenter.ContentTemplate = second;

        Assert.AreNotSame(view, Shown(presenter));
        CollectionAssert.AreEqual(new object?[] { "one" }, first.Unbound);
        CollectionAssert.AreEqual(new object?[] { "one" }, second.Bound);
        window.Close();
    }

    [TestMethod]
    public void ASlotWinsOverTheContent()
    {
        var slot = new TextBlock { Text = "slot" };
        ContentPresenter? presenter = null;
        var owner = new ContentControl
        {
            Content = slot,
            Template = new DelegateControlTemplate<ContentControl>((control, context) =>
            {
                presenter = new ContentPresenter { Content = "data" };
                return presenter;
            }),
        };
        var window = Show(owner);

        Assert.AreSame(slot, Shown(presenter!), "the owner's default slot did not take the presenter");
        window.Close();
    }

    [TestMethod]
    public void AnOwnerWithoutADefaultSlotLeavesThePresenterToItsContent()
    {
        ContentPresenter? presenter = null;
        var owner = new ProgressBar
        {
            Value = 30,
            Template = new DelegateControlTemplate<ProgressBar>((control, context) =>
            {
                presenter = new ContentPresenter();
                context.Bind(presenter, ContentPresenter.ContentProperty, RangeBase.ValueProperty, static (double value) => (object?)value);
                return presenter;
            }),
        };
        var window = Show(owner);
        Assert.AreEqual("30", (Shown(presenter!) as TextBlock)?.Text);

        owner.Value = 45;
        Assert.AreEqual("45", (Shown(presenter!) as TextBlock)?.Text, "the bound content did not follow the owner");
        Assert.AreSame(owner, (Shown(presenter!) as FrameworkElement)?.TemplatedParent, "the built view does not belong to the control");
        window.Close();
    }
}
