using System.Globalization;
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

            foreach (var state in _states)
            {
                var values = new SortedDictionary<string, string>(StringComparer.Ordinal);
                Collect(style, state, theme, values);
                builder.Append(type.FullName).Append(" [").Append(state).Append("] ")
                    .AppendJoin("; ", values.Select(static pair => pair.Key + "=" + pair.Value)).Append('\n');
            }
        }

        return builder.ToString();
    }

    private static void Collect(Style style, VisualStateFlags state, Theme theme, SortedDictionary<string, string> values)
    {
        if (style.BasedOn != null)
        {
            Collect(style.BasedOn, state, theme, values);
        }

        Apply(style.Setters, theme, values, condition: string.Empty);
        foreach (var trigger in style.Triggers)
        {
            if (trigger.Matches(state))
            {
                // A trigger that also compares a property is recorded beside the values it would replace.
                string condition = string.Concat(trigger.Conditions.Select(static condition =>
                    $" when {condition.Property.Name}={Describe(condition.Value)}"));
                Apply(trigger.Setters, theme, values, condition);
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
                    : Describe(setter.ResolveValue(theme));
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
