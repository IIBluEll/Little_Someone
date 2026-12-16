using System.Windows.Media.Animation;

namespace LittleSomeone.Desktop;

public partial class MainWindow : OverlayWindow
{
    public MainWindow()
    {
        InitializeComponent();
    }

    protected override void OnOverlayClicked()
    {
        _characterCanvas.BeginAnimation(OpacityProperty, new DoubleAnimation(0.58, 1, TimeSpan.FromMilliseconds(300)));
    }
}
