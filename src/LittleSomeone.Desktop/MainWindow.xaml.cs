using System.Windows;
using System.Windows.Controls;
using System.IO;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using LittleSomeone.Core;

namespace LittleSomeone.Desktop;

public partial class MainWindow : OverlayWindow
{
    private ACTIVITY_KIND? _activityPose;
    private ACTIVITY_GESTURE _gesture;
    private bool _isWalking;
    private bool _isUsingBall;
    private bool _isHobbyWorking;
    private readonly Dictionary<ACTIVITY_KIND, (AnimationDefinition Definition, BitmapSource[] Frames, BitmapSource[]? Overlay)> SPRITES = [];
    internal event EventHandler? Petted;
    internal event EventHandler? DrawingNoticeClicked;
    internal bool HasSprites => SPRITES.Count > 0;
    protected override WorldPoint WindowAnchor => new(44, 76);

    public MainWindow()
    {
        InitializeComponent();
    }

    protected override void OnOverlayClicked()
    {
        _characterCanvas.BeginAnimation(OpacityProperty, new DoubleAnimation(0.58, 1, TimeSpan.FromMilliseconds(300)));
        Petted?.Invoke(this, EventArgs.Empty);
    }

    internal void SetOverlayMode(bool topmost, bool clickThrough)
    {
        Topmost = topmost;
        SetClickThrough(clickThrough);
    }

    internal void SetAppearance(PersonalLife life)
    {
        Brush fill = life.BodyColor switch
        {
            PREFERRED_COLOR.RED => Brushes.LightCoral,
            PREFERRED_COLOR.GREEN => new SolidColorBrush(Color.FromRgb(150, 222, 188)),
            PREFERRED_COLOR.YELLOW => Brushes.Khaki,
            PREFERRED_COLOR.PURPLE => Brushes.Plum,
            _ => Brushes.LightSkyBlue
        };
        _standingBody.Fill = _sittingBody.Fill = _sleepingBody.Fill = fill;
        _leftEye.RadiusX = _leftEye.RadiusY = _rightEye.RadiusX = _rightEye.RadiusY = life.RoundEyes ? 3 : 0;
        _leftSittingEye.RadiusX = _leftSittingEye.RadiusY = _rightSittingEye.RadiusX = _rightSittingEye.RadiusY = life.RoundEyes ? 3 : 0;
    }

    internal void LoadSprites(LifeContent content, string assetDirectory)
    {
        foreach (AnimationDefinition animation in content.Animations)
        {
            string path = Path.Combine(assetDirectory, animation.Image);
            if (!File.Exists(path))
            {
                continue;
            }
            try
            {
                BitmapSource[] frames = ReadSpriteFrames(path, animation.Frames);
                BitmapSource[]? overlay = null;
                if (animation.OverlayImage is { } file && File.Exists(Path.Combine(assetDirectory, file)))
                {
                    overlay = ReadSpriteFrames(Path.Combine(assetDirectory, file), animation.Frames);
                }
                SPRITES[animation.Activity] = (animation, frames, overlay);
            }
            catch (Exception exception) when (exception is IOException or NotSupportedException or ArgumentException or InvalidOperationException or FormatException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.WriteLine($"스프라이트를 읽을 수 없습니다. {animation.Id} · {exception.Message}");
            }
        }
    }

    private static BitmapSource[] ReadSpriteFrames(string path, SpriteFrame[] frames)
    {
        using FileStream source = File.OpenRead(path);
        BitmapImage image = new();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = source;
        image.EndInit();
        if (frames.Any(frame => frame.X + frame.Width > image.PixelWidth || frame.Y + frame.Height > image.PixelHeight))
        {
            throw new IOException("스프라이트 프레임이 이미지 밖에 있습니다.");
        }
        return frames.Select(frame => (BitmapSource)new CroppedBitmap(image, new Int32Rect(frame.X, frame.Y, frame.Width, frame.Height))).ToArray();
    }

    internal void SetSprite(ACTIVITY_KIND? activity, TimeSpan elapsed)
    {
        bool showing = false;
        bool showingOverlay = false;
        if (activity is { } kind && SPRITES.TryGetValue(kind, out var sprite))
        {
            int index = sprite.Definition.GetFrameIndex(elapsed);
            _spriteImg.Source = sprite.Frames[index];
            SpriteFrame frame = sprite.Definition.Frames[index];
            Canvas.SetLeft(_spriteImg, 8 + frame.OffsetX);
            Canvas.SetTop(_spriteImg, 4 + frame.OffsetY);
            if (sprite.Overlay is { } overlay)
            {
                _spriteOverlayImg.Source = overlay[index];
                Canvas.SetLeft(_spriteOverlayImg, 8 + frame.OffsetX);
                Canvas.SetTop(_spriteOverlayImg, 4 + frame.OffsetY);
                showingOverlay = true;
            }
            showing = true;
        }
        _spriteImg.Visibility = showing ? Visibility.Visible : Visibility.Collapsed;
        _spriteOverlayImg.Visibility = showingOverlay ? Visibility.Visible : Visibility.Collapsed;
        _standingCanvas.Opacity = _sittingCanvas.Opacity = _sleepingCanvas.Opacity = _hobbyCanvas.Opacity = showing ? 0 : 1;
        bool extraHobby = activity is { } active && PersonalLife.ToolFor(active).HasValue;
        _activityTag.Visibility = extraHobby && !showing ? Visibility.Visible : Visibility.Collapsed;
        if (extraHobby && !showing)
        {
            _activityLabel.Text = PersonalLife.ActivityName(activity!.Value);
        }
    }

