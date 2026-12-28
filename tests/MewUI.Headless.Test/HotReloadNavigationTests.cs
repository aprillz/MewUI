using System.Runtime.CompilerServices;

using Aprillz.MewUI;
using Aprillz.MewUI.Automation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.HotReload;

namespace MewUI.Headless.Test;

[TestClass]
[DoNotParallelize]
public sealed class HotReloadNavigationTests
{
    private static void Run(Func<NavigationView> create, Action<Window> test)
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            bool preview = Design.IsPreviewMode;
            var window = new Window { WindowSize = WindowSize.Fixed(640, 420) };
            try
            {
                Design.IsPreviewMode = true;
                window.Content = create();
                window.Show();
                window.PerformLayout();
                test(window);
            }
            finally
            {
                Design.IsPreviewMode = preview;
                window.Close();
            }
        });
    }

    private static NavigationView Reload(Window window, Func<NavigationView> create)
    {
        HotReloadState.Rebuild(window, () => window.Content = create());
        return (NavigationView)window.Content!;
    }

    private static T Open<T>(NavigationView nav, object item) where T : Element
    {
        nav.SelectedItem = item;
        Assert.AreEqual(item, nav.SelectedItem);
        return (T)nav.CurrentPageContent!;
    }

    private static NavigationView Menu(Func<string, Element> create)
    {
        var nav = new NavigationView().Items(new[] { "A", "B", "C" }, content: create);
        nav.SelectedIndex = 0;
        return nav;
    }

    [TestMethod]
    public void InactiveDraft_SurvivesRepeatedReloadsWithoutConstructingHiddenPages()
    {
        int created = 0;
        int changes = 0;
        NavigationView Build() => Menu(name =>
        {
            created++;
            var editor = new TextBox { Text = name };
            editor.TextChanged += _ => changes++;
            return editor;
        });

        Run(Build, window =>
        {
            var nav = (NavigationView)window.Content!;
            var edit = Open<TextBox>(nav, "B");
            edit.Text = "페이지 B";
            edit.Select(1, 2);
            var home = Open<TextBox>(nav, "A");
            home.Text = "홈";
            home.Focus();
            for (int i = 0; i < 4; i++)
            {
                nav = Reload(window, Build);
                Assert.AreEqual(i + 3, created);
                Assert.AreEqual("A", nav.SelectedItem);
                Assert.AreEqual("홈", ((TextBox)nav.CurrentPageContent!).Text);
                Assert.AreSame(nav.CurrentPageContent, window.FocusManager.FocusedElement);
            }

            string? observed = null;
            nav.SelectionChanged += _ => observed = ((TextBox)nav.CurrentPageContent!).Text;
            var next = Open<TextBox>(nav, "B");
            Assert.AreEqual("페이지 B", observed);
            Assert.AreEqual(("페이지 B", 1, 2), (next.Text, next.SelectionStart, next.SelectionLength));
            Assert.AreEqual(2, changes);
            next.Text = "updated";
            Open<TextBox>(nav, "C");
            Assert.AreEqual("updated", Open<TextBox>(nav, "B").Text);
            Assert.AreEqual(3, changes);
        });
    }

    [TestMethod]
    public void InactiveDraft_ProtectsChangedDefaultsNewBindingsAndChangedControlIds()
    {
        var bound = new ObservableValue<string>("from store");
        StackPanel Form(bool changed)
        {
            var renamed = new TextBox();
            AutomationProperties.SetAutomationId(renamed, changed ? "new" : "old");
            return new StackPanel().Children(
                new TextBox { Text = changed ? "new default" : "old default" },
                changed ? new TextBox().BindText(bound) : new TextBox(),
                renamed, new CheckBox(), new Slider { Maximum = changed ? 40 : 100 });
        }

        Run(() => Menu(_ => Form(false)), window =>
        {
            var nav = (NavigationView)window.Content!;
            var old = Open<StackPanel>(nav, "B").Children;
            for (int i = 0; i < 3; i++) ((TextBox)old[i]).Text = "draft";
            ((CheckBox)old[3]).IsChecked = true;
            ((Slider)old[4]).Value = 80;
            Open<StackPanel>(nav, "A");
            nav = Reload(window, () => Menu(_ => Form(true)));
            var next = Open<StackPanel>(nav, "B").Children;
            Assert.AreEqual("new default", ((TextBox)next[0]).Text);
            Assert.AreEqual("from store", ((TextBox)next[1]).Text);
            Assert.AreEqual("from store", bound.Value);
            Assert.AreEqual("", ((TextBox)next[2]).Text);
            Assert.IsTrue(((CheckBox)next[3]).IsChecked);
            Assert.AreEqual(40d, ((Slider)next[4]).Value);
        });
    }

    [TestMethod]
    public void ReplacingThePageFactory_DiscardsPendingEdits()
    {
        NavigationView Build() => Menu(_ => new TextBox());
        Run(Build, window =>
        {
            var nav = (NavigationView)window.Content!;
            Open<TextBox>(nav, "B").Text = "old page";
            nav.SelectedIndex = 0;
            nav = Reload(window, Build);
            nav.ContentSelector = _ => new TextBox();
            Assert.AreEqual("", Open<TextBox>(nav, "B").Text);
        });
    }

    [TestMethod]
    public void DeferredSelection_RestoresAReorderedListAndDoesNotReplayItsHandler()
    {
        int changes = 0;
        NavigationView Build(bool reversed) => Menu(_ =>
        {
            string[] rows = reversed ? ["blue", "red", "green"] : ["red", "green", "blue"];
            var list = new ListBox { ItemsSource = ItemsView.Create(rows) };
            list.SelectionChanged += _ => changes++;
            return list;
        });
        Run(() => Build(false), window =>
        {
            var nav = (NavigationView)window.Content!;
            Open<ListBox>(nav, "C").SelectedIndex = 2;
            nav.SelectedIndex = 0;
            nav = Reload(window, () => Build(true));
            var list = Open<ListBox>(nav, "C");
            Assert.AreEqual("blue", list.SelectedItem);
            Assert.AreEqual(0, list.SelectedIndex);
            Assert.AreEqual(1, changes);
        });
    }

    private sealed record Entry(int Id, string Name);

    [TestMethod]
    public void RenamedAndReorderedMenu_RestoresByKeyWithIndependentFooter()
    {
        NavigationView Build(bool change)
        {
            Entry[] rows = change ? [new(2, "New"), new(1, "Home")] : [new(1, "Home"), new(2, "Old")];
            var nav = new NavigationView()
                .Items(rows, content: _ => new TextBox(), keySelector: row => row.Id)
                .FooterItems(new[] { new Entry(2, "Footer") }, content: _ => new TextBox(), keySelector: row => row.Id);
            nav.SelectedItem = new Entry(1, "Home");
            return nav;
        }
        Run(() => Build(false), window =>
        {
            var nav = (NavigationView)window.Content!;
            Open<TextBox>(nav, new Entry(2, "Old")).Text = "body";
            Open<TextBox>(nav, new Entry(2, "Footer")).Text = "footer";
            Open<TextBox>(nav, new Entry(1, "Home"));
            nav = Reload(window, () => Build(true));
            Assert.AreEqual("footer", Open<TextBox>(nav, new Entry(2, "Footer")).Text);
            Assert.AreEqual("body", Open<TextBox>(nav, new Entry(2, "New")).Text);
        });
    }

    [TestMethod]
    [DataRow("removed")]
    [DataRow("duplicate")]
    [DataRow("header")]
    public void InvalidDestination_NeverRevivesADraftWhenTheKeyReturns(string kind)
    {
        NavigationView Build(string state)
        {
            Entry[] rows = state switch
            {
                "removed" => [new(1, "Home")],
                "duplicate" => [new(1, "Home"), new(2, "Notes"), new(2, "Other")],
                _ => [new(1, "Home"), new(2, "Notes")],
            };
            var nav = new NavigationView().Items(rows, content: _ => new TextBox(), keySelector: item => item.Id,
                kind: item => state == "header" && item.Id == 2 ? NavigationItemKind.Header : NavigationItemKind.Item);
            nav.SelectedIndex = 0;
            return nav;
        }
        Run(() => Build("original"), window =>
        {
            var nav = (NavigationView)window.Content!;
            Open<TextBox>(nav, new Entry(2, "Notes")).Text = "private";
            nav.SelectedIndex = 0;
            Reload(window, () => Build(kind));
            nav = Reload(window, () => Build("returned"));
            Assert.AreEqual("", Open<TextBox>(nav, new Entry(2, "Notes")).Text);
        });
    }

    [TestMethod]
    public void NewHomePage_RestoresItsOwnCachedDraftAndPreservesTheFormerHome()
    {
        NavigationView Build(int index)
        {
            var nav = Menu(_ => new TextBox());
            nav.SelectedIndex = index;
            return nav;
        }
        Run(() => Build(0), window =>
        {
            var nav = (NavigationView)window.Content!;
            Open<TextBox>(nav, "B").Text = "beta";
            Open<TextBox>(nav, "A").Text = "alpha";
            nav = Reload(window, () => Build(1));
            Assert.AreEqual("B", nav.SelectedItem);
            Assert.AreEqual("beta", ((TextBox)nav.CurrentPageContent!).Text);
            Assert.AreEqual("alpha", Open<TextBox>(nav, "A").Text);
        });
    }

    [TestMethod]
    public void NestedNavigation_DoesNotMixIdenticalPageNamesAcrossLevels()
    {
        NavigationView Build() => Menu(_ => Menu(_ => new TextBox()));
        Run(Build, window =>
        {
            var outer = (NavigationView)window.Content!;
            var inner = Open<NavigationView>(outer, "B");
            Open<TextBox>(inner, "C").Text = "B/C";
            Open<TextBox>(inner, "A").Text = "B/A";
            Open<TextBox>(Open<NavigationView>(outer, "A"), "C").Text = "A/C";
            outer = Reload(window, Build);
            Assert.AreEqual("A/C", Open<TextBox>(Open<NavigationView>(outer, "A"), "C").Text);
            inner = Open<NavigationView>(outer, "B");
            Assert.AreEqual("B/A", Open<TextBox>(inner, "A").Text);
            Assert.AreEqual("B/C", Open<TextBox>(inner, "C").Text);
        });
    }

    [TestMethod]
    public void UnopenedDraft_DoesNotKeepTheOriginalPageOrItsNavigationViewAlive()
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            var (root, editor, nav) = ReplaceAndReleasePage();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.IsFalse(editor.TryGetTarget(out _));
            Assert.IsFalse(nav.TryGetTarget(out _));
            Assert.AreEqual("draft", Open<TextBox>((NavigationView)root.Child!, "B").Text);
            GC.KeepAlive(root);
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Border, WeakReference<TextBox>, WeakReference<NavigationView>) ReplaceAndReleasePage()
    {
        var nav = Menu(_ => new TextBox());
        var root = new Border { Child = nav };
        HotReloadState.RecordDefaults(root);
        var editor = Open<TextBox>(nav, "B");
        HotReloadState.RecordDefaults(editor);
        editor.Text = "draft";
        nav.SelectedIndex = 0;
        HotReloadState.Rebuild(root, () => root.Child = Menu(_ => new TextBox()));
        return (root, new WeakReference<TextBox>(editor), new WeakReference<NavigationView>(nav));
    }
}
