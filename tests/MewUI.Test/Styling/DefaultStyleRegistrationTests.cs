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

    [TestMethod]
    public void AFactoryThatAsksForItsOwnStyle_IsRejected()
    {
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => DefaultStyles.GetStyle(typeof(SelfDerivedControl)));
        Assert.Contains(nameof(SelfDerivedControl), error.Message);
    }

    [TestMethod]
    public void AFactoryThatRegistersItsTypeAgain_RunsOnce()
    {
        Assert.IsNotNull(DefaultStyles.GetStyle(typeof(ReregisteringControl)));
        Assert.AreEqual(1, ReregisteringControl.Runs);
    }

    private sealed class ReregisteringControl : Control
    {
        public static int Runs;

        private static readonly bool _registered = DefaultStyles.Register<ReregisteringControl>(Build);

        static ReregisteringControl() { }

        private static Style Build()
        {
            // A store that waited for the registration to settle would never end.
            if (++Runs < 100)
            {
                DefaultStyles.Register<ReregisteringControl>(static () => Build());
            }

            return new Style(typeof(ReregisteringControl));
        }
    }

    [TestMethod]
    public void AFactoryMayWaitForAStaticConstructorAnotherThreadRuns()
    {
        var create = new Thread(static () => _ = new SlowControl()) { IsBackground = true };
        create.Start();
        SlowGate.Entered.Wait();
        var lookup = new Thread(static () => DefaultStyles.GetStyle(typeof(SlowPartOwner))) { IsBackground = true };
        lookup.Start();
        SlowGate.FactoryEntered.Wait();
        SlowGate.MayRegister.Set();

        Assert.IsTrue(create.Join(5000) && lookup.Join(5000), "the lookup held its lock while the factory ran");
    }

    private sealed class SelfDerivedControl : Control
    {
        private static readonly bool _registered = DefaultStyles.Register<SelfDerivedControl>(static () =>
            Style.DeriveFromDefault<SelfDerivedControl>());

        static SelfDerivedControl() { }
    }

    private static class SlowGate
    {
        public static readonly ManualResetEventSlim Entered = new();
        public static readonly ManualResetEventSlim MayRegister = new();
        public static readonly ManualResetEventSlim FactoryEntered = new();
    }

    private sealed class SlowControl : Control
    {
        public static readonly MewProperty<int> PartProperty;

        static SlowControl()
        {
            SlowGate.Entered.Set();
            SlowGate.MayRegister.Wait();
            PartProperty = MewProperty<int>.Register<SlowControl>("Part", 0);
            DefaultStyles.Register<SlowControl>(static () => new Style(typeof(SlowControl)));
        }
    }

    private sealed class SlowPartOwner : Control
    {
        private static readonly bool _registered = DefaultStyles.Register<SlowPartOwner>(static () =>
        {
            SlowGate.FactoryEntered.Set();
            return new Style(typeof(SlowPartOwner)) { Setters = [Setter.ForTarget("part", SlowControl.PartProperty, 1)] };
        });

        static SlowPartOwner() { }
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
