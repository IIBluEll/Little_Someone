using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LittleSomeone.Core;

namespace LittleSomeone.Desktop;

public partial class MainWindow : OverlayWindow
{
    private ACTIVITY_KIND? _activityPose;
    private ACTIVITY_GESTURE _gesture;
    private bool _isWalking;
    private bool _isUsingBall;
    private bool _isHobbyWorking;
    internal event EventHandler? Petted;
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
