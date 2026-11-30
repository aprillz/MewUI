using System.Collections.ObjectModel;

using Aprillz.MewUI.Controls;

namespace Aprillz.MewUI.Gallery;

partial class GalleryView
{
    private FrameworkElement GridViewPage() =>
        CardGrid(
            SimpleGridViewCard(),

            ComplexGridViewBindingCard(),

            TemplateGridViewCard(),

            VariableHeightGridViewCard());

    private FrameworkElement SimpleGridViewCard()
    {
        var gridItems = Enumerable.Range(1, 100)
            .Select(i => new SimpleGridRow(i, $"Item {i}", (i % 6) switch { 1 => "Warning", 2 => "Error", _ => "Normal" }))
            .ToArray();
        GridView simple = null!;
        var gridHitText = new ObservableValue<string>("Boundary: drag to resize · double-click to Auto");
        return Card(
            "GridView",
            new DockPanel()
                .Height(240)
                .Spacing(6)
                .Children(
                    new TextBlock()
                        .DockBottom()
                        .BindText(gridHitText)
                        .FontSize(ThemeFontSize.Small),

                    new GridView()
                        .Ref(out simple)
                        .Height(240)
                        .ItemsSource(gridItems)
                        .OnMouseDown(e =>
                        {
                            if (simple.TryGetCellIndexAt(e, out int rowIndex, out int columnIndex, out bool isHeader))
                            {
                                gridHitText.Value = isHeader
                                    ? $"Click: Header  Col={columnIndex}"
                                    : $"Click: Row={rowIndex}  Col={columnIndex}";
                            }
                            else
                            {
                                gridHitText.Value = "Click: (none)";
                            }
                        })
                        .Columns(
                            new GridViewColumn<SimpleGridRow>()
                                .Header("#")
                                .PixelWidth(60)
                                .Text(row => row.Id.ToString()),

                            new GridViewColumn<SimpleGridRow>()
                                .Header("Name")
                                .AutoWidth(minWidth: 100, maxWidth: 240)
                                .Text(row => row.Name),

                            new GridViewColumn<SimpleGridRow>()
                                .Header("Status")
                                .AutoWidth(minWidth: 100, maxWidth: 160)
                                .Template(
                                    build: _ => new TextBlock().Margin(8, 0).CenterVertical(),
                                    bind: (view, row) => view
                                        .Text(row.Status)
                                        .WithTheme((t, c) => c.Foreground(GetColor(t, row.Status)))
                                )
                        )
                )
        );

        Color GetColor(Theme t, string status) => status switch
        {
            "Warning" => Color.Orange,
            "Error" => Color.Red,
            _ => t.Palette.WindowText
        };
    }

