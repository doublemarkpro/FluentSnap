using Microsoft.UI.Xaml.Controls;

namespace FluentSnap.Controls;

public sealed partial class CaptureArt : UserControl
{
    private ArtPalette? _palette;

    public CaptureArt() => InitializeComponent();

    internal void ApplyAccent(uint? rgb)
    {
        if (rgb == null && _palette == null) return;
        (_palette ??= new ArtPalette(Scene)).Apply(rgb);
    }
}
