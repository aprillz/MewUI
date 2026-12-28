using System.Reflection.Metadata;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Headless;

if (!MetadataUpdater.IsSupported)
    throw new InvalidOperationException("Use Test-HotReload.ps1 to launch this fixture with dotnet watch.");

if (OperatingSystem.IsWindows())
    GdiBackend.Register();
else if (OperatingSystem.IsMacOS())
    MewVGMacOSBackend.Register();
else
    MewVGX11Backend.Register();

using var session = HeadlessSession.Start();
var (editor, other) = session.Run(() =>
{
    var first = new EditorWindow();
    var second = new OtherWindow().Build(static window =>
    {
        window.Builds++;
        window.Content = window.Input = new TextBox();
    });
    first.Show();
    second.Show();

    TypeDraft(first.Input, "draft");
    first.Options.SelectedIndex = 1;
    first.Toggle.IsChecked = true;
    first.Amount.Value = 70;
    if (!first.EditedGain.Focus())
        throw new InvalidOperationException("Could not focus the styled slider.");
    first.SendKeyPress(Key.Right);
    if (!first.Bound.Focus())
        throw new InvalidOperationException("Could not focus the bound editor.");
    first.SendTextInput("bound");
    first.Bound.Select(1, 3);
    TypeDraft(second.Input, "other");
    return (first, second);
});

CheckStep(0, 1, 1, "Fee=20", 30, 30);
CheckStep(1, 1, 1, "Fee=20", 31, 30);  // Handler only
CheckStep(2, 2, 1, "Fee=21", 32, 30);  // Shared helper
CheckStep(3, 3, 2, "Fee=21", 32, 31);  // Unattributed change
CheckStep(4, 4, 2, "Tax=21", 32, 31);  // Build body
CheckStep(5, 5, 2, "Tax=21", 32, 31);  // New text default
CheckStep(6, 6, 2, "Tax=22", 33, 31);  // User edits after a new default
CheckStep(7, 7, 2, "Tax=22", 33, 31);  // Selected item moves
CheckStep(8, 8, 2, "Tax=22", 33, 31);  // Explicit selection, toggle and slider defaults change
CheckStep(9, 9, 3, "Tax=22", 33, 32);  // Both windows rebuild after more user edits
CheckStep(10, 10, 3, "Tax=22", 33, 32); // Selected item disappears
CheckStep(11, 11, 3, "Tax=22", 33, 32); // Inactive navigation items move
CheckStep(12, 12, 3, "Tax=22", 33, 32); // One inactive page gets a new text default
CheckStep(13, 13, 3, "Tax=22", 33, 32); // New style default applies only to the untouched slider
session.Run(() => { editor.Close(); other.Close(); });

static void TypeDraft(TextBox box, string text)
{
    box.SelectAll();
    box.ReplaceSelection(text);
    box.Select(1, 3);
}

static void CheckDraft(TextBox box, string text)
{
    if (box.Text != text || box.SelectionStart != 1 || box.SelectionLength != 3)
        throw new InvalidOperationException($"Expected '{text}' [1,3], got '{box.Text}' [{box.SelectionStart},{box.SelectionLength}].");
}

void CheckStep(int step, int builds, int otherBuilds, string title, int result, int unused)
{
    // Read only after the driver has seen the framework's end-of-delta log on the UI thread.
    var deadline = DateTime.UtcNow.AddSeconds(90);
    while (step > 0 && !File.Exists($"obj/check-{step}"))
    {
        if (DateTime.UtcNow >= deadline)
            throw new TimeoutException($"No reload at step {step}.");
        Thread.Sleep(50);
    }

    session.Run(() =>
    {
        editor.Button.Press();
        var actual = (editor.Builds, other.Builds, editor.Title, editor.Result, editor.Unused());
        var expected = (builds, otherBuilds, title, result, unused);
        if (actual != expected)
            throw new InvalidOperationException($"Step {step} expected {expected}, got {actual}.");

        CheckDraft(other.Input, "other");
        CheckDraft(editor.Bound, step switch { < 6 => "bound", 6 => "latest", _ => "lXst" });
        CheckControls(step);
        if (step >= 10)
            CheckPages(editor.Pages, step);
        if (!editor.Bound.IsFocused)
            throw new InvalidOperationException("Focus did not follow the bound editor.");
        if (editor.Draft.Value != editor.Bound.Text)
            throw new InvalidOperationException("The binding source diverged from the editor.");
        if (step == 5)
        {
            if (editor.Input.Text != "replacement")
                throw new InvalidOperationException("An old draft masked a changed initial value.");

            TypeDraft(editor.Input, "revised");
            editor.Draft.Value = "latest";
            editor.Bound.Select(1, 3);
        }
        else
        {
            CheckDraft(editor.Input, step >= 6 ? "revised" : "draft");
        }
        if (step == 6)
        {
            editor.SendTextInput("X");
            if (editor.Draft.Value != "lXst")
                throw new InvalidOperationException("Typing after reload missed the restored selection or lost the binding.");
            editor.Bound.Select(1, 3);
        }
    });
    Console.WriteLine($"PASS {step} pid={Environment.ProcessId} builds={builds}/{otherBuilds} title={title} click={result}");
}