    private FrameworkElement ComplexGridViewBindingCard()
    {
        var query = new ObservableValue<string>(string.Empty);
        var onlyErrors = new ObservableValue<bool>(false);
        var minAmount = new ObservableValue<double>(0);

        var summaryText = new ObservableValue<string>("Rows: -");
        var selectedText = new ObservableValue<string>("Selected: (none)");
        var sortText = new ObservableValue<string>("Sort: source order · click a header");

        var all = Enumerable.Range(1, 100)
            .Select(i => new ComplexGridRow(
                id: i,
                name: $"User {i:00}",
                amount: Math.Round((i * 13.37) % 100, 2),
                hasError: i % 11 == 0 || i % 17 == 0,
                isActive: i % 9 != 0))
            .ToList();

        GridView grid = null!;
        List<ComplexGridRow> currentView = new();

        void ApplyView()
        {
            IEnumerable<ComplexGridRow> rows = all;

            var q = (query.Value ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(q))
            {
                rows = rows.Where(r =>
                    r.Id.ToString().Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    (r.Name ?? string.Empty).Contains(q, StringComparison.OrdinalIgnoreCase));
            }

            if (onlyErrors.Value)
            {
                rows = rows.Where(r => r.HasError.Value);
            }

            rows = rows.Where(r => r.Amount.Value >= minAmount.Value);

            var view = rows.ToList();
            currentView = view;
            grid.ItemsSource = ItemsView.Create(view);
            UpdateSummary();
        }

        void UpdateSummary()
        {
            int errorCount = currentView.Count(r => r.HasError.Value);
            double sum = currentView.Sum(r => r.Amount.Value);
            summaryText.Value = $"Rows: {currentView.Count}/{all.Count}   Errors: {errorCount}   Sum: {sum:0.##}";
        }

        void TriggerApply() => ApplyView();

        query.Changed += TriggerApply;
        onlyErrors.Changed += TriggerApply;
        minAmount.Changed += TriggerApply;

        foreach (var r in all)
        {
            // Value edits refresh the summary only: rebuilding the ItemsSource per keystroke
            // would tear down the editor being typed in (focus/edit-mode loss).
            r.Amount.Changed += UpdateSummary;
            r.HasError.Changed += TriggerApply;
            r.IsActive.Changed += TriggerApply;
        }

        var toggleActive = new Command("gallery.grid.toggleActive", "Toggle _Active");
        var clearError = new Command("gallery.grid.clearError", "Clear _Error");
        var removeRow = new Command("gallery.grid.remove", "_Remove Row");
        var copyName = new Command("gallery.grid.copyName", "Copy _Name");

        // One menu for every row: the row it opened over reaches the card's handlers as the typed
        // argument, and Clear Error is enabled only on rows that have one.
        var rowMenu = new ContextMenu()
            .Item(toggleActive)
            .Item(clearError)
            .Item(copyName)
            .Separator()
            .Item(removeRow);

        grid = new GridView()
            .ItemsSource(all)
            .PrepareContainer<ComplexGridRow>((row, _, _, _) => row.ContextMenu = rowMenu)
            .OnSelectionChanged(obj =>
            {
                if (obj is ComplexGridRow row)
                {
                    selectedText.Value = $"Selected: #{row.Id}  {row.Name}  {row.StatusText.Value}";
                }
                else
                {
                    selectedText.Value = "Selected: (none)";
                }
            })
            .Columns(
                new GridViewColumn<ComplexGridRow>()
                    .Header("#")
                    .Width(44)
                    .Text(r => r.Id.ToString())
                    .SortBy(r => r.Id),

                new GridViewColumn<ComplexGridRow>()
                    .Header("Name")
                    .StarWidth(minWidth: 100)
                    .Text(x => x.Name)
                    .SortBy(x => x.Name, StringComparer.OrdinalIgnoreCase),

                new GridViewColumn<ComplexGridRow>()
                    .Header("Amount")
                    .AutoWidth()
                    .Template(
                        build: _ => new NumericUpDown().Padding(6, 0).CenterVertical().Minimum(0).Maximum(100).SmallChange(0.5).Format("0.##"),
                        bind: (view, row) => view.BindValue(row.Amount)
                    )
                    .SortBy(row => row.Amount.Value),

                new GridViewColumn<ComplexGridRow>()
                    .Header("Error")
                    .AutoWidth(minWidth: 60, maxWidth: 80)
                    .Template(
                        build: _ => new CheckBox().Center(),
                        bind: (view, row) => view.BindIsChecked(row.HasError)
                    )
                    .SortBy(row => row.HasError.Value),

                new GridViewColumn<ComplexGridRow>()
                    .Header("Status")
                    .AutoWidth(minWidth: 90, maxWidth: 140)
                    .Template(
                        build: _ => new TextBlock().Margin(8, 0).CenterVertical(),
                        bind: (view, row) => view.BindText(row.StatusText)
                    )
                    .SortBy(row => row.StatusText.Value, StringComparer.OrdinalIgnoreCase)
            )
            .OnSortChanged(change =>
            {
                if (change.Direction == GridViewSortDirection.None)
                {
                    sortText.Value = "Sort: source order · click a header";
                    return;
                }

                string header = change.ColumnIndex switch
                {
                    0 => "#",
                    1 => "Name",
                    2 => "Amount",
                    3 => "Error",
                    _ => "Status",
                };
                sortText.Value = $"Sort: {header} {(change.Direction == GridViewSortDirection.Ascending ? "ascending" : "descending")}";
            });

        ApplyView();

        return Card(
            "GridView (Complex binding)",
            new DockPanel()
                .Height(270)
                .Spacing(8)
                .Apply(card =>
                {
                    card.Commands.Register(toggleActive, (ComplexGridRow row) => row.IsActive.Value = !row.IsActive.Value);
                    card.Commands.Register(clearError, (ComplexGridRow row) => row.HasError.Value = false, (ComplexGridRow row) => row.HasError.Value);
                    card.Commands.Register(copyName, (ComplexGridRow row) => CopyToClipboard(row.Name, $"Copied \"{row.Name}\""));
                    card.Commands.Register(removeRow, (ComplexGridRow row) =>
                    {
                        all.Remove(row);
                        ApplyView();
                    });
                })
                .Children(
                    new StackPanel()
                        .DockTop()
                        .Horizontal()
                        .Spacing(8)
                        .Children(
                            new TextBox()
                                .Width(120)
                                .Placeholder("Search (id/name)")
                                .BindText(query),

                            new CheckBox()
                                .Content("Errors only")
                                .BindIsChecked(onlyErrors),

                            new TextBlock().Text("Min amount").CenterVertical().FontSize(ThemeFontSize.Small),
                            new NumericUpDown()
                                .Width(90)
                                .Minimum(0)
                                .Maximum(100)
                                .SmallChange(1)
                                .Format("0")
                                .BindValue(minAmount),

                            new TextBlock()
                                .Text("Click a column header to sort")
                                .CenterVertical()
                                .FontSize(ThemeFontSize.Small)
                        ),

                    new StackPanel()
                        .DockBottom()
                        .Vertical()
                        .Spacing(2)
                        .Children(
                            new TextBlock().BindText(summaryText).FontSize(ThemeFontSize.Small),
                            new StackPanel().Horizontal().Children( 
                                new TextBlock().BindText(selectedText).FontSize(ThemeFontSize.Small),
                                new TextBlock().BindText(sortText).FontSize(ThemeFontSize.Small))
                        ),

                    grid
                ),
            minWidth: 520
        );
    }

