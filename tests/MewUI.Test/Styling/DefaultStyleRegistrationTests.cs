using Aprillz.MewUI;
using Aprillz.MewUI.Controls;

namespace MewUI.Test.Styling;

/// <summary>
/// A control outside the framework registers its default style through
/// <see cref="DefaultStyles.Register{TControl}"/>, and an application style layers over it.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class DefaultStyleRegistrationTests
{
    private static readonly Color DefaultBackground = Color.FromRgb(1, 2, 3);

    [TestMethod]
    public void RegisteredDefaultStyle_AppliesToTheControl()
    {
        var control = new RegisteredControl();
        var root = new StackPanel();
        root.Add(control);
        control.Measure(new Size(100, 100));

        Assert.AreEqual(DefaultBackground, control.Background);
        Assert.AreSame(DefaultStyles.GetStyle(typeof(RegisteredControl)), DefaultStyles.GetStyle(typeof(RegisteredControl)));
    }

    [TestMethod]
    public void DefaultStyleTargetingAnotherType_IsRejectedOnLookup()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() => DefaultStyles.GetStyle(typeof(MistargetedControl)));
    }

    private sealed class RegisteredControl : Control
    {
        private static readonly bool _registered = DefaultStyles.Register<RegisteredControl>(static () =>
            new Style(typeof(RegisteredControl))
            {
                Setters = [Setter.Create(BackgroundProperty, DefaultBackground)],
            });

        static RegisteredControl() { }
    }

    private sealed class MistargetedControl : Control
    {
        private static readonly bool _registered = DefaultStyles.Register<MistargetedControl>(static () =>
            new Style(typeof(Button)));

        static MistargetedControl() { }
    }
}
