using System.IO;
using System.Windows.Media;
using LittleSomeone.Core;

namespace LittleSomeone.Desktop;

public partial class App
{
    private readonly MediaPlayer SOUND_PLAYER = new();
    private DialogueBubble? _bubble;
    private DateTimeOffset _bubbleUntil;
    private ACTIVITY_KIND? _announcedActivity;

    private void PresentInteraction(string trigger, bool autonomous = false)
    {
        if (OverlaysHidden || (autonomous && (_preferences.Focus || _preferences.Observe)))
        {
            return;
        }
        DialogueLine? line = _simulation.Interact(trigger, autonomous);
        if (line is not null)
        {
            if (_experienceWindow is { IsVisible: true } window)
            {
                window.ShowDialogue(line);
            }
            else
            {
                _bubble ??= new DialogueBubble();
                _bubble.Display(line.Text, _simulation.State.CharacterPosition);
                _bubbleUntil = TIME_PROVIDER.GetUtcNow().AddSeconds(7);
            }
        }
        if (!_preferences.Mute && (!_preferences.Focus || !autonomous) && _content.Sounds.FirstOrDefault(item => item.Trigger == trigger) is { } sound)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Content", "Assets", sound.File);
            if (File.Exists(path))
            {
                SOUND_PLAYER.Close();
                SOUND_PLAYER.Open(new Uri(path, UriKind.Absolute));
                SOUND_PLAYER.Volume = sound.Volume;
                SOUND_PLAYER.Play();
            }
        }
    }

    private void RefreshInteraction(GameState state)
    {
        ACTIVITY_KIND? active = state.Activity.Stage == ACTIVITY_STAGE.ACTIVE ? state.Activity.Kind : null;
        if (_announcedActivity != active)
        {
            _announcedActivity = active;
            if (active is { } kind)
            {
                PresentInteraction("activity:" + kind, autonomous: true);
            }
        }
        if (_bubble is not { IsVisible: true } bubble)
        {
            return;
        }
        if (TIME_PROVIDER.GetUtcNow() >= _bubbleUntil || _preferences.Focus || OverlaysHidden)
        {
            bubble.Hide();
        }
        else
        {
            bubble.Topmost = !_preferences.DesktopLayer;
            bubble.MoveAboveCharacter(state.CharacterPosition);
        }
    }
}