    private FrameworkElement TemplateGridViewCard()
    {
        var complexUsers = Enumerable.Range(1, 250)
            .Select(i => new TemplateComplexPersonRow(
                name: $"User {i:0000}",
                roleIndex: i % 3,
                isOnline: i % 5 != 0,
                progress: i % 101,
                score: (i * 7.3) % 100))
            .ToList();

        return Card(
            "GridView (complex cell templates)",
            new DockPanel()
                .Width(600)
                .Height(240)
                .Spacing(8)
                .Children(
                    new TextBlock()
                        .DockTop()
                        .Text("Shows delegate-based complex cell templates (nested layout + multiple bound controls)")
                        .TextWrapping(TextWrapping.Wrap),

                    ComplexCellsGrid()
                        .ItemsSource(complexUsers)
                )
        );

        GridView ComplexCellsGrid() => new GridView()
            .ItemsLayout(new RowsLayout { ItemHeight = 44 })
            .ZebraStriping()
            .Columns(
                new GridViewColumn<TemplateComplexPersonRow>()
                    .Header("")
                    .Width(36)
                    .Bind(
                        build: _ => new CheckBox().Padding(0).Center(),
                        bind: (view, item) => ((CheckBox)view).BindIsChecked(item.IsSelected)),

                new GridViewColumn<TemplateComplexPersonRow>()
                    .Header("User")
                    .StarWidth(2)
                    .Bind(
                        build: ctx => new StackPanel()
                            .Vertical()
                            .Spacing(2)
                            .Padding(6, 2)
                            .Children(
                                new TextBlock()
                                    .Register(ctx, "Name")
                                    .Bold(),
                                new StackPanel()
                                    .Horizontal()
                                    .Spacing(8)
                                    .Children(
                                        new TextBlock()
                                            .Register(ctx, "Role")
                                            .FontSize(ThemeFontSize.Small),
                                        new TextBlock()
                                            .Register(ctx, "Online")
                                            .FontSize(ThemeFontSize.Small),
                                        new TextBlock()
                                            .Register(ctx, "Score")
                                            .FontSize(ThemeFontSize.Small)
                                    )
                            ),
                        bind: (_, item, _, ctx) =>
                        {
                            ctx.Get<TextBlock>("Name").BindText(item.Name);
                            ctx.Get<TextBlock>("Role").BindText(item.RoleIndex, role => role switch { 1 => "Admin", 2 => "Guest", _ => "User" });
                            ctx.Get<TextBlock>("Online").BindText(item.IsOnline, v => v ? "Online" : "Offline");
                            ctx.Get<TextBlock>("Score").BindText(item.Score, v => $"Score: {v:0.#}");
                        }),

                new GridViewColumn<TemplateComplexPersonRow>()
                    .Header("Role")
                    .StarWidth()
                    .Bind(
                        build: _ => new ComboBox()
                            .Items(["User", "Admin", "Guest"])
                            .CenterVertical(),
                        bind: (view, item) => ((ComboBox)view).BindSelectedIndex(item.RoleIndex)),

                new GridViewColumn<TemplateComplexPersonRow>()
                    .Header("Progress")
                    .Width(200)
                    .Bind(
                        build: _ => new ProgressBar()
                            .Minimum(0)
                            .Maximum(100)
                            .Margin(6, 0)
                            .CenterVertical(),
                        bind: (view, item) => ((ProgressBar)view).BindValue(item.Progress)),

                new GridViewColumn<TemplateComplexPersonRow>()
                    .Header("Online")
                    .Width(80)
                    .Bind(
                        build: _ => new ToggleSwitch().Center(),
                        bind: (view, item) => ((ToggleSwitch)view).BindIsChecked(item.IsOnline))
            );
    }

