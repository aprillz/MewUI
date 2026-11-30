using Aprillz.MewUI;
using Aprillz.MewUI.Automation;
using Aprillz.MewUI.Controls;
using MewUI.Test.Infrastructure;

namespace MewUI.Test.Automation;

/// <summary>
/// The attached description reaches the peer, a live region announces changes inside it, notifications reach the
/// consumers, and an application derives its own peer from a framework one.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class AutomationDescriptionTests
{
    private static AutomationPeer PeerOf(UIElement element)
    {
        var peer = element.GetAutomationPeer();
        Assert.IsNotNull(peer);
        return peer;
    }

    [TestMethod]
    public void Peer_ReadsTheAttachedProperties()
    {
        var button = new Button { Content = new TextBlock { Text = "Save" } };
        var peer = PeerOf(button);
        Assert.AreEqual(-1, peer.GetPositionInSet());
        Assert.AreEqual(AutomationHeadingLevel.None, peer.GetHeadingLevel());
        Assert.AreEqual(string.Empty, peer.GetLocalizedControlType());

        AutomationProperties.SetLiveSetting(button, AutomationLiveSetting.Assertive);
        AutomationProperties.SetItemStatus(button, "busy");
        AutomationProperties.SetPositionInSet(button, 2);
        AutomationProperties.SetSizeOfSet(button, 5);
        AutomationProperties.SetHeadingLevel(button, AutomationHeadingLevel.Level3);
        AutomationProperties.SetIsRequiredForForm(button, true);
        AutomationProperties.SetLocalizedControlType(button, "tile");

        Assert.AreEqual(AutomationLiveSetting.Assertive, peer.GetLiveSetting());
        Assert.AreEqual("busy", peer.GetItemStatus());
        Assert.AreEqual(2, peer.GetPositionInSet());
        Assert.AreEqual(5, peer.GetSizeOfSet());
        Assert.AreEqual(AutomationHeadingLevel.Level3, peer.GetHeadingLevel());
        Assert.IsTrue(peer.IsRequiredForForm());
        Assert.AreEqual("tile", peer.GetLocalizedControlType());
    }

    [TestMethod]
    public void LiveRegion_AnnouncesAChangeOfItsText()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI backend is Windows-only.");
        }

        var live = new TextBlock { Text = "0 results" };
        AutomationProperties.SetLiveSetting(live, AutomationLiveSetting.Polite);
        var quiet = new TextBlock { Text = "quiet" };
        var window = HeadlessWindow.Create(200, 100);
        window.Content = new StackPanel().Children(live, quiet);
        window.PerformLayout();
        PeerOf(live);
        PeerOf(quiet);
        var recorder = new Recorder();
        AutomationEvents.AddSink(recorder);
        try
        {
            live.Text = "3 results";
            quiet.Text = "still quiet";

            Assert.HasCount(1, recorder.LiveRegions);
            Assert.AreSame(PeerOf(live), recorder.LiveRegions[0]);
        }
        finally
        {
            AutomationEvents.RemoveSink(recorder);
        }
    }

    [TestMethod]
    public void Notification_ReachesTheConsumers()
    {
        var button = new Button();
        var recorder = new Recorder();
        AutomationEvents.AddSink(recorder);
        try
        {
            PeerOf(button).RaiseNotification(
                AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent, "Saved", "save");
            CollectionAssert.AreEqual(new[] { "ActionCompleted|MostRecent|Saved|save" }, recorder.Notifications);
        }
        finally
        {
            AutomationEvents.RemoveSink(recorder);
        }
    }

    private sealed class TileButton : Button
    {
        protected override AutomationPeer? OnCreateAutomationPeer() => new TilePeer(this);
    }

    private sealed class TilePeer(TileButton owner) : ButtonAutomationPeer(owner)
    {
        protected override string GetLocalizedControlTypeCore() => "tile";
    }

    [TestMethod]
    public void ADerivedPeer_KeepsThePatternOfItsBase()
    {
        var tile = new TileButton { Content = new TextBlock { Text = "Open" } };
        int clicks = 0;
        tile.Click += () => clicks++;
        var peer = PeerOf(tile);

        peer.GetProvider<IInvokeProvider>()!.Invoke();

        Assert.AreEqual(1, clicks);
        Assert.AreEqual("Open", peer.GetName());
        Assert.AreEqual("tile", peer.GetLocalizedControlType());
    }

    private sealed class Recorder : IAutomationEventSink
    {
        public List<AutomationPeer> LiveRegions { get; } = [];

        public List<string> Notifications { get; } = [];

        public void OnPropertyChanged(AutomationPeer peer, AutomationProperty property, object? oldValue, object? newValue)
        {
        }

        public void OnStructureChanged(AutomationPeer peer)
        {
        }

        public void OnFocusChanged(AutomationPeer peer)
        {
        }

        public void OnEvent(AutomationPeer peer, AutomationEventKind kind)
        {
            if (kind == AutomationEventKind.LiveRegionChanged)
            {
                LiveRegions.Add(peer);
            }
        }

        public void OnNotification(AutomationPeer peer, AutomationNotificationKind kind, AutomationNotificationProcessing processing, string text, string activityId)
            => Notifications.Add($"{kind}|{processing}|{text}|{activityId}");
    }
}
