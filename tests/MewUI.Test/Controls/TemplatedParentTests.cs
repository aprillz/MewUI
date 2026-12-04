using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.Test.Controls;

/// <summary>
/// <see cref="FrameworkElement.TemplatedParent"/> names the owner whose control template or data template built an
/// element, and stays null for content the application built.
/// </summary>
[TestClass]
public sealed class TemplatedParentTests
{
    [TestMethod]
    public void TemplateParts_RecordTheControl_AndProjectedContentDoesNot()
    {
        TextBlock? part = null;
        ContentPresenter? presenter = null;
        var content = new TextBlock { Text = "app" };
        var button = new Button
        {
            Content = content,
            Template = new DelegateControlTemplate<Button>((_, _) =>
            {
                part = new TextBlock { Text = "part" };
                presenter = new ContentPresenter();
                var panel = new StackPanel();
                panel.Add(part);
                panel.Add(presenter);
                return new Border { Child = panel };
            }),
        };

        button.Measure(new Size(200, 100));

        Assert.AreSame(button, part!.TemplatedParent);
        Assert.AreSame(button, presenter!.TemplatedParent);
        Assert.AreSame(presenter, content.Parent, "the content is projected through the presenter");
        Assert.IsNull(content.TemplatedParent);
        Assert.IsNull(button.TemplatedParent);
    }

    [TestMethod]
    public void ItemTemplateView_RecordsItsContainer()
    {
        var box = new ListBox
        {
            ItemsSource = ItemsView.Create(new[] { "a", "b", "c" }),
            ItemTemplate = new DelegateTemplate<object?>(
                build: _ => new TextBlock(),
                bind: (view, item, _, _) => ((TextBlock)view).Text = item as string ?? string.Empty),
            Width = 200,
            Height = 100,
        };
        box.Measure(new Size(200, 100));
        box.Arrange(new Rect(0, 0, 200, 100));

        int checkedViews = 0;
        box.VisitRealizedContainers((_, element) =>
        {
            var container = (ItemContainer)element;
            Assert.AreSame(container, ((FrameworkElement)container.Content!).TemplatedParent);
            Assert.IsNull(container.TemplatedParent);
            checkedViews++;
        });

        Assert.AreEqual(3, checkedViews);
    }
}
