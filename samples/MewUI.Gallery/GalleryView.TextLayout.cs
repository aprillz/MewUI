using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Text;

namespace Aprillz.MewUI.Gallery;

partial class GalleryView
{
    private FrameworkElement TextLayoutPage()
    {
        FrameworkElement LabelBox(string title, TextAlignment horizontal, TextAlignment vertical, TextWrapping wrapping)
        {
            const string sample =
                "The quick brown fox jumps over the lazy dog. The quick brown fox jumps over the lazy dog";

            return new StackPanel()
                .Vertical()
                .Spacing(4)
                .Children(
                    new TextBlock()
                        .Text(title)
                        .FontSize(ThemeFontSize.Small),
                    new Border()
                        .Width(240)
                        .Height(80)
                        .Padding(6)
                        .BorderThickness(1)
                        .CornerRadius(6)
                        .WithTheme((t, b) => b.Background(t.Palette.ContainerBackground).BorderBrush(t.Palette.ControlBorder))
                        .Child(
                            new TextBlock()
                                .Text(sample)
                                .TextWrapping(wrapping)
                                .TextAlignment(horizontal)
                                .VerticalTextAlignment(vertical)
                        )
                );
        }

        var runDemo = new TextBlock()
            .Width(620)
            .FontSize(16)
            .TextWrapping(TextWrapping.Wrap)
            .Inlines(
                new Run("Normal text, "),
                new Run("bold text").Bold(),
                new Run(", "),
                new Run("italic text").Italic(),
                new Run(", "),
                new Run("accent text").Foreground(Color.FromHex("#D83B01")),
                new Run(", "),
                new Run("underlined text").Underline(),
                new Run(", and "),
                new Run("struck text").Strikethrough(),
                new Run(".\nMixed fonts: Segoe UI + "),
                new Run("Consolas").FontFamily("Consolas"),
                new Run(" + "),
                new Run("22 pt").FontSize(22),
                new Run("."));

        return CardGrid(
            Card(
                "Run-like Inline Text",
                new StackPanel()
                    .Vertical()
                    .Spacing(6)
                    .Children(
                        runDemo,
                        new TextBlock()
                            .FontSize(ThemeFontSize.Small)
                            .Text("One logical text surface with per-range color, weight, italic, decoration, font, and size.")),
                minWidth: 650),

            Card("Line Box (LineHeight / LineSpacing / LineBoxTrim)", LineBoxDemo(), minWidth: 500),

            Card(
                "Label Wrap/Alignment",
                new UniformGrid()
                    .Columns(3)
                    .Spacing(8)
                    .Children(
                        LabelBox("Left/Top + Wrap", TextAlignment.Left, TextAlignment.Top, TextWrapping.Wrap),
                        LabelBox("Center/Top + Wrap", TextAlignment.Center, TextAlignment.Top, TextWrapping.Wrap),
                        LabelBox("Right/Top + Wrap", TextAlignment.Right, TextAlignment.Top, TextWrapping.Wrap),
                        LabelBox("Left/Center + Wrap", TextAlignment.Left, TextAlignment.Center, TextWrapping.Wrap),
                        LabelBox("Left/Bottom + Wrap", TextAlignment.Left, TextAlignment.Bottom, TextWrapping.Wrap),
                        LabelBox("Left/Top + NoWrap", TextAlignment.Left, TextAlignment.Top, TextWrapping.NoWrap),
                        LabelBox("Right/Top + NoWrap", TextAlignment.Right, TextAlignment.Top, TextWrapping.NoWrap)
                    )
            ),

            Card(
                "Wrap + Button",
                new Border()
                    .Width(260)
                    .Top()
                    .Padding(8)
                    .BorderThickness(1)
                    .CornerRadius(8)
                    .WithTheme((t, b) => b.Background(t.Palette.ContainerBackground).BorderBrush(t.Palette.ControlBorder))
                    .Child(
                        new StackPanel()
                            .Vertical()
                            .Spacing(6)
                            .Children(
                                new TextBlock()
                                    .TextWrapping(TextWrapping.Wrap)
                                    .Text("Wrapped label followed by a button. The quick brown fox jumps over the lazy dog. The quick brown fox jumps over the lazy dog."),
                                new Border()
                                    .WithTheme((t, b) => b.Background(t.Palette.ContainerBackground).BorderBrush(t.Palette.ControlBorder))
                                    .Child(
                                        new TextBlock()
                                            .Center()
                                            .Text("After Wrap"))
                            )
                    )
            ),

            Card(
                "TextTrimming",
                new StackPanel()
                    .Vertical()
                    .Spacing(8)
                    .Children(
                        new Border()
                            .Width(200)
                            .Padding(6)
                            .BorderThickness(1)
                            .CornerRadius(6)
                            .WithTheme((t, b) => b.Background(t.Palette.ContainerBackground).BorderBrush(t.Palette.ControlBorder))
                            .Child(
                                new TextBlock()
                                    .Text("No trimming: The quick brown fox jumps over the lazy dog")
                            ),
                        new Border()
                            .Width(200)
                            .Padding(6)
                            .BorderThickness(1)
                            .CornerRadius(6)
                            .WithTheme((t, b) => b.Background(t.Palette.ContainerBackground).BorderBrush(t.Palette.ControlBorder))
                            .Child(
                                new TextBlock()
                                    .Text("CharacterEllipsis: The quick brown fox jumps over the lazy dog")
                                    .TextTrimming(TextTrimming.CharacterEllipsis)
                            ),
                        new Border()
                            .Width(200)
                            .Padding(6)
                            .BorderThickness(1)
                            .CornerRadius(6)
                            .WithTheme((t, b) => b.Background(t.Palette.ContainerBackground).BorderBrush(t.Palette.ControlBorder))
                            .Child(
                                new TextBlock()
                                    .Text("Ellipsis + Center: The quick brown fox jumps over the lazy dog")
                                    .TextTrimming(TextTrimming.CharacterEllipsis)
                                    .TextAlignment(TextAlignment.Center)
                            ),
                        new Border()
                            .Width(200)
                            .Height(50)
                            .Padding(6)
                            .BorderThickness(1)
                            .CornerRadius(6)
                            .WithTheme((t, b) => b.Background(t.Palette.ContainerBackground).BorderBrush(t.Palette.ControlBorder))
                            .Child(
                                new TextBlock()
                                    .Text("Wrap + Ellipsis: The quick brown fox jumps over the lazy dog. The quick brown fox jumps.")
                                    .TextWrapping(TextWrapping.Wrap)
                                    .TextTrimming(TextTrimming.CharacterEllipsis)
                            )
                    )
            ),

            // Last: the widest card on the page, so the ones that wrap in a row keep their places.
            Card("SyntaxViewer", SyntaxViewerDemo(), minWidth: 650)
        );
    }

