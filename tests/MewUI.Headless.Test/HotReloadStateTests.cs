using Aprillz.MewUI;
using Aprillz.MewUI.Automation;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Headless;
using Aprillz.MewUI.HotReload;

namespace MewUI.Headless.Test;

[TestClass]
public sealed class HotReloadStateTests
{
    private static void Run(Func<Element> create, Action<Window> check)
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            var window = new Window { WindowSize = WindowSize.Fixed(420, 300), Content = create() };
            HotReloadState.RecordDefaults(window);
            try
            {
                window.Show();
                window.PerformLayout();
                check(window);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static TextBox Editor(string id, string text = "")
    {
        var editor = new TextBox { Text = text };
        AutomationProperties.SetAutomationId(editor, id);
        return editor;
    }

    [TestMethod]
    public void RepeatedEdits_KeepDraftFocusAndTypingUntilNewDefault()
    {
        int callbacks = 0;
        TextBox Create(string seed)
        {
            var edit = new TextBox { Text = seed };
            edit.TextChanged += _ => callbacks++;
            return edit;
        }

        Run(() => Create("seed"), window =>
        {
            var initial = (TextBox)window.Content!;
            Assert.IsTrue(initial.Focus());
            initial.SelectAll();
            window.SendTextInput("revised");
            initial.Select(1, 3);
            int before = callbacks;
            for (int i = 0; i < 3; i++)
            {
                HotReloadState.Rebuild(window, () => window.Content = Create("seed"));
                var current = (TextBox)window.Content!;
                Assert.AreNotSame(initial, current);
                Assert.AreEqual(("revised", 1, 3), (current.Text, current.SelectionStart, current.SelectionLength));
                Assert.AreSame(current, window.FocusManager.FocusedElement);
                Assert.AreEqual(before, callbacks);
            }
            window.SendTextInput("X");
            Assert.AreEqual("rXsed", ((TextBox)window.Content!).Text);
            Assert.AreEqual(before + 1, callbacks);

            HotReloadState.Rebuild(window, () => window.Content = Create("changed"));
            var changed = (TextBox)window.Content!;
            Assert.AreEqual("changed", changed.Text);
            changed.Text = "";
            HotReloadState.Rebuild(window, () => window.Content = Create("changed"));
            Assert.AreEqual("", ((TextBox)window.Content!).Text);
        });
    }

    [TestMethod]
    public void NamedEditors_FollowTheirIdAcrossSiblingReorderingAndInsertion()
    {
        TextBox name = null!, memo = null!;
        Run(() => new StackPanel().Children(name = Editor("name"), memo = Editor("memo")), window =>
        {
            name.Text = "Ada";
            memo.Text = "private";
            memo.Focus();
            var extra = Editor("extra");
            HotReloadState.Rebuild(window, () =>
                window.Content = new StackPanel().Children(extra, memo = Editor("memo"), name = Editor("name")));
            Assert.AreEqual(("Ada", "private", ""), (name.Text, memo.Text, extra.Text));
            Assert.AreSame(memo, window.FocusManager.FocusedElement);
        });
    }

    [TestMethod]
    [DataRow("", "", "")]
    [DataRow("a", "a", "a")]
    [DataRow("a", "b", "c")]
    public void AmbiguousOrReplacedEditors_DoNotReceiveDrafts(string oldId, string firstId, string secondId)
    {
        TextBox old = null!;
        Run(() => new StackPanel().Children(old = Editor(oldId)), window =>
        {
            old.Text = "private";
            old.Focus();
            var first = Editor(firstId);
            var second = Editor(secondId);
            HotReloadState.Rebuild(window, () => window.Content = new StackPanel().Children(first, second));
            Assert.AreEqual(("", ""), (first.Text, second.Text));
            Assert.AreNotSame(old, window.FocusManager.FocusedElement);
        });
    }

    [TestMethod]
    public void UnnamedEditors_SurviveUnrelatedSiblingsAndDoNotCrossContainers()
    {
        TextBox left = null!, right = null!;
        Element Create() => new StackPanel().Children(
            new Border { Child = left = new TextBox() }, new Border { Child = right = new TextBox() });
        Run(Create, window =>
        {
            left.Text = "left";
            right.Text = "right";
            HotReloadState.Rebuild(window, () => window.Content = new StackPanel().Children(
                new TextBlock { Text = "new caption" },
                new Border { Child = left = new TextBox() }, new Border { Child = right = new TextBox() }));
            Assert.AreEqual(("left", "right"), (left.Text, right.Text));
        });
    }

    [TestMethod]
    public void SliderCheckBoxToggleAndExpander_RestoreWithoutReportingUserChanges()
    {
        int events = 0;
        CheckBox check = null!;
        ToggleSwitch toggle = null!;
        Slider slider = null!;
        Expander expander = null!;
        Element Create()
        {
            check = new CheckBox { IsThreeState = true };
            toggle = new ToggleSwitch();
            slider = new Slider { Maximum = 100, Value = 5 };
            expander = new Expander { IsExpanded = true };
            check.CheckedChanged += _ => events++;
            toggle.CheckedChanged += _ => events++;
            slider.ValueChanged += _ => events++;
            expander.ExpandedChanged += _ => events++;
            return new StackPanel().Children(check, toggle, slider, expander);
        }
        Run(Create, window =>
        {
            check.IsChecked = null;
            toggle.IsChecked = true;
            slider.Value = 44;
            expander.IsExpanded = false;
            int before = events;
            HotReloadState.Rebuild(window, () => window.Content = Create());
            Assert.IsNull(check.IsChecked);
            Assert.IsTrue(toggle.IsChecked);
            Assert.AreEqual(44d, slider.Value);
            Assert.IsFalse(expander.IsExpanded);
            Assert.AreEqual(before, events);
            slider.Value = 45;
            Assert.AreEqual(before + 1, events);
        });
    }

    [TestMethod]
    public void NewValuesBindingsAndRangeLimits_WinOverLiveValues()
    {
        var source = new ObservableValue<bool>(false);
        ToggleButton toggle = null!;
        Slider slider = null!;
        NumericUpDown number = null!;
        Element Create(double max, double initial)
        {
            toggle = new ToggleButton();
            slider = new Slider { Maximum = max };
            number = new NumericUpDown { Maximum = 100, Value = initial };
            return new StackPanel().Children(toggle, slider, number);
        }
        Run(() => Create(100, 10), window =>
        {
            toggle.IsChecked = true;
            slider.Value = 80;
            number.Value = 25;
            HotReloadState.Rebuild(window, () =>
            {
                window.Content = Create(50, 35);
                toggle.SetBinding(ToggleBase.IsCheckedProperty, source);
            });
            Assert.IsFalse(toggle.IsChecked);
            Assert.IsFalse(source.Value);
            Assert.AreEqual(50d, slider.Value);
            Assert.AreEqual(35d, number.Value);
            source.Value = true;
            Assert.IsTrue(toggle.IsChecked);
        });
    }

    [TestMethod]
    public void TabReorder_KeepsSelectedPageAndBothEditorDrafts()
    {
        TextBox first = null!, second = null!;
        int notifications = 0;
        TabControl Build(bool reverse)
        {
            first = new TextBox();
            second = new TextBox();
            var tabs = reverse
                ? new TabControl().Tab("two", second).Tab("one", first)
                : new TabControl().Tab("one", first).Tab("two", second);
            tabs.SelectionChanged += _ => notifications++;
            return tabs;
        }

        Run(() => Build(false), window =>
        {
            first.Text = "A";
            ((TabControl)window.Content!).SelectedIndex = 1;
            second.Text = "B";
            int before = notifications;
            HotReloadState.Rebuild(window, () => window.Content = Build(true));
            Assert.AreEqual(0, ((TabControl)window.Content!).SelectedIndex);
            Assert.AreEqual(("A", "B"), (first.Text, second.Text));
            Assert.AreEqual(before, notifications);
        });
    }

    [TestMethod]
    public void ListAndCombo_RestoreSelectionWithoutReplayingHandlers()
    {
        int events = 0;
        ListBox list = null!;
        ComboBox combo = null!;
        Element Create()
        {
            list = new ListBox { ItemsSource = ItemsView.Create(new[] { "one", "two" }) };
            combo = new ComboBox().Items("red", "blue");
            list.SelectionChanged += _ => events++;
            list.SelectedIndicesChanged += () => events++;
            combo.SelectionChanged += _ => events++;
            return new StackPanel().Children(list, combo);
        }
        Run(Create, window =>
        {
            list.SelectedIndex = combo.SelectedIndex = 1;
            int before = events;
            HotReloadState.Rebuild(window, () => window.Content = Create());
            Assert.AreEqual(("two", "blue"), (list.SelectedText, combo.SelectedText));
            Assert.AreEqual(before, events);
        });
    }

    [TestMethod]
    public void ScrollViewer_RestoresAfterLayoutAndClampsWhenContentShrinks()
    {
        ScrollViewer Create(double size) => new()
        {
            HorizontalScroll = ScrollMode.Auto,
            Content = new Border { Width = size, Height = size },
        };
        Run(() => Create(1300), window =>
        {
            ((ScrollViewer)window.Content!).SetScrollOffsets(80, 440);
            window.PerformLayout();
            HotReloadState.Rebuild(window, () => window.Content = Create(1300));
            var restored = (ScrollViewer)window.Content!;
            Assert.AreEqual((80d, 440d), (restored.HorizontalOffset, restored.VerticalOffset));
            HotReloadState.Rebuild(window, () => window.Content = Create(100));
            var smaller = (ScrollViewer)window.Content!;
            Assert.AreEqual((0d, 0d), (smaller.HorizontalOffset, smaller.VerticalOffset));
        });
    }

    [TestMethod]
    public void MultiLineEditor_RetainsScrolledDraftAndSelection()
    {
        Run(() => new MultiLineTextBox(), window =>
        {
            var old = (MultiLineTextBox)window.Content!;
            old.Text = string.Join("\n", Enumerable.Range(1, 200));
            old.Select(3, 5);
            window.PerformLayout();
            old.RestoreScrollOffset(new Point(0, 260));
            window.PerformLayout();
            Assert.IsGreaterThan(0d, old.VerticalOffset);
            double offset = old.VerticalOffset;
            HotReloadState.Rebuild(window, () => window.Content = new MultiLineTextBox());
            window.PerformLayout();
            var restored = (MultiLineTextBox)window.Content!;
            Assert.AreEqual((old.Text, 3, 5), (restored.Text, restored.SelectionStart, restored.SelectionLength));
            Assert.AreEqual(offset, restored.VerticalOffset, 1);
        });
    }

    [TestMethod]
    public void KeySelectorFailure_DoesNotLoseSiblingDraftOrBlockNewCode()
    {
        var editor = new TextBox();
        bool failing = false;
        var list = new ListBox
        {
            ItemsSource = ItemsView.Create(new[] { "a", "b" }, item => item,
                item => failing ? throw new InvalidOperationException("key failed") : item),
        };
        Run(() => new StackPanel().Children(list, editor), window =>
        {
            list.SelectedIndex = 1;
            editor.Text = "kept";
            failing = true;
            var next = new TextBox();
            HotReloadState.Rebuild(window, () =>
                window.Content = new StackPanel().Children(new TextBlock { Text = "new" }, next));
            Assert.AreEqual("kept", next.Text);
        });
    }

    [TestMethod]
    public void VirtualizedList_RestoresOffsetAndAnOffscreenSelectionIndependently()
    {
        var items = Enumerable.Range(0, 200).Select(i => $"row {i}").ToArray();
        ListBox Create() => new() { ItemsSource = ItemsView.Create(items) };
        Run(Create, window =>
        {
            var list = (ListBox)window.Content!;
            list.SelectedIndex = 1;
            list.ScrollHost.SetScrollOffsets(0, 500);
            window.PerformLayout();
            double offset = list.VerticalOffset;
            Assert.IsGreaterThan(0d, offset);
            HotReloadState.Rebuild(window, () => window.Content = Create());
            window.PerformLayout();
            var restored = (ListBox)window.Content!;
            Assert.AreEqual(1, restored.SelectedIndex);
            Assert.AreEqual(offset, restored.VerticalOffset, 1);
        });
    }

    [TestMethod]
    public void ActiveNavigationPage_RestoresLateEditorAndDoesNotReplaySelection()
    {
        int events = 0;
        NavigationView Create()
        {
            var nav = new NavigationView().Items(new[] { "first", "second" }, content: _ => new TextBox());
            nav.SelectedIndex = 0;
            nav.SelectionChanged += _ => events++;
            return nav;
        }

        Run(Create, window =>
        {
            var oldMode = Design.IsPreviewMode;
            Design.IsPreviewMode = true;
            try
            {
                var nav = (NavigationView)window.Content!;
                nav.SelectedIndex = 1;
                ((TextBox)nav.CurrentPageContent!).Text = "second page draft";
                int before = events;
                HotReloadState.Rebuild(window, () => window.Content = Create());
                var restored = (NavigationView)window.Content!;
                Assert.AreEqual(1, restored.SelectedIndex);
                Assert.AreEqual(before, events);
                Assert.AreEqual("second page draft", ((TextBox)restored.CurrentPageContent!).Text);
                restored.SelectedIndex = 0;
                Assert.AreEqual("", ((TextBox)restored.CurrentPageContent!).Text);
            }
            finally
            {
                Design.IsPreviewMode = oldMode;
            }
        });
    }

    [TestMethod]
    public void PreviewBuildCallbackAndUserControl_TransferStateThroughBothBuildOwners()
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            var oldMode = Design.IsPreviewMode;
            Design.IsPreviewMode = true;
            var window = new Window();
            try
            {
                window.Build(w => w.Content = new LazyEditor());
                window.Show();
                window.PerformLayout();
                var child = (LazyEditor)window.Content!;
                ((TextBox)child.Content!).Text = "preview";
                MewUiHotReload.Rebuild(child);
                Assert.AreEqual(2, child.Builds);
                Assert.AreEqual("preview", ((TextBox)child.Content!).Text);
                MewUiHotReload.Rebuild(window);
                var replacement = (LazyEditor)window.Content!;
                Assert.AreNotSame(child, replacement);
                Assert.AreEqual("preview", ((TextBox)replacement.Content!).Text);
            }
            finally
            {
                Design.IsPreviewMode = oldMode;
                window.Close();
            }
        });
    }

    [TestMethod]
    public void ReusedInstance_KeepsItsUndoStackAndExplicitNewFocusWins()
    {
        var editor = new TextBox();
        Run(() => new StackPanel().Children(editor, new Button()), window =>
        {
            editor.Focus();
            window.SendTextInput("hello");
            Assert.IsTrue(editor.CanUndo);
            HotReloadState.Rebuild(window, () => window.Title = "new title");
            Assert.IsTrue(editor.CanUndo);
            Assert.IsTrue(editor.IsFocused);

            var replacement = new TextBox();
            var button = new Button();
            HotReloadState.Rebuild(window, () =>
            {
                window.Content = new StackPanel().Children(replacement, button);
                button.Focus();
            });
            Assert.IsTrue(button.IsFocused);
            Assert.AreEqual("hello", replacement.Text);
        });
    }

    private sealed class CountedPage : ContentControl, ILogicalTreeHost
    {
        internal int Visits;

        bool ILogicalTreeHost.VisitLogicalChildren(Func<Element, bool> visitor)
        {
            Visits++;
            return Content == null || visitor(Content);
        }
    }

    [TestMethod]
    public void CachedNavigationPage_RecordsOnceAndKeepsTheDraftOnRevisit()
    {
        NavigationView Create() => new NavigationView().Items(new[] { "A", "B" },
            content: item => new CountedPage { Content = new TextBox { Text = item } });
        Run(Create, window =>
        {
            var previous = Design.IsPreviewMode;
            Design.IsPreviewMode = true;
            try
            {
                var nav = (NavigationView)window.Content!;
                nav.SelectedIndex = 1;
                var page = (CountedPage)nav.CurrentPageContent!;
                var text = (TextBox)page.Content!;
                text.Text = "memo";
                int visits = page.Visits;
                Assert.IsGreaterThan(0, visits);
                long start = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 1000; i++) HotReloadState.RecordPage(page);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
                Assert.AreEqual(0L, allocated);
                Assert.AreEqual(visits, page.Visits);

                nav.SelectedIndex = 0;
                nav.SelectedIndex = 1;
                Assert.AreSame(page, nav.CurrentPageContent);
                HotReloadState.Rebuild(window, () => window.Content = Create());
                var next = (NavigationView)window.Content!;
                Assert.AreEqual(1, next.SelectedIndex);
                var nextPage = (CountedPage)next.CurrentPageContent!;
                Assert.AreEqual("memo", ((TextBox)nextPage.Content!).Text);
            }
            finally
            {
                Design.IsPreviewMode = previous;
            }
        });
    }

    [TestMethod]
    public void NavigationPage_ChangedDefaultNeverReceivesAnotherPagesDraft()
    {
        NavigationView Create(int initial)
        {
            var view = new NavigationView().Items(new[] { "A", "B", "C" }, content: _ => new TextBox());
            view.SelectedIndex = initial;
            return view;
        }
        Run(() => Create(0), window =>
        {
            var nav = (NavigationView)window.Content!;
            nav.SelectedIndex = 1;
            HotReloadState.RecordDefaults(nav.CurrentPageContent!);
            ((TextBox)nav.CurrentPageContent!).Text = "belongs to B";
            HotReloadState.Rebuild(window, () => window.Content = Create(2));
            var next = (NavigationView)window.Content!;
            Assert.AreEqual("C", next.SelectedItem);
            Assert.AreEqual("", ((TextBox)next.CurrentPageContent!).Text);
        });
    }

    [TestMethod]
    public void NestedRebuilds_WithIdenticalEditorIdsHaveIndependentSnapshots()
    {
        var inner = new Border { Child = Editor("field") };
        HotReloadState.RecordDefaults(inner);
        Run(() => Editor("field"), window =>
        {
            ((TextBox)inner.Child!).Text = "inside";
            ((TextBox)window.Content!).Text = "outside";
            for (int i = 0; i < 3; i++)
            {
                HotReloadState.Rebuild(window, () =>
                {
                    HotReloadState.Rebuild(inner, () => inner.Child = Editor("field"));
                    window.Content = Editor("field");
                });
                Assert.AreEqual("inside", ((TextBox)inner.Child!).Text);
                Assert.AreEqual("outside", ((TextBox)window.Content!).Text);
            }
        });
    }

    [TestMethod]
    public void DuplicateOldIds_DropOnlyAmbiguousBranchesAndNewDefaultsWorkNextTime()
    {
        var first = Editor("copy");
        var second = Editor("copy");
        var good = Editor("keep");
        Run(() => new StackPanel().Children(first, good, second), window =>
        {
            first.Text = "wrong one";
            second.Text = "also wrong";
            good.Text = "correct";
            HotReloadState.Rebuild(window, () => window.Content = new StackPanel().Children(
                good = Editor("keep"), first = Editor("copy")));
            Assert.AreEqual(("correct", ""), (good.Text, first.Text));
            first.Text = "fresh";
            HotReloadState.Rebuild(window, () => window.Content = new StackPanel().Children(
                first = Editor("copy"), good = Editor("keep")));
            Assert.AreEqual(("correct", "fresh"), (good.Text, first.Text));
        });
    }

    [TestMethod]
    public void MixedSiblings_ReorderAndResizeWithoutCrossingNamedParents()
    {
        Border Group(string id, params Element[] children)
        {
            var group = new Border { Child = new StackPanel().Children(children) };
            AutomationProperties.SetAutomationId(group, id);
            return group;
        }
        var left = Editor("same");
        var right = Editor("same");
        var unnamed = new TextBox();
        Run(() => new StackPanel().Children(Group("L", left, unnamed), Group("R", right)), window =>
        {
            left.Text = "left";
            right.Text = "right";
            unnamed.Text = "anonymous";
            var added = new TextBox();
            HotReloadState.Rebuild(window, () => window.Content = new StackPanel().Children(
                Group("R", right = Editor("same")), Group("L", added, unnamed = new TextBox(), left = Editor("same"))));
            Assert.AreEqual(("left", "right", "", ""), (left.Text, right.Text, unnamed.Text, added.Text));
        });
    }

    [TestMethod]
    public void DisabledThreeState_RejectsNullAndNumericValueUsesNewBounds()
    {
        CheckBox box = null!;
        NumericUpDown number = null!;
        Element Create(bool triState, double max) => new StackPanel().Children(
            box = new CheckBox { IsThreeState = triState, IsChecked = false },
            number = new NumericUpDown { Minimum = 0, Maximum = max, Value = 3 });
        Run(() => Create(true, 100), window =>
        {
            box.IsChecked = null;
            number.Value = 71;
            HotReloadState.Rebuild(window, () => window.Content = Create(false, 20));
            Assert.IsFalse(box.IsChecked);
            Assert.AreEqual(20d, number.Value);
            number.Value = 10;
            box.IsChecked = true;
            HotReloadState.Rebuild(window, () => window.Content = Create(false, 20));
            Assert.IsTrue(box.IsChecked);
            Assert.AreEqual(10d, number.Value);
        });
    }

    [TestMethod]
    public void AnonymousSiblings_ChangingTheCountNeverShiftsDraftsBetweenFields()
    {
        static StackPanel Create(int count) =>
            new StackPanel().Children(Enumerable.Range(0, count).Select(_ => new TextBox()).ToArray());
        Run(() => Create(4), window =>
        {
            var group = (StackPanel)window.Content!;
            for (int i = 0; i < 4; i++) ((TextBox)group.Children[i]).Text = $"draft {i}";
            HotReloadState.Rebuild(window, () => window.Content = Create(3));
            group = (StackPanel)window.Content!;
            for (int i = 0; i < 3; i++)
            {
                var editor = (TextBox)group.Children[i];
                Assert.AreEqual("", editor.Text);
                editor.Text = $"new {i}";
            }
            HotReloadState.Rebuild(window, () => window.Content = Create(3));
            group = (StackPanel)window.Content!;
            for (int i = 0; i < 3; i++) Assert.AreEqual($"new {i}", ((TextBox)group.Children[i]).Text);
        });
    }

    [TestMethod]
    [DataRow(false, true, true)]
    [DataRow(true, false, true)]
    [DataRow(true, true, false)]
    public void AHiddenDisabledOrNonFocusableReplacement_KeepsTextWithoutTakingFocus(
        bool visible, bool enabled, bool focusable)
    {
        var first = new TextBox();
        Run(() => new Border { Child = first }, window =>
        {
            Assert.IsTrue(first.Focus());
            first.Text = "stay";
            var next = new TextBox { Focusable = focusable };
            HotReloadState.Rebuild(window, () => window.Content = new Border
            {
                IsVisible = visible,
                IsEnabled = enabled,
                Child = next,
            });
            Assert.AreEqual("stay", next.Text);
            Assert.IsFalse(next.IsFocused);
            Assert.AreNotSame(next, window.FocusManager.FocusedElement);
        });
    }

    [TestMethod]
    public void WideForm_ReversesNamedInputsThenShrinksWithoutCarryingOverRemovedDrafts()
    {
        HeadlessTestHost.Shared.Run(() =>
        {
            const int count = 1100;
            static StackPanel Form(IEnumerable<int> keys) =>
                new StackPanel().Children(keys.Select(key => Editor($"field-{key}")).ToArray());

            var keys = Enumerable.Range(0, count);
            var form = Form(keys);
            var root = new Border { Child = form };
            HotReloadState.RecordDefaults(root);
            for (int i = 0; i < count; i += 7)
            {
                ((TextBox)form.Children[i]).Text = $"memo-{i}";
            }

            HotReloadState.Rebuild(root, () => root.Child = form = Form(keys.Reverse()));
            for (int i = 0; i < count; i++)
            {
                var editor = (TextBox)form.Children[count - 1 - i];
                Assert.AreEqual(i % 7 == 0 ? $"memo-{i}" : "", editor.Text);
            }

            HotReloadState.Rebuild(root, () => root.Child = form = Form([7, 1]));
            Assert.AreEqual("memo-7", ((TextBox)form.Children[0]).Text);
            HotReloadState.Rebuild(root, () => root.Child = form = Form([0, 7]));
            Assert.AreEqual("", ((TextBox)form.Children[0]).Text);
            Assert.AreEqual("memo-7", ((TextBox)form.Children[1]).Text);
        });
    }

    [TestMethod]
    public void UniqueId_FollowsInputWhenAnonymousLayoutWrappersAreAddedAndRemoved()
    {
        var first = Editor("note", "initial");
        Run(() => first, window =>
        {
            first.Text = "안녕 메모";
            first.Select(1, 3);
            Assert.IsTrue(first.Focus());
            var next = Editor("note", "initial");
            HotReloadState.Rebuild(window, () => window.Content = new StackPanel().Children(
                new TextBlock { Text = "new heading" }, new Border { Child = next }));
            Assert.AreEqual(("안녕 메모", 1, 3), (next.Text, next.SelectionStart, next.SelectionLength));
            Assert.AreSame(next, window.FocusManager.FocusedElement);

            next.Text = "new draft";
            HotReloadState.Rebuild(window, () => window.Content = Editor("note", "initial"));
            Assert.AreEqual("new draft", ((TextBox)window.Content!).Text);
            HotReloadState.Rebuild(window, () => window.Content = new Border { Child = Editor("note", "changed") });
            Assert.AreEqual("changed", ((TextBox)((Border)window.Content!).Child!).Text);
        });
    }

    [TestMethod]
    [DataRow("duplicate")]
    [DataRow("component")]
    [DataRow("named")]
    [DataRow("tab")]
    [DataRow("binding")]
    public void LayoutChange_RejectsAmbiguityNewOwnerAndNewBinding(string reason)
    {
        var first = Editor("note");
        Run(() => first, window =>
        {
            first.Text = "private";
            var target = Editor("note");
            var other = Editor("note");
            var source = new ObservableValue<string>("");
            Element Create()
            {
                var container = new Border { Child = target };
                switch (reason)
                {
                    case "duplicate": return new StackPanel().Children(container, new Border { Child = other });
                    case "component": return new UserControl { Content = container };
                    case "named": AutomationProperties.SetAutomationId(container, "other-form"); break;
                    case "tab": return new TabControl().Tab("tab", container);
                    case "binding": target.SetBinding(TextBox.TextProperty, source); break;
                }
                return container;
            }
            HotReloadState.Rebuild(window, () => window.Content = Create());
            Assert.AreEqual(("", "", ""), (target.Text, other.Text, source.Value));
        });
    }

    [TestMethod]
    public void DuplicateOldIdsInDifferentBranches_DoNotCollapseIntoOneDraft()
    {
        var left = Editor("same");
        var right = Editor("same");
        Run(() => new StackPanel().Children(new Border { Child = left }, new Border { Child = right }), window =>
        {
            left.Text = "secret A";
            right.Text = "secret B";
            HotReloadState.Rebuild(window, () => window.Content = Editor("same"));
            Assert.AreEqual("", ((TextBox)window.Content!).Text);
        });
    }

    private sealed class LazyEditor : UserControl
    {
        internal int Builds;
        protected override Element OnBuild()
        {
            Builds++;
            return new TextBox();
        }
    }

    [TestMethod]
    public void ParentRebuild_MaterializesLazyChildOnceAndRestoresFocus()
    {
        Run(() => new LazyEditor(), window =>
        {
            var old = (LazyEditor)window.Content!;
            HotReloadState.RecordDefaults(old);
            var edit = (TextBox)old.Content!;
            edit.Text = "kept";
            edit.Focus();
            HotReloadState.Rebuild(window, () => window.Content = new LazyEditor());
            window.PerformLayout();
            var child = (LazyEditor)window.Content!;
            Assert.AreEqual(1, child.Builds);
            Assert.AreEqual("kept", ((TextBox)child.Content!).Text);
            Assert.AreSame(child.Content, window.FocusManager.FocusedElement);
        });
    }

    [TestMethod]
    public void ChildRebuild_DoesNotStealSiblingFocusOrSwallowBuildFailure()
    {
        var child = new UserControl { Content = new TextBox() };
        var other = new TextBox();
        Run(() => new StackPanel().Children(child, other), window =>
        {
            other.Focus();
            var old = (TextBox)child.Content!;
            old.Text = "pending";
            Assert.ThrowsExactly<InvalidOperationException>(() =>
                HotReloadState.Rebuild(child, () => throw new InvalidOperationException()));
            Assert.AreSame(old, child.Content);
            HotReloadState.Rebuild(child, () => child.Content = new TextBox());
            Assert.AreEqual("pending", ((TextBox)child.Content!).Text);
            Assert.AreSame(other, window.FocusManager.FocusedElement);
        });
    }
}
