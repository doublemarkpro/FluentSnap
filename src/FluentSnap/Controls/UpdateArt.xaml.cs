using Microsoft.UI.Xaml.Controls;

namespace FluentSnap.Controls;

public sealed partial class UpdateArt : UserControl
{
    public UpdateArt()
    {
        InitializeComponent();
        if (AppTheme.ArtColor is uint rgb) new ArtPalette(Scene).Apply(rgb);
    }
}
