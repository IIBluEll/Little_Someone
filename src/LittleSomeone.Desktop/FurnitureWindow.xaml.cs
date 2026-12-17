using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LittleSomeone.Core;

namespace LittleSomeone.Desktop;

public partial class FurnitureWindow : OverlayWindow
{
    private const double DESIGN_WIDTH = 128;
    private const double DESIGN_HEIGHT = 84;
    private bool _isEditing;
    private bool _isLocked;
    private bool _isInUse;
    internal FURNITURE_KIND Kind { get; }
    internal string FurnitureName { get; }
    protected override WorldPoint WindowAnchor => new(Width / 2, Height * 48 / DESIGN_HEIGHT);

    internal FurnitureWindow(FURNITURE_KIND kind)
    {
        InitializeComponent();
        Kind = kind;
        FurnitureName = kind switch
        {
            FURNITURE_KIND.CUSHION => "방석",
            FURNITURE_KIND.BED => "침대",
            FURNITURE_KIND.BALL => "장난감 공",
            FURNITURE_KIND.DRAWING_DESK => "그림 탁자",
            _ => "화분"
        };
        Title = $"Little Someone {FurnitureName}";
        _cushionCanvas.Visibility = kind == FURNITURE_KIND.CUSHION ? Visibility.Visible : Visibility.Collapsed;
        _bedCanvas.Visibility = kind == FURNITURE_KIND.BED ? Visibility.Visible : Visibility.Collapsed;
        _ballCanvas.Visibility = kind == FURNITURE_KIND.BALL ? Visibility.Visible : Visibility.Collapsed;
        _drawingDeskCanvas.Visibility = kind == FURNITURE_KIND.DRAWING_DESK ? Visibility.Visible : Visibility.Collapsed;
        _planterCanvas.Visibility = kind == FURNITURE_KIND.PLANTER ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override void OnSourceInitialized(EventArgs eventArgs)
    {
        base.OnSourceInitialized(eventArgs);
        SetClickThrough(true);
    }

    internal void SetEditing(bool isEditing, bool isLocked, bool pinned = false)
    {
        Topmost = isEditing || pinned;
        if (_isEditing == isEditing && _isLocked == isLocked)
        {
            return;
        }
        _isEditing = isEditing;
        _isLocked = isLocked;
        SetClickThrough(!isEditing || isLocked);
        _editingOutline.Visibility = isEditing ? Visibility.Visible : Visibility.Collapsed;
        _editingOutline.Stroke = isLocked ? Brushes.Gray : Brushes.DeepSkyBlue;
    }

    internal void SetScale(int scalePercent)
    {
        double width = DESIGN_WIDTH * scalePercent / 100;
        if (Width == width)
        {
            return;
        }
        Width = width;
        Height = DESIGN_HEIGHT * scalePercent / 100;
        UpdateLayout();
    }

    internal WorldBounds GetBedArea(WorldPoint position)
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        double widthScale = Width / DESIGN_WIDTH * dpi.DpiScaleX;
        double heightScale = Height / DESIGN_HEIGHT * dpi.DpiScaleY;
        return new WorldBounds(position.X - 54 * widthScale, position.Y - 30 * heightScale, position.X + 54 * widthScale, position.Y + 28 * heightScale);
    }

    internal void SetInUse(bool isInUse)
    {
        if (Kind != FURNITURE_KIND.BALL || _isInUse == isInUse)
        {
            return;
        }
        _isInUse = isInUse;
        DoubleAnimation? nudge = isInUse ? new DoubleAnimation(0, 7, TimeSpan.FromMilliseconds(420)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever } : null;
        _ballTrans.BeginAnimation(TranslateTransform.XProperty, nudge);
    }

    internal void SetPlant(GardenPlant? plant)
    {
        _sproutCanvas.Visibility = plant?.SproutedAtUtc is not null ? Visibility.Visible : Visibility.Collapsed;
        _flowerCanvas.Visibility = plant?.BloomedAtUtc is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void ShowWork(bool show)
    {
        _displayedWork.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }
}
