using Aprillz.MewUI.Automation;

namespace Aprillz.MewUI.Controls;

partial class SelectingItemsControl
{
    protected override AutomationPeer? OnCreateAutomationPeer() => new SelectingItemsControlAutomationPeer(this);
}
