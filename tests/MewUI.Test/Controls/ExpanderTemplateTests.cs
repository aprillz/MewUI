using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

[TestClass]
public sealed class ExpanderTemplateTests
{
    private static DelegateControlTemplate<Expander> PresenterTemplate()
        => new(static (owner, ctx) =>
        {
            var headerPresenter = new ContentPresenter { ContentSource = HeaderedContentControl.HeaderProperty };
            var contentPresenter = new ContentPresenter();
            ctx.Bind(contentPresenter, ContentPresenter.IsVisibleProperty, Expander.IsExpandedProperty);
            return new StackPanel().Children(headerPresenter, contentPresenter);
        });

    [TestMethod]
    public void TemplatedExpander_ProjectsHeaderAndContentThroughPresenters()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var header = new TextBlock { Text = "title" };
        var content = new Border();

        var window = HeadlessWindow.Create();
        var expander = new Expander { Header = header, Content = content, Template = PresenterTemplate() };
        window.Content = expander;
        window.PerformLayout();

        Assert.IsInstanceOfType<ContentPresenter>(header.Parent, "the header projects through its own presenter");
        Assert.IsInstanceOfType<ContentPresenter>(content.Parent, "the content projects through its own presenter");
        Assert.AreNotSame(header.Parent, content.Parent, "each slot lands in its own presenter");
        Assert.AreSame(expander, header.LogicalParent, "logical ownership of the header stays with the Expander");
        Assert.AreSame(expander, content.LogicalParent, "logical ownership of the content stays with the Expander");
    }

    [TestMethod]
    public void TemplatedExpander_ContentPresenterVisibilityFollowsIsExpanded()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var header = new TextBlock { Text = "title" };
        var content = new Border();

        var window = HeadlessWindow.Create();
        var expander = new Expander { Header = header, Content = content, Template = PresenterTemplate(), IsExpanded = true };
        window.Content = expander;
        window.PerformLayout();

        var contentPresenter = (ContentPresenter)content.Parent!;
        Assert.IsTrue(contentPresenter.IsVisible, "presenter starts visible while expanded");

        expander.IsExpanded = false;

        Assert.IsFalse(contentPresenter.IsVisible, "collapsing follows the ctx.Bind wiring in the template");
    }

    [TestMethod]
    public void ClearTemplate_RestoresExpanderOwnLayout()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var header = new TextBlock { Text = "title" };
        var content = new Border();

        var window = HeadlessWindow.Create();
        var expander = new Expander { Header = header, Content = content, Template = PresenterTemplate() };
        window.Content = expander;
        window.PerformLayout();

        Assert.IsInstanceOfType<ContentPresenter>(header.Parent);
        Assert.IsInstanceOfType<ContentPresenter>(content.Parent);

        expander.Template = null;
        window.PerformLayout();

        Assert.AreSame(expander, header.Parent, "without a template the Expander hosts the header directly again");
        Assert.AreSame(expander, content.Parent, "without a template the Expander hosts the content directly again");
        Assert.AreSame(expander, header.LogicalParent);
        Assert.AreSame(expander, content.LogicalParent);
    }

    [TestMethod]
    public void DefaultTemplate_HidesCollapsedContentAndTogglesFromTheHeaderRow()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var header = new TextBlock { Text = "title" };
        var content = new Border();
        var window = HeadlessWindow.Create();
        var expander = new Expander { Header = header, Content = content, IsExpanded = true };
        window.Content = expander;
        window.PerformLayout();

        Assert.IsTrue(expander.IsTemplateApplied, "the default style supplies the template");
        var contentPresenter = (ContentPresenter)content.Parent!;
        Assert.IsTrue(contentPresenter.IsVisible, "expanded content is shown");

        ToggleButton? toggle = null;
        VisualTree.Visit(expander, element =>
        {
            if (element is ToggleButton found)
            {
                toggle ??= found;
            }
        });
        Assert.IsNotNull(toggle, "the default template has a header toggle");
        Assert.IsTrue(toggle.IsChecked, "the header row starts checked while expanded");
        Assert.IsTrue(toggle.Bounds.Contains(header.Bounds.TopLeft), "the header sits in the toggle row");

        toggle.IsChecked = false;
        window.PerformLayout();

        Assert.IsFalse(expander.IsExpanded, "the header row collapses the expander");
        Assert.IsFalse(contentPresenter.IsVisible, "collapsed content is hidden");
    }

    private static DelegateControlTemplate<Expander> ToggleTemplate(ToggleButton toggle)
        => new((owner, ctx) =>
        {
            ctx.Register(Expander.PART_HEADER_TOGGLE, toggle);
            var contentPresenter = new ContentPresenter();
            ctx.Bind(contentPresenter, ContentPresenter.IsVisibleProperty, Expander.IsExpandedProperty);
            return new StackPanel().Children(toggle, contentPresenter);
        });

    [TestMethod]
    public void HeaderTogglePart_FollowsAndDrivesIsExpanded()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var toggle = new ToggleButton();
        var window = HeadlessWindow.Create();
        var expander = new Expander { Content = new Border(), IsExpanded = true, Template = ToggleTemplate(toggle) };
        window.Content = expander;
        window.PerformLayout();

        Assert.IsTrue(toggle.IsChecked, "the toggle part starts from the current IsExpanded");

        toggle.IsChecked = false;
        Assert.IsFalse(expander.IsExpanded, "unchecking the part collapses the expander");

        expander.IsExpanded = true;
        Assert.IsTrue(toggle.IsChecked, "expanding from code checks the part");
    }

    [TestMethod]
    public void ClearTemplate_DisconnectsHeaderTogglePart()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
            return;
        }

        var toggle = new ToggleButton();
        var window = HeadlessWindow.Create();
        var expander = new Expander { Content = new Border(), IsExpanded = true, Template = ToggleTemplate(toggle) };
        window.Content = expander;
        window.PerformLayout();

        expander.Template = null;
        window.PerformLayout();

        toggle.IsChecked = false;
        Assert.IsTrue(expander.IsExpanded, "a part from a discarded template no longer drives the expander");
    }
}
