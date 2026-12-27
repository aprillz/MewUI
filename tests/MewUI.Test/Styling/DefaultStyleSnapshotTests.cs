using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.Test.Styling;

/// <summary>
/// The values every default style resolves in every state, kept as a file so a change of the styling code shows up
/// as a difference. Set MEWUI_UPDATE_STYLE_SNAPSHOT=1 to write the file after an intended change.
/// </summary>
[TestClass]
public sealed class DefaultStyleSnapshotTests
{
    private const string SNAPSHOT_FILE = "DefaultStyleSnapshot.txt";
    private const string UPDATE_VARIABLE = "MEWUI_UPDATE_STYLE_SNAPSHOT";

    private static readonly VisualStateFlags[] _states =
    [
        VisualStateFlags.None,
        VisualStateFlags.Enabled,
        VisualStateFlags.Enabled | VisualStateFlags.Hot,
        VisualStateFlags.Enabled | VisualStateFlags.Focused,
        VisualStateFlags.Enabled | VisualStateFlags.Focused | VisualStateFlags.FocusVisible,
        VisualStateFlags.Enabled | VisualStateFlags.Pressed,
        VisualStateFlags.Enabled | VisualStateFlags.Hot | VisualStateFlags.Pressed,
        VisualStateFlags.Enabled | VisualStateFlags.Checked,
        VisualStateFlags.Enabled | VisualStateFlags.Checked | VisualStateFlags.Focused,
        VisualStateFlags.Enabled | VisualStateFlags.Checked | VisualStateFlags.Focused | VisualStateFlags.FocusVisible,
        VisualStateFlags.Enabled | VisualStateFlags.Selected,
        VisualStateFlags.Enabled | VisualStateFlags.Active,
        VisualStateFlags.Enabled | VisualStateFlags.Invalid,
    ];

    [TestMethod]
    public void ResolvedValues_MatchTheSnapshot()
    {
        string actual = Write();
        string path = Path.Combine(SourceDirectory(), SNAPSHOT_FILE);
        if (Environment.GetEnvironmentVariable(UPDATE_VARIABLE) == "1")
        {
            File.WriteAllText(path, actual);
            return;
        }

        if (!File.Exists(path))
        {
            Assert.Inconclusive($"{path} is not available.");
        }

        string[] expectedLines = File.ReadAllText(path).Split('\n');
        string[] actualLines = actual.Split('\n');
        var differences = expectedLines.Except(actualLines).Select(static line => "- " + line)
            .Concat(actualLines.Except(expectedLines).Select(static line => "+ " + line))
            .Take(20)
            .ToArray();
        Assert.IsEmpty(differences, string.Join('\n', differences));
    }

    private static string SourceDirectory([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    private static string Write()
    {
        var theme = ThemeManager.GetDefaultTheme(ThemeVariant.Light);
        var builder = new StringBuilder();
        var types = typeof(Control).Assembly.GetTypes()
            .Where(static type => typeof(Control).IsAssignableFrom(type) && !type.ContainsGenericParameters)
            .OrderBy(static type => type.FullName, StringComparer.Ordinal);
        foreach (var type in types)
        {
            var style = DefaultStyles.GetStyle(type);
            if (style == null)
            {
                continue;
            }

            WriteStates(builder, type.FullName!, defaultStyle: style, applicationStyle: null, theme);
        }

        foreach (string name in FrameworkStyleNames())
        {
            var named = FrameworkNamedStyles.GetStyle(name)!;
            var defaultStyle = named.OverridesDefaultStyle ? null : DefaultStyles.GetStyleForTypeChain(named.TargetType);
            WriteStates(builder, $"style '{name}' on {named.TargetType.FullName}", defaultStyle, named, theme);
        }

        return builder.ToString();
    }

    private static IEnumerable<string> FrameworkStyleNames()
    {
        // A control registers the styles it names in its static constructor.
        foreach (var type in typeof(Control).Assembly.GetTypes())
        {
            if (!type.ContainsGenericParameters)
            {
                RuntimeHelpers.RunClassConstructor(type.TypeHandle);
            }
        }

        // The names an application asks for by property register on first use.
        foreach (var property in typeof(BuiltInStyles).GetProperties(BindingFlags.Public | BindingFlags.Static))
        {
            _ = property.GetValue(null);
        }

        return FrameworkNamedStyles.Names.Order(StringComparer.Ordinal);
    }

    private static void WriteStates(
        StringBuilder builder,
        string label,
        Style? defaultStyle,
        Style? applicationStyle,
        Theme theme)
    {
        var applicationChain = new HashSet<Style>(ReferenceEqualityComparer.Instance);
        for (var current = applicationStyle; current != null; current = current.BasedOn)
        {
            applicationChain.Add(current);
        }

        foreach (var state in _states)
        {
            var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
            var writer = new DeclarationWriter { State = state, Theme = theme, Values = values };
            StyleDeclarationOrder.Visit(defaultStyle, applicationStyle, applicationChain, ref writer);

            builder.Append(label).Append(" [").Append(state).Append("] ")
                .AppendJoin("; ", values.Select(static pair => pair.Key + "=" + pair.Value)).Append('\n');
        }
    }

    // Walks the declarations in the order the framework applies them, so the file follows the real precedence.
    private struct DeclarationWriter : IStyleDeclarationVisitor
    {
        public VisualStateFlags State;
        public Theme Theme;
        public SortedDictionary<string, string> Values;

        public void Visit(Style style, StateTrigger? trigger, bool reachedFromDefaultStyle)
        {
            if (trigger == null)
            {
                Apply(style.Setters, Theme, Values, condition: string.Empty);
            }
            else if (trigger.Matches(State))
            {
                // A trigger that also compares a property is recorded beside the values it would replace.
                string condition = string.Concat(trigger.Conditions.Select(static condition =>
                    $" when {condition.Property.Name}={Describe(condition.Value)}"));
                Apply(trigger.Setters, Theme, Values, condition);
            }
        }
    }

    private static void Apply(
        IReadOnlyList<SetterBase> setters,
        Theme theme,
        SortedDictionary<string, string> values,
        string condition)
    {
        foreach (var declaration in setters)
        {
            // The system chooses the font and the accent, so only their presence is kept.
            string property = declaration.Property.Name;
            string name = property + condition;
            if (declaration is Setter setter)
            {
                if (setter.TargetName != null)
                {
                    name = setter.TargetName + "." + name;
                }

                values[name] = property.StartsWith("Font", StringComparison.Ordinal)
                    ? "set"
                    : setter.SourceProperty is MewProperty source
                        ? "reads " + source.Name
                        : Describe(setter.ResolveValue(theme, new Border()));
            }
            else
            {
                values.Remove(name);
            }
        }
    }

    private static string Describe(object? value) => value switch
    {
        null => "null",
        ControlTemplate => "template",
        Delegate => "delegate",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "null",
    };
}
