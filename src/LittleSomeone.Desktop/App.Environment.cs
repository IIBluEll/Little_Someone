using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using LittleSomeone.Core;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace LittleSomeone.Desktop;

public partial class App
{
    private DesktopPreferences _preferences = new();
    private ActivityDefinition[] _definitions = [];
    private LifeContent _content = new();
    private bool _autoHidden;
    private bool _suspended;
    private long _lastEnvironmentTimestamp;
    private WorldPoint? _perch;
    private DesktopNative.WindowRect? _foregroundArea;

    private bool OverlaysHidden => _preferences.HideAll || _autoHidden;
    private Forms.Screen[] AllowedScreens
    {
        get
        {
            Forms.Screen[] screens = Forms.Screen.AllScreens.Where(screen => _preferences.DisabledMonitors?.Contains(screen.DeviceName) != true).ToArray();
            return screens.Length == 0 ? [Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0]] : screens;
        }
    }

    private LifeContent LoadLifeContent()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Content", "Life.json");
        if (!File.Exists(path))
        {
            return new LifeContent();
        }
        using FileStream input = File.OpenRead(path);
        return LifeContent.Read(input);
    }

    private void AddEnvironmentMenus(Forms.ContextMenuStrip menu)
    {
        Forms.ToolStripMenuItem display = new("화면과 작업 환경");
        AddDisplayToggle(display, "바탕화면 모드", () => _preferences.DesktopLayer, value => _preferences with { DesktopLayer = value });
        AddDisplayToggle(display, "관상 모드", () => _preferences.Observe, value => _preferences with { Observe = value });
        AddDisplayToggle(display, "집중 모드", () => _preferences.Focus, value => _preferences with { Focus = value });
        AddDisplayToggle(display, "가구 숨김", () => _preferences.HideFurniture, value => _preferences with { HideFurniture = value });
        AddDisplayToggle(display, "전체 숨김", () => _preferences.HideAll, value => _preferences with { HideAll = value });
        AddDisplayToggle(display, "전체 화면 자동 숨김", () => _preferences.AutoHide, value => _preferences with { AutoHide = value });
        AddDisplayToggle(display, "소리 끄기", () => _preferences.Mute, value => _preferences with { Mute = value });
        AddDisplayToggle(display, "느긋한 생활 리듬", () => _preferences.EverydayTiming, value => _preferences with { EverydayTiming = value });
        AddDisplayToggle(display, "그림 탁자에 작품을 남겨도 됨", () => _preferences.DisplayWorkOnDesk, value => _preferences with { DisplayWorkOnDesk = value });
        Forms.ToolStripMenuItem monitors = new("활동 허용 모니터");
        monitors.DropDownOpening += (_, _) =>
        {
            foreach (Forms.ToolStripItem old in monitors.DropDownItems.Cast<Forms.ToolStripItem>().ToArray())
            {
                old.Dispose();
            }
            foreach (Forms.Screen screen in Forms.Screen.AllScreens)
            {
                bool allowed = _preferences.DisabledMonitors?.Contains(screen.DeviceName) != true;
                Forms.ToolStripMenuItem item = new($"{screen.DeviceName} ({screen.Bounds.Width}×{screen.Bounds.Height})") { Checked = allowed, Enabled = !allowed || AllowedScreens.Length > 1 };
                item.Click += (_, _) =>
                {
                    string[] disabled = _preferences.DisabledMonitors ?? [];
                    SetPreferences(_preferences with { DisabledMonitors = allowed ? [.. disabled, screen.DeviceName] : disabled.Where(name => name != screen.DeviceName).ToArray() });
                };
                monitors.DropDownItems.Add(item);
            }
        };
        display.DropDownItems.Add(monitors);
        display.DropDownItems.Add("활동 금지 영역…", null, (_, _) => EditRestrictedAreas());
        display.DropDownItems.Add("실행 상태…", null, (_, _) => ShowDiagnostics());
        menu.Items.Add(display);
        Forms.ToolStripMenuItem data = new("생활 저장본");
        data.DropDownItems.Add("내보내기…", null, (_, _) => ExportSave());
        data.DropDownItems.Add("가져오기…", null, (_, _) => ImportSave());
        data.DropDownItems.Add("새로운 첫 만남…", null, (_, _) => ResetLife());
        menu.Items.Add(data);
    }

    private void AddDisplayToggle(Forms.ToolStripMenuItem menu, string title, Func<bool> current, Func<bool, DesktopPreferences> change)
    {
        Forms.ToolStripMenuItem item = new(title) { Checked = current() };
        item.Click += (_, _) => SetPreferences(change(!current()));
        menu.DropDownOpening += (_, _) => item.Checked = current();
        menu.DropDownItems.Add(item);
    }

    private void SetPreferences(DesktopPreferences preferences)
    {
        CancelPointerInteractions();
        AdvanceToNow();
        _preferences = preferences;
        _simulation.Focused = preferences.Focus;
        _simulation.EverydayTiming = preferences.EverydayTiming;
        if (preferences.Mute || preferences.Focus)
        {
            SOUND_PLAYER.Stop();
        }
        UpdateEnvironment(force: true);
        OnDisplayLayoutChanged();
        UpdateTraySaveStatus();
    }

    private void UpdateEnvironment(bool force = false)
    {
        long timestamp = TIME_PROVIDER.GetTimestamp();
        if (!force && TIME_PROVIDER.GetElapsedTime(_lastEnvironmentTimestamp, timestamp) < TimeSpan.FromMilliseconds(650))
        {
            return;
        }
        _lastEnvironmentTimestamp = timestamp;
        (DesktopNative.WindowRect? area, bool fullscreen) = DesktopNative.GetForegroundPlacement();
        _foregroundArea = area;
        bool autoHidden = _preferences.AutoHide && fullscreen;
        bool visibilityChanged = autoHidden != _autoHidden;
        _autoHidden = autoHidden;
        GameState state = _simulation.State;
        WorldPoint? nextPerch = FindPerch(state.Activity.Perching ? state.Activity.Destination : state.CharacterPosition);
        if (_perch != nextPerch)
        {
            _perch = nextPerch;
            if (state.Activity.Perching)
            {
                ApplyPlacement(state.CharacterPosition, state.Furniture);
            }
        }
        if (visibilityChanged || force)
        {
            UpdateOverlayVisibility();
        }
    }

    private void UpdateOverlayVisibility()
    {
        _characterWindow.SetOverlayMode(!_preferences.DesktopLayer, _preferences.Observe || _isEditing);
        if (OverlaysHidden && _characterWindow.IsVisible)
        {
            CancelPointerInteractions();
            _characterWindow.Hide();
            _bubble?.Hide();
            SOUND_PLAYER.Stop();
        }
        else if (!OverlaysHidden && !_characterWindow.IsVisible)
        {
            _characterWindow.MoveToAnchor(_simulation.State.CharacterPosition);
            _characterWindow.Show();
        }
        RenderFurniture();
    }

    private void UpdateCharacterLayer(GameState state)
    {
        bool topmost = !_preferences.DesktopLayer;
        if (topmost && !_isEditing && !_preferences.HideFurniture && state.Activity is { Stage: ACTIVITY_STAGE.ACTIVE, TargetFurnitureId: { } id } &&
            state.Furniture.FirstOrDefault(item => item.Id == id) is { } furniture && _preferences.Pinned?.Contains(furniture.Kind) != true && _foregroundArea is { } foreground &&
            state.CharacterPosition.X >= foreground.Left && state.CharacterPosition.X <= foreground.Right &&
            state.CharacterPosition.Y >= foreground.Top && state.CharacterPosition.Y <= foreground.Bottom)
        {
            topmost = false;
        }
        _characterWindow.SetOverlayMode(topmost, _preferences.Observe || _isEditing);
    }

    private WorldPoint? FindPerch(WorldPoint position)
    {
        if (_preferences.Focus || OverlaysHidden)
        {
            return null;
        }
        Forms.Screen screen = Forms.Screen.FromPoint(new System.Drawing.Point((int)position.X, (int)position.Y));
        WorldBounds bounds = _characterWindow.GetAnchorBounds(screen);
        if (_foregroundArea is { } window && window.Right - window.Left > 120 && window.Top >= bounds.Top && window.Top <= bounds.Bottom &&
            window.Right > bounds.Left && window.Left < bounds.Right)
        {
            return new WorldPoint(Math.Clamp(position.X, Math.Max(window.Left, bounds.Left), Math.Min(window.Right, bounds.Right)), window.Top);
        }
        if (screen.WorkingArea.Top > screen.Bounds.Top)
        {
            return new WorldPoint(Math.Clamp(position.X, bounds.Left, bounds.Right), bounds.Top);
        }
        if (screen.WorkingArea.Left > screen.Bounds.Left || screen.WorkingArea.Right < screen.Bounds.Right)
        {
            double side = screen.WorkingArea.Left > screen.Bounds.Left ? bounds.Left : bounds.Right;
            return new WorldPoint(side, Math.Clamp(position.Y, bounds.Top, bounds.Bottom));
        }
        return new WorldPoint(Math.Clamp(position.X, bounds.Left, bounds.Right), bounds.Bottom);
    }

    private LifeSpace BuildLifeSpace(WorldPoint characterPosition, WorldBounds? bedArea)
    {
        Forms.Screen[] screens = AllowedScreens;
        WorldPoint? perch = _perch;
        if (perch is { } position && position.DistanceTo(characterPosition) > 500)
        {
            perch = null;
        }
        if (screens.Length == 1)
        {
            return new LifeSpace(_characterWindow.GetAnchorBounds(screens[0]), bedArea, Blocked: _preferences.Restricted, Perch: perch);
        }
        WorldBounds[] regions = screens.Select(screen => new WorldBounds(screen.WorkingArea.Left, screen.WorkingArea.Top, screen.WorkingArea.Right, screen.WorkingArea.Bottom)).ToArray();
        WorldBounds outer = new(regions.Min(area => area.Left), regions.Min(area => area.Top), regions.Max(area => area.Right), regions.Max(area => area.Bottom));
        return new LifeSpace(outer, bedArea, regions, _preferences.Restricted, perch);
    }

    private void OnSystemDisplayChangedActioned(object? sender, EventArgs args)
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!_suspended && _trayIcon is not null)
            {
                OnDisplayLayoutChanged();
            }
        });
    }

    private void OnDisplayLayoutChanged()
    {
        CancelPointerInteractions();
        GameState state = _simulation.State;
        ApplyPlacement(state.CharacterPosition, state.Furniture.Select(FitFurniture).ToArray());
        UpdateOverlayVisibility();
        RefreshCharacter();
    }

    private void OnPowerModeChangedActioned(object sender, PowerModeChangedEventArgs args)
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (_trayIcon is null)
            {
                return;
            }
            if (args.Mode == PowerModes.Suspend && !_suspended)
            {
                CancelPointerInteractions();
                AdvanceToNow();
                _suspended = true;
                GAME_TIMER.Stop();
                UpdateTraySaveStatus();
            }
            else if (args.Mode == PowerModes.Resume && _suspended)
            {
                _suspended = false;
                OnDisplayLayoutChanged();
                GameState state = _simulation.State;
                _simulation.AdvanceOffline(TIME_PROVIDER.GetUtcNow(), GetLifeSpace(state.CharacterPosition, state.Furniture));
                _lastUpdateTimestamp = TIME_PROVIDER.GetTimestamp();
                UpdateEnvironment(force: true);
                UpdateTraySaveStatus();
                GAME_TIMER.Start();
            }
        });
    }

    private void EditRestrictedAreas()
    {
        string initial = string.Join(Environment.NewLine, (_preferences.Restricted ?? []).Select(area => FormattableString.Invariant($"{area.Left},{area.Top},{area.Right},{area.Bottom}")));
        Window dialog = new() { Title = "활동 금지 영역", Width = 490, Height = 310, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        DockPanel panel = new() { Margin = new Thickness(16) };
        TextBlock hint = new() { Text = "화면 좌표를 한 줄에 왼쪽, 위, 오른쪽, 아래 순으로 입력하세요. 빈 목록은 제한을 해제합니다.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(hint, Dock.Top);
        panel.Children.Add(hint);
        Button apply = new() { Content = "적용", Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(apply, Dock.Bottom);
        panel.Children.Add(apply);
        TextBox input = new() { Text = initial, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        panel.Children.Add(input);
        dialog.Content = panel;
        apply.Click += (_, _) =>
        {
            List<WorldBounds> blocked = [];
            foreach (string line in input.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string[] pieces = line.Split(',');
                if (pieces.Length != 4 || !pieces.All(piece => int.TryParse(piece, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
                {
                    hint.Text = "각 줄은 쉼표로 구분한 정수 네 개여야 합니다.";
                    return;
                }
                int[] coordinates = pieces.Select(piece => int.Parse(piece, CultureInfo.InvariantCulture)).ToArray();
                blocked.Add(new WorldBounds(coordinates[0], coordinates[1], coordinates[2], coordinates[3]));
            }
            DesktopPreferences updated = _preferences with { Restricted = blocked.ToArray() };
            if (!updated.IsValid())
            {
                hint.Text = "폭과 높이가 양수인 영역을 최대 32개까지 지정할 수 있습니다.";
                return;
            }
            WorldBounds[] allowed = AllowedScreens.Select(screen => _characterWindow.GetAnchorBounds(screen)).ToArray();
            if (!allowed.Any(bounds => new LifeSpace(bounds, null, Blocked: updated.Restricted).FindAllowedPoint(_simulation.State.CharacterPosition).HasValue))
            {
                hint.Text = "캐릭터가 머물 수 있는 영역을 한 곳 이상 남겨 주세요.";
                return;
            }
            SetPreferences(updated);
            dialog.Close();
        };
        dialog.ShowDialog();
    }

    private bool ExportSave()
    {
        SaveFileDialog dialog = new() { Filter = "Little Someone 저장본 (*.json)|*.json", FileName = "LittleSomeone.json" };
        if (dialog.ShowDialog() != true)
        {
            return false;
        }
        try
        {
            AdvanceToNow();
            _saveService!.Export(dialog.FileName, _simulation.State, _simulation.LastSimulatedAtUtc, TIME_PROVIDER.GetUtcNow(), _preferences);
            return true;
        }
        catch (Exception exception) when (IsSaveError(exception))
        {
            MessageBox.Show(exception.Message, "내보내기 오류", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void ImportSave()
    {
        OpenFileDialog dialog = new() { Filter = "Little Someone 저장본 (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog() != true)
        {
            return;
        }
        try
        {
            SaveData imported = _saveService!.Import(dialog.FileName);
            string current = _simulation.State.Social.Player.CharacterName ?? "현재 아이";
            string incoming = imported.State.Social.Player.CharacterName ?? "이름 없는 아이";
            if (MessageBox.Show($"{current}의 현재 생활을 {incoming}의 {imported.LastSavedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} 저장본으로 바꾸시겠습니까? 현재 생활은 백업에 남습니다.",
                "저장본 가져오기", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return;
            }
            GameSimulation replacement = new(imported.State, imported.LastSimulatedAtUtc, TimeZoneInfo.Local, _definitions, _content);
            ReplaceLife(replacement);
        }
        catch (Exception exception) when (IsSaveError(exception))
        {
            MessageBox.Show(exception.Message, "가져오기 오류", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ResetLife()
    {
        MessageBoxResult choice = MessageBox.Show("현재 생활을 내보낸 후 새로운 첫 만남을 시작하시겠습니까? ‘아니요’를 선택하면 내보내기를 건너뜁니다.",
            "새로운 첫 만남", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (choice == MessageBoxResult.Cancel || (choice == MessageBoxResult.Yes && !ExportSave()))
        {
            return;
        }
        if (MessageBox.Show("현재 캐릭터, 가구, 추억과 작품의 기본 저장본을 새 생활로 바꾸시겠습니까?", "최종 확인",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
        {
            return;
        }
        FirstMeetingWindow meeting = new();
        if (meeting.ShowDialog() != true)
        {
            return;
        }
        try
        {
            FurnitureState[] furniture = FurnitureState.CreateDefaults(INITIAL_FURNITURE_POSITIONS[FURNITURE_KIND.CUSHION], INITIAL_FURNITURE_POSITIONS[FURNITURE_KIND.BED], INITIAL_FURNITURE_POSITIONS[FURNITURE_KIND.BALL]);
            GameSimulation replacement = GameSimulation.Create(TIME_PROVIDER.GetUtcNow(), TimeZoneInfo.Local, _initialCharacterPosition, furniture, _definitions, _content);
            replacement.Meet(meeting.CharacterName, meeting.PlayerAddress, meeting.Color, meeting.RoundEyes);
            ReplaceLife(replacement);
        }
        catch (Exception exception) when (IsSaveError(exception))
        {
            MessageBox.Show(exception.Message, "새 생활 저장 오류", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ReplaceLife(GameSimulation replacement)
    {
        CancelPointerInteractions();
        AdvanceToNow();
        WriteSave();
        GameState state = replacement.State;
        FurnitureState[] furniture = state.Furniture.Select(FitFurniture).ToArray();
        LifeSpace space = GetLifeSpace(state.CharacterPosition, furniture);
        replacement.Focused = _preferences.Focus;
        replacement.EverydayTiming = _preferences.EverydayTiming;
        replacement.SetPlacement(state.CharacterPosition, furniture, space);
        replacement.AdvanceOffline(TIME_PROVIDER.GetUtcNow(), space);
        try
        {
            _saveService!.Write(replacement.State, replacement.LastSimulatedAtUtc, TIME_PROVIDER.GetUtcNow(), _preferences);
        }
        catch
        {
            foreach (FurnitureState current in _simulation.State.Furniture)
            {
                FURNITURE_WINDOWS[current.Kind].SetScale(current.ScalePercent);
            }
            throw;
        }
        _simulation = replacement;
        _lastUpdateTimestamp = TIME_PROVIDER.GetTimestamp();
        _experienceWindow?.Close();
        _characterWindow.SetAppearance(replacement.Life);
        UpdateOverlayVisibility();
        RefreshCharacter();
    }

    private void ShowDiagnostics()
    {
        using Process process = Process.GetCurrentProcess();
        GameState state = _simulation.State;
        string activity = state.Activity.Kind is { } kind ? PersonalLife.ActivityName(kind) : "대기";
        string scores = string.Join(Environment.NewLine, _simulation.LastCandidates.Select(item => $"{PersonalLife.ActivityName(item.Definition.Kind)}  {item.ExclusionReason ?? item.Score.ToString(CultureInfo.CurrentCulture)}"));
        string message = $"{activity} · {state.Activity.Stage} · 남은 시간 {state.Activity.RemainingActivity:g}\n{state.DailyCondition} · {_simulation.Life.Mood}\n위치 {state.CharacterPosition.X:F0}, {state.CharacterPosition.Y:F0}\n실행 {DateTime.Now - process.StartTime:g} · 누적 CPU {process.TotalProcessorTime:g} · 작업 집합 {process.WorkingSet64 / 1048576.0:F1} MB\n\n{scores}";
        MessageBox.Show(message, "실행 상태", MessageBoxButton.OK);
    }
}
