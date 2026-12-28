using System.Reflection;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

[TestClass]
[DoNotParallelize]
public sealed class RadioGroupTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FirstCheck_CreatesOneManagerAndEnforcesTheGroupScope(bool named)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var groups = typeof(Window).GetField("_radioGroups", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var window = HeadlessWindow.Create();
        string? name = named ? "shared" : null;
        var first = new RadioButton { GroupName = name };
        var sibling = new RadioButton { GroupName = name };
        var other = new RadioButton { GroupName = name };
        var panel = new StackPanel();
        panel.Add(first);
        panel.Add(sibling);
        var root = new StackPanel();
        root.Add(panel);
        root.Add(other);
        window.Content = root;
        window.PerformLayout();
        Assert.IsNull(groups.GetValue(window));

        first.IsChecked = true;
        var manager = groups.GetValue(window);
        Assert.IsNotNull(manager);
        sibling.IsChecked = true;
        Assert.IsFalse(first.IsChecked);
        Assert.IsTrue(sibling.IsChecked);
        other.IsChecked = true;
        Assert.AreEqual(!named, sibling.IsChecked);
        Assert.IsTrue(other.IsChecked);
        Assert.AreSame(manager, groups.GetValue(window));
        window.Close();
    }
}