    internal void SetDrawingNotice(bool show)
    {
        _drawingNotice.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnDrawingNoticeActioned(object sender, MouseButtonEventArgs args)
    {
        args.Handled = true;
        DrawingNoticeClicked?.Invoke(this, EventArgs.Empty);
    }

    internal void SetPresentation(ACTIVITY_KIND? pose, ACTIVITY_GESTURE gesture, bool isWalking, bool isUsingBall, bool isHobbyWorking, double horizontalMovement)
    {
        if (isWalking && Math.Abs(horizontalMovement) > 0.05)
        {
            _facingTrans.ScaleX = horizontalMovement < 0 ? -1 : 1;
        }
        if (_activityPose != pose || _isWalking != isWalking || _isUsingBall != isUsingBall)
        {
            UpdatePose(pose, isWalking, isUsingBall);
        }
        if (_isHobbyWorking != isHobbyWorking)
        {
            _isHobbyWorking = isHobbyWorking;
            _waterDrop.Visibility = isHobbyWorking ? Visibility.Visible : Visibility.Collapsed;
            _hobbyTrans.BeginAnimation(TranslateTransform.YProperty, isHobbyWorking ? Loop(0, -2, 260) : null);
        }
        if (_gesture != gesture)
        {
            _gesture = gesture;
            _restEyesTrans.X = gesture == ACTIVITY_GESTURE.LOOK_AROUND ? 4 : 0;
            _restTiltTrans.Angle = gesture == ACTIVITY_GESTURE.DOZE ? 7 : 0;
            DoubleAnimation? swing = gesture == ACTIVITY_GESTURE.SWING_FEET ? Loop(0, -3, 310) : null;
            _restFeetTrans.BeginAnimation(TranslateTransform.YProperty, swing);
        }
    }

    private void UpdatePose(ACTIVITY_KIND? pose, bool isWalking, bool isUsingBall)
    {
        bool wasResting = _activityPose == ACTIVITY_KIND.REST;
        bool wasSleeping = _activityPose == ACTIVITY_KIND.SLEEP;
        _activityPose = pose;
        _isWalking = isWalking;
        _isUsingBall = isUsingBall;
        bool isResting = pose == ACTIVITY_KIND.REST;
        bool isSleeping = pose == ACTIVITY_KIND.SLEEP;
        _standingCanvas.Visibility = isResting || isSleeping ? Visibility.Collapsed : Visibility.Visible;
        _sittingCanvas.Visibility = isResting ? Visibility.Visible : Visibility.Collapsed;
        _sleepingCanvas.Visibility = isSleeping ? Visibility.Visible : Visibility.Collapsed;
        _hobbyCanvas.Visibility = pose is ACTIVITY_KIND.DRAW or ACTIVITY_KIND.GARDEN ? Visibility.Visible : Visibility.Collapsed;
        _crayonCanvas.Visibility = pose == ACTIVITY_KIND.DRAW ? Visibility.Visible : Visibility.Collapsed;
        _wateringCanvas.Visibility = pose == ACTIVITY_KIND.GARDEN ? Visibility.Visible : Visibility.Collapsed;

        DoubleAnimation? motion = isWalking ? Loop(0, -2, 155) : null;
        if (pose == ACTIVITY_KIND.PLAY)
        {
            motion = isUsingBall ? Loop(0, 2, 420) : Loop(0, -7, 300);
        }
        _motionTrans.BeginAnimation(TranslateTransform.YProperty, motion);
        if (wasSleeping != isSleeping)
        {
            _sleepBreathTrans.BeginAnimation(ScaleTransform.ScaleYProperty, isSleeping ? Loop(1, 1.08, 1150) : null);
        }
        if (wasResting != isResting)
        {
            DoubleAnimationUsingKeyFrames? blink = null;
            if (isResting)
            {
                blink = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(5), RepeatBehavior = RepeatBehavior.Forever };
                blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.2, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.4))));
                blink.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.56))));
            }
            _blinkTrans.BeginAnimation(ScaleTransform.ScaleYProperty, blink);
        }
    }

    private static DoubleAnimation Loop(double from, double to, int milliseconds)
    {
        return new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
    }
}
