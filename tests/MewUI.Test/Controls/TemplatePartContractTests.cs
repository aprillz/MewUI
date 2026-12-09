using System.Reflection;

using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Controls;

/// <summary>
/// Every part a control looks up is declared with <see cref="TemplatePartAttribute"/>, named by the
/// convention, and enforced when a template is applied.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class TemplatePartContractTests
{
    private const string PART_PREFIX = "PART_";

    private static IEnumerable<Type> PublicControls()
        => typeof(Control).Assembly.GetTypes()
            .Where(type => type.IsPublic && type.IsSubclassOf(typeof(Control)))
            .OrderBy(type => type.Name, StringComparer.Ordinal);

    private static IEnumerable<FieldInfo> PartConstants(Type type)
        => type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string) && field.Name.StartsWith(PART_PREFIX, StringComparison.Ordinal));

    private static string ConventionalValue(string constantName)
        => PART_PREFIX + string.Concat(constantName[PART_PREFIX.Length..]
            .Split('_')
            .Select(word => word[..1] + word[1..].ToLowerInvariant()));

    [TestMethod]
    public void PartConstantsFollowTheNamingConvention()
    {
        foreach (var type in PublicControls())
        {
            foreach (var field in PartConstants(type))
            {
                Assert.AreEqual(ConventionalValue(field.Name), (string)field.GetRawConstantValue()!, $"{type.Name}.{field.Name}");
            }
        }
    }

    [TestMethod]
    public void EveryPartConstantIsDeclaredAndEveryDeclarationHasAConstant()
    {
        int declared = 0;
        foreach (var type in PublicControls())
        {
            var constants = PartConstants(type).Select(field => (string)field.GetRawConstantValue()!).ToList();
            var attributes = type.GetCustomAttributes<TemplatePartAttribute>(inherit: false).ToList();

            foreach (var name in constants)
            {
                Assert.IsTrue(attributes.Any(attribute => attribute.Name == name), $"{type.Name} has no TemplatePart declaration for '{name}'");
            }

            foreach (var attribute in attributes)
            {
                CollectionAssert.Contains(constants, attribute.Name, $"{type.Name} declares '{attribute.Name}' without a constant of its own");
                Assert.IsTrue(typeof(Element).IsAssignableFrom(attribute.Type), $"{type.Name} '{attribute.Name}' is not an element type");
                declared++;
            }
        }

        Assert.IsGreaterThan(0, declared);
    }

    public static IEnumerable<object[]> DeclaredParts()
    {
        foreach (var type in PublicControls())
        {
            if (type.IsAbstract || type.GetConstructor(Type.EmptyTypes) == null)
            {
                continue;
            }

            foreach (var attribute in type.GetCustomAttributes<TemplatePartAttribute>(inherit: true))
            {
                yield return [type, attribute.Name, attribute.Type, attribute.IsRequired];
            }
        }
    }

    public static string PartName(MethodInfo method, object[] data)
        => $"{method.Name}({((Type)data[0]).Name}, {data[1]})";

    private static Window Apply(Type controlType, Func<ControlTemplateContext, Element> build)
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var control = (Control)Activator.CreateInstance(controlType)!;
        control.Template = new DelegateControlTemplate<Control>((owner, context) => build(context));
        var window = HeadlessWindow.Create(300, 200);
        window.Content = control;
        window.PerformLayout();
        return window;
    }

    [TestMethod]
    [DynamicData(nameof(DeclaredParts), DynamicDataDisplayName = nameof(PartName))]
    public void AMissingPartFailsOnlyWhenRequired(Type controlType, string name, Type partType, bool required)
    {
        if (required)
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => Apply(controlType, static context => new Border()));
        }
        else if (!DeclaredParts().Any(part => (Type)part[0] == controlType && (bool)part[3]))
        {
            Apply(controlType, static context => new Border()).Close();
        }
    }

    [TestMethod]
    [DynamicData(nameof(DeclaredParts), DynamicDataDisplayName = nameof(PartName))]
    public void APartOfAnotherTypeFails(Type controlType, string name, Type partType, bool required)
    {
        // A part typed as a base every element shares has no wrong type to try.
        if (partType.IsAssignableFrom(typeof(Rectangle)))
        {
            return;
        }

        var others = controlType.GetCustomAttributes<TemplatePartAttribute>(inherit: true)
            .Where(part => part.Name != name)
            .ToList();
        var exception = Assert.ThrowsExactly<InvalidOperationException>(() => Apply(controlType, context =>
        {
            var root = new StackPanel();
            var wrong = new Rectangle();
            context.Register(name, wrong);
            root.Add(wrong);
            foreach (var other in others)
            {
                var part = (Element)Activator.CreateInstance(other.Type.IsAbstract ? typeof(Border) : other.Type)!;
                context.Register(other.Name, part);
                root.Add(part);
            }

            return root;
        }));
        StringAssert.Contains(exception.Message, name);
    }
}