    private static TextLineHeight ToLineHeight(double multiple)
        => multiple < 0.5 ? TextLineHeight.Auto : TextLineHeight.Relative(Math.Round(multiple, 2));

    private FrameworkElement LineBoxDemo()
    {
        var lineSpacing = new ObservableValue<double>();
        var lineHeight = new ObservableValue<double>();

        var sample = new TextBlock()
            .FontSize(ThemeFontSize.Large)
            .Bind(TextBlock.LineSpacingProperty, lineSpacing)
            .Bind(TextBlock.LineHeightProperty, lineHeight, ToLineHeight)
            .Text("Àccents float above the cap line,\nglyphs like g, y and p hang\ntheir descenders below the baseline,\nand spacing opens the leading.");

        // The border's height tracks the measured box, so trimming visibly pulls the top and
        // bottom edges onto the glyphs; stretching keeps the render width equal to the measure
        // width, which pins the wrap points.
        var border = new Border()
            .Left()
            .BorderThickness(1)
            .WithTheme((t, b) => b.BorderBrush(t.Palette.Accent.WithAlpha(128)))
            .Child(sample);

        var spacingLabel = new TextBlock()
            .FontSize(ThemeFontSize.Small)
            .CenterVertical()
            .Bind(TextBlock.TextProperty, lineSpacing, x => $"LineSpacing: {x:0.#}");

        var heightLabel = new TextBlock()
            .FontSize(ThemeFontSize.Small)
            .CenterVertical()
            .Bind(TextBlock.TextProperty, lineHeight, x => $"LineHeight: {ToLineHeight(x)}");

        return new StackPanel()
            .Vertical()
            .Spacing(10)
            .Children(
                border,
                new StackPanel()
                    .Horizontal()
                    .Spacing(10)
                    .Children(
                        new RadioButton()
                            .Content("None")
                            .IsChecked(true)
                            .OnChecked(() => sample.LineBoxTrim = LineBoxTrim.None),
                        new RadioButton()
                            .Content("Cap")
                            .OnChecked(() => sample.LineBoxTrim = LineBoxTrim.Cap),
                        new RadioButton()
                            .Content("Cap + Baseline")
                            .OnChecked(() => sample.LineBoxTrim = LineBoxTrim.CapAndBaseline)),
                new StackPanel()
                    .Horizontal()
                    .Spacing(10)
                    .Children(
                        new Slider()
                            .Width(120)
                            .Minimum(-16)
                            .Maximum(16)
                            .Value(0)
                            .BindValue(lineSpacing),
                        new Button()
                            .Content("Reset")
                            .OnClick(() => lineSpacing.Value = 0),
                        spacingLabel),
                new StackPanel()
                    .Horizontal()
                    .Spacing(10)
                    .Children(
                        new Slider()
                            .Width(120)
                            .Minimum(0)
                            .Maximum(3)
                            .Value(0)
                            .BindValue(lineHeight),
                        new Button()
                            .Content("Reset")
                            .OnClick(() => lineHeight.Value = 0),
                        heightLabel),
                new TextBlock()
                    .FontSize(ThemeFontSize.Small)
                    .Text("The border tracks the measured box: trimming cuts it to cap and baseline while the ink overflows; the slider tightens or opens the leading."));
    }