    private FrameworkElement VariableHeightGridViewCard()
    {
        var notes = new ObservableCollection<VariableHeightGridRow>(
            Enumerable.Range(1, 200).Select(i => new VariableHeightGridRow(
                id: i,
                author: $"User {i:000}",
                note: SampleNoteText(i))));

        long nextId = notes.Count + 1;

        void Prepend(int count)
        {
            // Insert in reverse so the final order keeps the prepended block contiguous.
            for (int i = count - 1; i >= 0; i--)
            {
                var id = (int)(nextId + i);
                notes.Insert(0, new VariableHeightGridRow(id, $"Bot {id}", SampleNoteText(id * 3)));
            }
            nextId += count;
        }

        return Card(
            "GridView (variable row height + scroll anchor)",
            new DockPanel()
                .Width(640)
                .Height(320)
                .Spacing(6)
                .Children(
                    new TextBlock()
                        .DockTop()
                        .Text("Each row sizes to the tallest cell. Scroll into the list, then 'Prepend 20' to verify the viewport stays anchored on the same content.")
                        .TextWrapping(TextWrapping.Wrap)
                        .FontSize(ThemeFontSize.Small),

                    new StackPanel()
                        .DockTop()
                        .Horizontal()
                        .Spacing(8)
                        .Children(
                            new Button()
                                .Content("Prepend 20")
                                .OnClick(() => Prepend(20)),

                            new Button()
                                .Content("Add to end")
                                .OnClick(() =>
                                {
                                    var id = (int)nextId++;
                                    notes.Add(new VariableHeightGridRow(id, $"User {id}", SampleNoteText(id)));
                                })
                        ),

                    new GridView()
                        .ItemsLayout(new RowsLayout())
                        .ItemsSource(notes)
                        .ZebraStriping()
                        .Columns(
                            new GridViewColumn<VariableHeightGridRow>()
                                .Header("#")
                                .Width(50)
                                .Text(r => r.Id.ToString()),

                            new GridViewColumn<VariableHeightGridRow>()
                                .Header("Author")
                                .Width(110)
                                .Text(r => r.Author),

                            new GridViewColumn<VariableHeightGridRow>()
                                .Header("Note")
                                .StarWidth(minWidth: 240)
                                .Bind(
                                    build: _ => new TextBlock()
                                        .TextWrapping(TextWrapping.Wrap),
                                    bind: (view, row) => ((TextBlock)view).Text(row.Note)
                                )
                        )
                ));

        static string SampleNoteText(int seed)
        {
            // Deterministic varied lengths so different rows produce different heights.
            int len = 30 + (seed * 37) % 240;
            const string lorem = "Lorem ipsum dolor sit amet, consectetur adipiscing elit. " +
                                  "Sed do eiusmod tempor incididunt ut labore et dolore magna aliqua. " +
                                  "Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris nisi.";
            return $"#{seed}: " + lorem.Substring(0, Math.Min(len, lorem.Length));
        }
    }
}

