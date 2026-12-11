using System.Windows.Controls;

namespace Bench;

public partial class NodifyView : UserControl
{
    public NodifyView(bool minimap)
    {
        InitializeComponent();
        // Taken out of the tree before the first layout: its items are never generated.
        if (!minimap) Root.Children.Remove(Map);
    }
}
