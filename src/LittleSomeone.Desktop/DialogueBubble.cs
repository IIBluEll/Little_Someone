using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LittleSomeone.Core;

namespace LittleSomeone.Desktop;

internal sealed class DialogueBubble : OverlayWindow
{
    private readonly TextBlock MESSAGE = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Black };
    protected override WorldPoint WindowAnchor => new(110, 54);

    internal DialogueBubble()
    {
        Width = 220;
        Height = 58;
        Topmost = true;
        Content = new Border { Child = MESSAGE, Background = Brushes.AntiqueWhite, BorderBrush = Brushes.Tan, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5), Padding = new Thickness(8) };
        MESSAGE.TextTrimming = TextTrimming.CharacterEllipsis;
    }

    protected override void OnSourceInitialized(EventArgs args)
    {
        base.OnSourceInitialized(args);
        SetClickThrough(true);
    }

    internal void Display(string text, WorldPoint position)
    {
        MESSAGE.Text = text;
        MoveAboveCharacter(position);
        if (!IsVisible)
        {
            Show();
        }
    }

    internal void MoveAboveCharacter(WorldPoint position)
    {
        WorldPoint above = new(position.X, position.Y - 70);
        MoveToAnchor(FitAnchorToWorkArea(above));
    }
}