void CheckControls(int step)
{
    var actual = (editor.Options.SelectedIndex, editor.Options.SelectedText, editor.Toggle.IsChecked, editor.Amount.Value);
    (int, string, bool?, double) expected = step switch
    {
        < 7 => (1, "Blue", true, 70),
        7 => (2, "Blue", true, 70),
        8 => (1, "Green", null, 40),
        9 => (0, "Red", false, 90),
        _ => (1, "Green", false, 90),
    };
    if (actual != expected)
        throw new InvalidOperationException($"Step {step} expected controls {expected}, got {actual}.");

    var gains = (editor.EditedGain.Value, editor.DefaultGain.Value);
    var expectedGains = (11.0, step < 13 ? 10.0 : 30.0);
    if (gains != expectedGains)
        throw new InvalidOperationException($"Step {step} expected slider values {expectedGains}, got {gains}.");

    // Each edit should notify once. Initial values and state transfer must not replay user callbacks.
    int count = step < 9 ? 1 : 2;
    var changes = (editor.TextChanges, editor.SelectionChanges, editor.ToggleChanges, editor.AmountChanges);
    var expectedChanges = (step < 6 ? 1 : 2, count, count, count);
    if (changes != expectedChanges)
        throw new InvalidOperationException($"Step {step} expected callback counts {expectedChanges}, got {changes}.");

    if (step == 8)
    {
        editor.Options.SelectedIndex = 0;
        editor.Toggle.IsChecked = false;
        editor.Amount.Value = 90;
    }
}

static void CheckPages(NavigationView pages, int step)
{
    (TextBox Note, CheckBox Pinned) Open(string name)
    {
        pages.SelectedItem = name;
        if (!Equals(pages.SelectedItem, name) || pages.FindVisualChild<TextBox>() is not TextBox note ||
            pages.FindVisualChild<CheckBox>() is not CheckBox pinned)
            throw new InvalidOperationException($"Could not open {name}.");
        return (note, pinned);
    }

    if (!Equals(pages.SelectedItem, "Home"))
        throw new InvalidOperationException("Reload navigated away from Home.");

    if (step == 10)
    {
        var personal = Open("Personal");
        TypeDraft(personal.Note, "private note");
        personal.Pinned.IsChecked = true;
        var team = Open("Team");
        TypeDraft(team.Note, "team note");
        team.Pinned.IsChecked = false;
        TypeDraft(Open("Home").Note, "home note");
    }

    // Revisit the inactive pages only after both rebuilds. Keep no references to the old controls.
    CheckDraft(Open("Home").Note, "home note");
    if (step == 12)
    {
        var personal = Open("Personal");
        CheckDraft(personal.Note, "private note");
        if (personal.Pinned.IsChecked != true)
            throw new InvalidOperationException("Personal lost its pinned flag.");
        var team = Open("Team");
        if (team.Note.Text != "updated template" || team.Pinned.IsChecked != false)
            throw new InvalidOperationException("Team must use the new template and retain its own flag.");
        CheckDraft(Open("Home").Note, "home note");
    }
}

sealed class EditorWindow : Window
{
    public int Builds, Result;
    public int TextChanges, SelectionChanges, ToggleChanges, AmountChanges;
    public NavigationView Pages = null!;
    public ComboBox Options = null!;
    public CheckBox Toggle = null!;
    public Slider Amount = null!;
    public Slider EditedGain = null!, DefaultGain = null!;
    public TextBox Input = null!, Bound = null!;
    public TestButton Button = null!;
    public readonly ObservableValue<string> Draft = new("");

    private int Submit() => 10;
    private int Fee() => 20;
    public int Unused() => 30;
    private static (int, bool?, double) Defaults() => (0, false, 10);

    protected override void OnBuild()
    {
        Builds++;
        Title = "Fee=" + Fee();
        Input = new TextBox { Text = "seed" };
        Bound = new TextBox().BindText(Draft);
        Button = new TestButton();
        Button.OnClick(() => Result = Submit() + Fee());
        var (index, check, amount) = Defaults();
        Options = new ComboBox().Items("Red", "Blue", "Green");
        Options.SelectedIndex = index;
        Toggle = new CheckBox { IsThreeState = true, IsChecked = check };
        Amount = new Slider { Maximum = 100, Value = amount };
        Input.TextChanged += _ => TextChanges++;
        Options.SelectionChanged += _ => SelectionChanges++;
        Toggle.CheckedChanged += _ => ToggleChanges++;
        Amount.ValueChanged += _ => AmountChanges++;
        string teamTemplate = "original template";
        Pages = new NavigationView().Items(new[] { "Home", "Personal", "Team" }, content: name =>
            new StackPanel().Children(
                new TextBox { Text = name == "Team" ? teamTemplate : "" },
                new CheckBox { IsChecked = name == "Team" }));
        Pages.SelectedIndex = 0;
        EditedGain = new Slider();
        DefaultGain = new Slider();
        var gains = new StackPanel
        {
            StyleSheet = new StyleSheet().With<Slider>(new Style(typeof(Slider))
            {
                Setters = [Setter.Create(Slider.ValueProperty, 10.0)]
            })
        }.Children(EditedGain, DefaultGain);
        Content = new StackPanel().Children(Input, Bound, Button, Options, Toggle, Amount, gains, Pages);
    }
}

sealed class OtherWindow : Window
{
    public int Builds;
    public TextBox Input = null!;
}

sealed class TestButton : Button
{
    public void Press() => OnClick();
}
