using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace UsbInspector_App.Controls;

/// <summary>A button that shows, and tells assistive technology, whether it is the current selection.</summary>
public sealed partial class SelectableCard : Button
{
    public static readonly DependencyProperty IsSelectedProperty = DependencyProperty.Register(
        nameof(IsSelected), typeof(bool), typeof(SelectableCard),
        new PropertyMetadata(false, (d, _) => ((SelectableCard)d).UpdateState()));

    public bool IsSelected
    {
        get => (bool)GetValue(IsSelectedProperty);
        set => SetValue(IsSelectedProperty, value);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        UpdateState();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private void UpdateState() => VisualStateManager.GoToState(this, IsSelected ? "Selected" : "Unselected", useTransitions: false);

    private sealed partial class Peer(SelectableCard owner) : ButtonAutomationPeer(owner), ISelectionItemProvider
    {
        public bool IsSelected => owner.IsSelected;
        public IRawElementProviderSimple? SelectionContainer => null;

        public void Select() => Invoke();
        public void AddToSelection() => Invoke();

        public void RemoveFromSelection()
        {
            // Something is always selected; choosing another item is the way to deselect this one.
        }

        protected override object GetPatternCore(PatternInterface patternInterface)
            => patternInterface == PatternInterface.SelectionItem ? this : base.GetPatternCore(patternInterface);
    }
}
