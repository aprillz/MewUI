using Aprillz.MewUI.Automation;

namespace Aprillz.MewUI.Controls;

partial class ItemContainer
{
    protected override AutomationPeer? OnCreateAutomationPeer()
    {
        if (ItemsControlAutomationPeer.OwningItemsControl(this) is SelectingItemsControl and not NavigationList)
        {
            return new SelectingItemAutomationPeer(this);
        }
        else
        {
            return new ItemContainerAutomationPeer(this);
        }
    }
}