    private FrameworkElement SyntaxViewerDemo()
    {
        var viewer = new SyntaxViewer
        {
            Width = 680,
            Height = 360,
            Wrap = false,
            FontFamily = "Consolas, Menlo, DejaVu Sans Mono",
            Text = """
                using System.Collections.Generic;
                using System.Linq;

                namespace Gallery.Syntax;

                [Obsolete("Use CreateAsync instead")]
                public sealed record Result(int Id, string Name);

                public static class ResultService
                {
                    // Keywords, types, numbers, members, strings, and interpolation.
                    public static async Task<IReadOnlyList<Result>> CreateAsync(
                        IEnumerable<string?> names,
                        CancellationToken cancellationToken = default)
                    {
                        const int minimumLength = 3;
                        await Task.Delay(42, cancellationToken);

                        return names
                            .Where(name => !string.IsNullOrWhiteSpace(name) && name.Length >= minimumLength)
                            .Select((name, index) => new Result(index + 1, $"Item {index}: {name!.Trim()}"))
                            .ToArray();
                    }
                }
                """
        };
        var classifier = new GalleryCSharpClassifier();
        viewer.Extensions.Classifiers.Add(classifier);
        viewer.WithTheme((theme, target) =>
        {
            classifier.IsDark = theme.IsDark;
            target.InvalidateTextView();
        });
        return viewer;
    }

    private sealed class GalleryCSharpClassifier : ITextClassifier
    {
        public bool IsDark { get; set; } = true;

        private string CommentColor => IsDark ? "#6A9955" : "#008000";
        private string StringColor => IsDark ? "#CE9178" : "#A31515";
        private string NumberColor => IsDark ? "#B5CEA8" : "#098658";
        private string KeywordColor => IsDark ? "#569CD6" : "#0000FF";
        private string TypeColor => IsDark ? "#4EC9B0" : "#267F99";
        private string MemberColor => IsDark ? "#DCDCAA" : "#795E26";

        private static readonly HashSet<string> Keywords =
        [
            "async", "await", "class", "const", "default", "false", "namespace", "new", "null",
            "public", "record", "return", "sealed", "static", "true", "using"
        ];

        private static readonly HashSet<string> BuiltInTypes =
            ["bool", "double", "int", "object", "string", "var", "void"];

        public void Classify(in TextClassificationContext context, IList<TextPaintSpan> output)
        {
            ReadOnlySpan<char> text = context.Text.Span;
            int index = 0;
            while (index < text.Length)
            {
                if (char.IsWhiteSpace(text[index]))
                {
                    index++;
                    continue;
                }

                if (index + 1 < text.Length && text[index] == '/' && text[index + 1] == '/')
                {
                    Add(output, index, text.Length - index, CommentColor);
                    break;
                }

                int stringPrefix = text[index] == '$' && index + 1 < text.Length && text[index + 1] == '"' ? 1 : 0;
                if (text[index + stringPrefix] is '"' or '\'')
                {
                    char delimiter = text[index + stringPrefix];
                    int end = index + stringPrefix + 1;
                    while (end < text.Length)
                    {
                        if (text[end] == '\\')
                        {
                            end = Math.Min(text.Length, end + 2);
                            continue;
                        }
                        if (text[end++] == delimiter) break;
                    }
                    Add(output, index, end - index, StringColor);
                    index = end;
                    continue;
                }

                if (char.IsDigit(text[index]))
                {
                    int end = index + 1;
                    while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is '.' or '_')) end++;
                    Add(output, index, end - index, NumberColor);
                    index = end;
                    continue;
                }

                if (char.IsLetter(text[index]) || text[index] == '_')
                {
                    int end = index + 1;
                    while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_')) end++;
                    string identifier = text[index..end].ToString();
                    if (Keywords.Contains(identifier) || BuiltInTypes.Contains(identifier))
                        Add(output, index, end - index, KeywordColor);
                    else if (char.IsUpper(identifier[0]))
                        Add(output, index, end - index, TypeColor);
                    else if (PreviousNonWhitespace(text, index) == '.')
                        Add(output, index, end - index, MemberColor);
                    index = end;
                    continue;
                }

                index++;
            }
        }

        private static char PreviousNonWhitespace(ReadOnlySpan<char> text, int index)
        {
            for (int current = index - 1; current >= 0; current--)
            {
                if (!char.IsWhiteSpace(text[current])) return text[current];
            }
            return '\0';
        }

        private static void Add(IList<TextPaintSpan> output, int start, int length, string color)
            => output.Add(new TextPaintSpan(
                new TextRange(start, length),
                Foreground: Color.FromHex(color)));
    }
}