sealed class VariableHeightGridRow
{
    public VariableHeightGridRow(int id, string author, string note)
    {
        Id = id;
        Author = author ?? string.Empty;
        Note = note ?? string.Empty;
    }

    public int Id { get; }
    public string Author { get; }
    public string Note { get; }
}

sealed class ComplexGridRow
{
    public ComplexGridRow(int id, string name, double amount, bool hasError, bool isActive)
    {
        Id = id;
        Name = name;
        Amount = new ObservableValue<double>(amount, v => double.IsNaN(v) || double.IsInfinity(v) ? 0 : Math.Clamp(v, 0, 100));
        HasError = new ObservableValue<bool>(hasError);
        IsActive = new ObservableValue<bool>(isActive);

        StatusText = new ObservableValue<string>(string.Empty);

        void Recompute()
        {
            if (!IsActive.Value)
            {
                StatusText.Value = "Inactive";
                return;
            }

            StatusText.Value = HasError.Value ? "Error" : "OK";
        }

        HasError.Changed += Recompute;
        IsActive.Changed += Recompute;
        Recompute();
    }

    public int Id { get; }

    public string Name { get; }

    public ObservableValue<double> Amount { get; }

    public ObservableValue<bool> HasError { get; }

    public ObservableValue<bool> IsActive { get; }

    public ObservableValue<string> StatusText { get; }
}

sealed class TemplatePerson
{
    public TemplatePerson(string name, bool isOnline, double progress)
    {
        Name = name ?? string.Empty;
        IsChecked = new ObservableValue<bool>(false);
        IsOnline = new ObservableValue<bool>(isOnline);
        Progress = new ObservableValue<double>(progress, v => double.IsNaN(v) || double.IsInfinity(v) ? 0 : Math.Clamp(v, 0, 100));
    }

    public ObservableValue<bool> IsChecked { get; }

    public string Name { get; }

    public ObservableValue<bool> IsOnline { get; }

    public ObservableValue<double> Progress { get; }
}

sealed class TemplateComplexPersonRow
{
    public TemplateComplexPersonRow(string name, int roleIndex, bool isOnline, double progress, double score)
    {
        Name = new ObservableValue<string>(name ?? string.Empty);
        RoleIndex = new ObservableValue<int>(roleIndex, v => Math.Clamp(v, 0, 2));
        IsOnline = new ObservableValue<bool>(isOnline);
        IsSelected = new ObservableValue<bool>(false);
        Progress = new ObservableValue<double>(progress, v => double.IsNaN(v) || double.IsInfinity(v) ? 0 : Math.Clamp(v, 0, 100));
        Score = new ObservableValue<double>(score, v => double.IsNaN(v) || double.IsInfinity(v) ? 0 : Math.Clamp(v, 0, 100));
    }

    public ObservableValue<bool> IsSelected { get; }

    public ObservableValue<string> Name { get; }

    public ObservableValue<int> RoleIndex { get; }

    public ObservableValue<bool> IsOnline { get; }

    public ObservableValue<double> Progress { get; }

    public ObservableValue<double> Score { get; }
}

sealed record SimpleGridRow(int Id, string Name, string Status);
