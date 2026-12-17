using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using LittleSomeone.Core;
using Forms = System.Windows.Forms;

namespace LittleSomeone.Desktop;

public partial class App : Application
{
    private static readonly TimeSpan WALK_INTERVAL = TimeSpan.FromMilliseconds(33);
    private static readonly TimeSpan LIFE_INTERVAL = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan SAVE_INTERVAL = TimeSpan.FromMinutes(3);
    private readonly TimeProvider TIME_PROVIDER = TimeProvider.System;
    private readonly DispatcherTimer GAME_TIMER = new();
    private readonly Dictionary<FURNITURE_KIND, FurnitureWindow> FURNITURE_WINDOWS = [];
    private readonly Dictionary<FURNITURE_KIND, WorldPoint> INITIAL_FURNITURE_POSITIONS = [];
    private MainWindow _characterWindow = null!;
    private ExperienceWindow? _experienceWindow;
    private GameSimulation _simulation = null!;
    private SaveService? _saveService;
    private Forms.NotifyIcon? _trayIcon;
    private WorldPoint _initialCharacterPosition;
    private WorldPoint _lastDrawnPosition;
    private long _lastUpdateTimestamp;
    private long _lastSaveAttemptTimestamp;
    private bool _isEditing;

    protected override void OnStartup(StartupEventArgs eventArgs)
    {
        base.OnStartup(eventArgs);
        try
        {
            string contentPath = Path.Combine(AppContext.BaseDirectory, "Content", "Activities.json");
            using FileStream contentStream = File.OpenRead(contentPath);
            ActivityDefinition[] definitions = ActivityContent.Read(contentStream);
            _definitions = definitions;
            _content = LoadLifeContent();
            _saveService = new SaveService();
            (SaveData? data, bool fromBackup) = _saveService.Load();
            if (fromBackup && data is not null && !ConfirmRecovery(data))
            {
                Shutdown();
                return;
            }
            StartSession(data, definitions);
        }
        catch (Exception exception) when (IsSaveError(exception))
        {
            string message = $"Little Someone을 시작할 수 없습니다.\n\n{exception.Message}\n\n저장 폴더\n{SaveService.SAVE_DIRECTORY}";
            MessageBox.Show(message, "Little Someone", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs eventArgs)
    {
        GAME_TIMER.Stop();
        SOUND_PLAYER.Close();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnSystemDisplayChangedActioned;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChangedActioned;
        _trayIcon?.ContextMenuStrip?.Dispose();
        _trayIcon?.Dispose();
        _saveService?.Dispose();
        base.OnExit(eventArgs);
    }

    private void StartSession(SaveData? data, ActivityDefinition[] definitions)
    {
        _preferences = data?.Preferences ?? new DesktopPreferences();
        FirstMeetingWindow? meeting = data is null ? new FirstMeetingWindow() : null;
        if (meeting is not null && meeting.ShowDialog() != true)
        {
            Shutdown();
            return;
        }
        CreateOverlayWindows();
        FurnitureState[] furniture = data?.State.Furniture ?? FurnitureState.CreateDefaults(INITIAL_FURNITURE_POSITIONS[FURNITURE_KIND.CUSHION], INITIAL_FURNITURE_POSITIONS[FURNITURE_KIND.BED], INITIAL_FURNITURE_POSITIONS[FURNITURE_KIND.BALL]).Select(item => item with { Position = INITIAL_FURNITURE_POSITIONS[item.Kind] }).ToArray();
        FurnitureState[] fittedFurniture = furniture.Select(FitFurniture).ToArray();
        DateTimeOffset now = TIME_PROVIDER.GetUtcNow();
        TimeZoneInfo timeZone = TimeZoneInfo.Local;
        if (data is null)
        {
            _simulation = GameSimulation.Create(now, timeZone, _initialCharacterPosition, fittedFurniture, definitions, _content);
            _simulation.Meet(meeting!.CharacterName, meeting.PlayerAddress, meeting.Color, meeting.RoundEyes);
            ApplyPlacement(_simulation.State.CharacterPosition, fittedFurniture);
        }
        else
        {
            _simulation = new GameSimulation(data.State, data.LastSimulatedAtUtc, timeZone, definitions, _content);
            _simulation.Focused = _preferences.Focus;
            _simulation.EverydayTiming = _preferences.EverydayTiming;
            WorldPoint characterPosition = data.State.CharacterPosition;
            if (data.State.Activity is { Stage: ACTIVITY_STAGE.ACTIVE, TargetFurnitureId: { } targetId })
            {
                WorldPoint oldPosition = furniture.First(item => item.Id == targetId).Position;
                WorldPoint newPosition = fittedFurniture.First(item => item.Id == targetId).Position;
                characterPosition = new WorldPoint(characterPosition.X + newPosition.X - oldPosition.X, characterPosition.Y + newPosition.Y - oldPosition.Y);
            }
            ApplyPlacement(_characterWindow.FitAnchorToWorkArea(characterPosition), fittedFurniture);
            _simulation.AdvanceOffline(now, GetLifeSpace(_simulation.State.CharacterPosition, _simulation.State.Furniture));
        }

        _simulation.Focused = _preferences.Focus;
        _simulation.EverydayTiming = _preferences.EverydayTiming;
        _characterWindow.SetAppearance(_simulation.Life);
        UpdateEnvironment(force: true);
        TryStartActivity();
        _lastUpdateTimestamp = TIME_PROVIDER.GetTimestamp();
        WriteSave();
        RenderFurniture();
        RefreshCharacter();

        _characterWindow.DragStarted += OnCharacterLiftActioned;
        _characterWindow.DragFinished += OnCharacterDropActioned;
        _characterWindow.Petted += OnCharacterPetActioned;
        _characterWindow.DrawingNoticeClicked += OnExperienceActioned;
        foreach (FurnitureWindow window in FURNITURE_WINDOWS.Values)
        {
            window.DragFinished += OnFurnitureDropActioned;
        }
        GAME_TIMER.Tick += OnGameTickActioned;
        CreateTray();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnSystemDisplayChangedActioned;
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChangedActioned;
        GAME_TIMER.Start();
    }

    private void CreateOverlayWindows()
    {
        Rect area = SystemParameters.WorkArea;
        foreach (FURNITURE_KIND kind in Enum.GetValues<FURNITURE_KIND>())
        {
            FurnitureWindow window = new(kind);
            window.Left = Math.Max(area.Left, area.Right - window.Width - 36 - 136 * ((int)kind % 3));
            window.Top = Math.Max(area.Top, area.Bottom - window.Height - 38 - 115 * ((int)kind / 3));
            window.Show();
            FURNITURE_WINDOWS.Add(kind, window);
        }
        _characterWindow = new MainWindow { Left = Math.Max(area.Left, area.Right - 172), Top = Math.Max(area.Top, area.Bottom - 225) };
        _characterWindow.LoadSprites(_content, Path.Combine(AppContext.BaseDirectory, "Content", "Assets"));
        _characterWindow.Show();
        _initialCharacterPosition = _characterWindow.GetAnchorPosition();
        _lastDrawnPosition = _initialCharacterPosition;
        foreach ((FURNITURE_KIND kind, FurnitureWindow window) in FURNITURE_WINDOWS)
        {
            INITIAL_FURNITURE_POSITIONS.Add(kind, FitFurniturePosition(window, window.GetAnchorPosition()));
        }
    }

    private void CreateTray()
    {
        Forms.ContextMenuStrip menu = new();
        Forms.ToolStripMenuItem edit = new("가구 배치 편집") { CheckOnClick = true };
        Forms.ToolStripMenuItem furniture = new("가구 보관함 및 설정") { Enabled = false };
        edit.CheckedChanged += (_, _) =>
        {
            foreach (FurnitureWindow window in FURNITURE_WINDOWS.Values)
            {
                window.CancelPointerInteraction();
            }
            _isEditing = edit.Checked;
            furniture.Enabled = edit.Checked;
            UpdateOverlayVisibility();
            if (!_isEditing)
            {
                UpdateTraySaveStatus();
            }
        };
        foreach (FurnitureWindow window in FURNITURE_WINDOWS.Values)
        {
            furniture.DropDownItems.Add(CreateFurnitureMenu(window));
        }
        menu.Items.Add(edit);
        menu.Items.Add(furniture);
        menu.Items.Add("생활 기록과 선물", null, OnExperienceActioned);
        AddEnvironmentMenus(menu);
        menu.Items.Add("위치 되돌리기", null, OnResetPositionActioned);
        menu.Items.Add("종료", null, OnExitActioned);
        _trayIcon = new Forms.NotifyIcon { Icon = SystemIcons.Application, Text = "Little Someone", ContextMenuStrip = menu, Visible = true };
    }

    private Forms.ToolStripMenuItem CreateFurnitureMenu(FurnitureWindow window)
    {
        Forms.ToolStripMenuItem itemMenu = new(window.FurnitureName);
        Forms.ToolStripMenuItem placement = new("배치");
        Forms.ToolStripMenuItem placementLock = new("위치 잠금");
        Forms.ToolStripMenuItem pin = new("다른 창 위에 고정");
        Forms.ToolStripMenuItem sizes = new("크기");
        foreach (int percent in new[] { 75, 100, 125, 150 })
        {
            Forms.ToolStripMenuItem size = new($"{percent}%") { Tag = percent };
            size.Click += (_, _) => ChangeFurniture(window, item => item with { ScalePercent = percent });
            sizes.DropDownItems.Add(size);
        }
        placement.Click += (_, _) => ChangeFurniture(window, item => item with { IsPlaced = !item.IsPlaced });
        placementLock.Click += (_, _) => ChangeFurniture(window, item => item with { IsLocked = !item.IsLocked });
        pin.Click += (_, _) =>
        {
            FURNITURE_KIND[] pinned = _preferences.Pinned ?? [];
            SetPreferences(_preferences with { Pinned = pinned.Contains(window.Kind) ? pinned.Where(kind => kind != window.Kind).ToArray() : [.. pinned, window.Kind] });
        };
        itemMenu.DropDownItems.Add(placement);
        itemMenu.DropDownItems.Add(placementLock);
        itemMenu.DropDownItems.Add(pin);
        itemMenu.DropDownItems.Add(sizes);
        itemMenu.DropDownOpening += (_, _) =>
        {
            FurnitureState item = GetFurniture(window.Kind);
            placement.Checked = item.IsPlaced;
            placementLock.Checked = item.IsLocked;
            pin.Checked = _preferences.Pinned?.Contains(window.Kind) == true;
            foreach (Forms.ToolStripMenuItem size in sizes.DropDownItems)
            {
                size.Checked = size.Tag is int percent && percent == item.ScalePercent;
            }
        };
        return itemMenu;
    }

    private void OnGameTickActioned(object? sender, EventArgs eventArgs)
    {
        UpdateEnvironment();
        int before = _simulation.State.Experience.Memories.Length;
        int priorMoments = _simulation.Life.Moments.Length;
        AdvanceToNow();
        TryStartActivity();
        RefreshCharacter();
        bool isDragging = _characterWindow.IsPointerInteractionActive || FURNITURE_WINDOWS.Values.Any(window => window.IsPointerInteractionActive);
        bool hasNewMemory = _simulation.State.Experience.Memories.Length > before || _simulation.Life.Moments.Length > priorMoments;
        if (!isDragging && (hasNewMemory || TIME_PROVIDER.GetElapsedTime(_lastSaveAttemptTimestamp, _lastUpdateTimestamp) >= SAVE_INTERVAL))
        {
            UpdateTraySaveStatus();
        }
    }

    private void OnExperienceActioned(object? sender, EventArgs eventArgs)
    {
        AdvanceToNow();
        if (_experienceWindow is null)
        {
            _experienceWindow = new ExperienceWindow();
            _experienceWindow.GiftRequested += OnGiftActioned;
            _experienceWindow.RecallRequested += OnRecallActioned;
            _experienceWindow.DrawingResponseRequested += OnDrawingResponseActioned;
            _experienceWindow.DrawingReopenRequested += OnDrawingReopenActioned;
            _experienceWindow.TalkRequested += OnTalkActioned;
            _experienceWindow.NamesSubmitted += OnNamesActioned;
            _experienceWindow.ColorSubmitted += OnColorActioned;
            _experienceWindow.ProposalRequested += kind =>
            {
                AdvanceToNow();
                if (_simulation.Propose(kind))
                {
                    SaveInteraction("하던 일을 마친 뒤 함께할 활동을 생각해 봅니다.");
                }
                else
                {
                    _experienceWindow?.ShowStatus("이 활동에 사용할 물건이 필요합니다.");
                }
            };
            _experienceWindow.BirthdaySubmitted += birthday =>
            {
                AdvanceToNow();
                _simulation.SetBirthday(birthday);
                SaveInteraction("생일 설정을 저장했습니다.");
            };
            _experienceWindow.Closed += (_, _) => _experienceWindow = null;
            _experienceWindow.Show();
        }
        if (_experienceWindow.WindowState == WindowState.Minimized)
        {
            _experienceWindow.WindowState = WindowState.Normal;
        }
        RenderExperience();
        _experienceWindow.Activate();
    }

    private void OnGiftActioned(MATERIAL_KIND kind)
    {
        AdvanceToNow();
        _simulation.Give(kind);
        PresentInteraction("gift");
        SaveInteraction("선물을 보관함에 넣었습니다.");
        RenderExperience();
    }

    private void OnRecallActioned(object? sender, EventArgs eventArgs)
    {
        AdvanceToNow();
        MemoryRecall? recall = _simulation.Recall();
        RenderExperience();
        _experienceWindow?.ShowRecall(recall);
        if (recall is not null)
        {
            UpdateTraySaveStatus();
        }
    }

    private void OnDrawingResponseActioned(Guid projectId, bool accept)
    {
        AdvanceToNow();
        if (_simulation.RespondToDrawing(projectId, accept))
        {
            SaveInteraction(accept ? "꽃 그림을 받았습니다. 그림 목록에서 다시 볼 수 있습니다." : "꽃 그림을 보관했습니다. 편할 때 다시 볼 수 있습니다.");
            RenderExperience();
        }
    }

    private void OnDrawingReopenActioned(Guid projectId)
    {
        AdvanceToNow();
        if (_simulation.ShowFlowerDrawing(projectId, reopen: true))
        {
            UpdateTraySaveStatus();
            RenderExperience();
        }
    }

    private void OnTalkActioned(object? sender, EventArgs eventArgs)
    {
        AdvanceToNow();
        DialogueLine? line = _simulation.Talk();
        _experienceWindow?.ShowDialogue(line);
        if (line is not null)
        {
            UpdateTraySaveStatus();
        }
    }

    private void OnNamesActioned(string characterName, string playerAddress)
    {
        try
        {
            AdvanceToNow();
            _simulation.SetNames(characterName, playerAddress);
            _experienceWindow?.ShowDialogue(null);
            SaveInteraction("이름과 호칭을 갱신했습니다.");
            RenderExperience();
        }
        catch (ArgumentException exception)
        {
            _experienceWindow?.ShowStatus(exception.Message);
        }
    }

    private void OnColorActioned(PREFERRED_COLOR? color)
    {
        AdvanceToNow();
        _simulation.SetFavoriteColor(color);
        SaveInteraction(color.HasValue ? "알려 준 색을 기억했습니다." : "좋아하는 색에 대한 기억을 지웠습니다.");
        RenderExperience();
    }

    private void OnCharacterLiftActioned(object? sender, EventArgs eventArgs)
    {
        AdvanceToNow();
        _simulation.BeginDrag();
        RefreshCharacter();
    }

    private void OnCharacterDropActioned(object? sender, EventArgs eventArgs)
    {
        AdvanceToNow();
        WorldPoint position = _characterWindow.GetAnchorPosition();
        _simulation.EndDrag(position, GetLifeSpace(position, _simulation.State.Furniture));
        TryStartActivity();
        RefreshCharacter();
    }

    private void OnCharacterPetActioned(object? sender, EventArgs eventArgs)
    {
        AdvanceToNow();
        _simulation.Pet();
        PresentInteraction("pet");
        RefreshCharacter();
    }

    private void OnFurnitureDropActioned(object? sender, EventArgs eventArgs)
    {
        if (sender is FurnitureWindow window)
        {
            UpdateFurniture(window, GetFurniture(window.Kind) with { Position = window.GetAnchorPosition() });
        }
    }

    private void ChangeFurniture(FurnitureWindow window, Func<FurnitureState, FurnitureState> change)
    {
        window.CancelPointerInteraction();
        UpdateFurniture(window, change(GetFurniture(window.Kind)));
    }

    private void UpdateFurniture(FurnitureWindow window, FurnitureState changed)
    {
        AdvanceToNow();
        window.SetScale(changed.ScalePercent);
        FurnitureState fitted = changed.IsPlaced ? FitFurniture(changed) : changed;
        FurnitureState[] layout = _simulation.State.Furniture.Select(item => item.Id == fitted.Id ? fitted : item).ToArray();
        ApplyPlacement(_simulation.State.CharacterPosition, layout);
        RenderFurniture();
        RefreshCharacter();
    }

    private void OnResetPositionActioned(object? sender, EventArgs eventArgs)
    {
        CancelPointerInteractions();
        AdvanceToNow();
        FurnitureState[] fitted = _simulation.State.Furniture.Select(item => item.IsPlaced && !item.IsLocked ? FitFurniture(item with { Position = INITIAL_FURNITURE_POSITIONS[item.Kind] }) : item).ToArray();
        WorldPoint characterPosition = _characterWindow.FitAnchorToWorkArea(_initialCharacterPosition);
        ApplyPlacement(characterPosition, fitted);
        RenderFurniture();
        RefreshCharacter();
    }

    private void OnExitActioned(object? sender, EventArgs eventArgs)
    {
        GAME_TIMER.Stop();
        CancelPointerInteractions();
        AdvanceToNow();
        string? error = SaveNow();
        if (error is null)
        {
            Shutdown();
            return;
        }
        _trayIcon!.Text = "Little Someone · 저장 오류";
        string message = $"생활 기록을 저장할 수 없습니다. 저장 폴더를 확인한 뒤 트레이의 종료 메뉴에서 다시 시도해 주세요.\n\n{error}\n\n{SaveService.SAVE_DIRECTORY}";
        MessageBox.Show(message, "Little Someone", MessageBoxButton.OK, MessageBoxImage.Error);
        GAME_TIMER.Start();
    }

    private void CancelPointerInteractions()
    {
        _characterWindow.CancelPointerInteraction();
        foreach (FurnitureWindow window in FURNITURE_WINDOWS.Values)
        {
            window.CancelPointerInteraction();
        }
    }

    private void AdvanceToNow()
    {
        long timestamp = TIME_PROVIDER.GetTimestamp();
        TimeSpan elapsed = TIME_PROVIDER.GetElapsedTime(_lastUpdateTimestamp, timestamp);
        DateTimeOffset now = TIME_PROVIDER.GetUtcNow();
        if (!_simulation.IsDragging && elapsed > TimeSpan.FromMinutes(5) && now - _simulation.LastSimulatedAtUtc > TimeSpan.FromMinutes(5))
        {
            _simulation.AdvanceOffline(now, GetLifeSpace(_simulation.State.CharacterPosition, _simulation.State.Furniture));
        }
        else
        {
            _simulation.Advance(elapsed, now);
        }
        _lastUpdateTimestamp = timestamp;
    }

    private void RenderFurniture()
    {
        foreach (FurnitureState item in _simulation.State.Furniture)
        {
            FurnitureWindow window = FURNITURE_WINDOWS[item.Kind];
            window.SetEditing(_isEditing, item.IsLocked, _preferences.Pinned?.Contains(item.Kind) == true);
            if (item.IsPlaced && !OverlaysHidden && (!_preferences.HideFurniture || _isEditing))
            {
                if (!window.IsVisible)
                {
                    window.Show();
                }
                window.MoveToAnchor(item.Position);
            }
            else if (window.IsVisible)
            {
                window.Hide();
            }
        }
    }

    private void RefreshCharacter()
    {
        GameState state = _simulation.State;
        RenderExperience();
        if (OverlaysHidden)
        {
            GAME_TIMER.Interval = TimeSpan.FromSeconds(1);
            return;
        }
        ACTIVITY_KIND? pose = !_simulation.IsDragging && state.Activity.Stage == ACTIVITY_STAGE.ACTIVE ? state.Activity.Kind : null;
        bool isWalking = !_simulation.IsDragging && state.Activity.Stage == ACTIVITY_STAGE.MOVING;
        bool isUsingBall = pose == ACTIVITY_KIND.PLAY && state.Activity.TargetFurnitureId.HasValue;
        _characterWindow.SetPresentation(pose, _simulation.GetGesture(), isWalking, isUsingBall, _simulation.IsHobbyWorking, state.CharacterPosition.X - _lastDrawnPosition.X);
        _characterWindow.SetSprite(pose ?? (isWalking ? ACTIVITY_KIND.WALK : null), state.Activity.TimeInStage);
        bool hasDrawing = _simulation.GetFlowerDrawing() is { DeferredAtUtc: null, ReceivedAtUtc: null };
        FurnitureWindow drawingDesk = FURNITURE_WINDOWS[FURNITURE_KIND.DRAWING_DESK];
        drawingDesk.ShowWork(_preferences.DisplayWorkOnDesk && hasDrawing);
        UpdateCharacterLayer(state);
        _characterWindow.SetDrawingNotice(!_preferences.Focus && !_preferences.Observe && !isWalking && !_simulation.IsDragging && hasDrawing && _experienceWindow is not { IsVisible: true });
        RefreshInteraction(state);
        FURNITURE_WINDOWS[FURNITURE_KIND.BALL].SetInUse(isUsingBall);
        GardenPlant? plant = state.Experience.Plants.LastOrDefault(entry => entry.Id == state.Activity.ProjectId) ?? state.Experience.Plants.LastOrDefault();
        FURNITURE_WINDOWS[FURNITURE_KIND.PLANTER].SetPlant(plant);
        if (!_characterWindow.IsPointerInteractionActive)
        {
            _characterWindow.MoveToAnchor(state.CharacterPosition);
            _lastDrawnPosition = state.CharacterPosition;
        }
        GAME_TIMER.Interval = isWalking || _characterWindow.HasSprites ? WALK_INTERVAL : LIFE_INTERVAL;
    }

    private FurnitureState GetFurniture(FURNITURE_KIND kind)
    {
        return _simulation.State.Furniture.First(item => item.Kind == kind);
    }

    private FurnitureState FitFurniture(FurnitureState item)
    {
        FurnitureWindow window = FURNITURE_WINDOWS[item.Kind];
        window.SetScale(item.ScalePercent);
        return item with { Position = FitFurniturePosition(window, item.Position) };
    }

    private WorldPoint FitFurniturePosition(FurnitureWindow window, WorldPoint position)
    {
        return AllowedScreens.Select(screen => window.GetAnchorBounds(screen).Clamp(position)).MinBy(candidate => candidate.DistanceTo(position));
    }

    private LifeSpace GetLifeSpace(WorldPoint characterPosition, FurnitureState[] furniture)
    {
        FurnitureState bed = furniture.First(item => item.Kind == FURNITURE_KIND.BED);
        WorldBounds? bedArea = bed.IsPlaced ? FURNITURE_WINDOWS[FURNITURE_KIND.BED].GetBedArea(bed.Position) : null;
        return BuildLifeSpace(characterPosition, bedArea);
    }

    private void ApplyPlacement(WorldPoint characterPosition, FurnitureState[] furniture)
    {
        _simulation.SetPlacement(characterPosition, furniture, GetLifeSpace(characterPosition, furniture));
    }

    private void TryStartActivity()
    {
        GameState state = _simulation.State;
        if (!_simulation.IsDragging && state.Activity.Stage == ACTIVITY_STAGE.WAITING)
        {
            _simulation.StartActivityIfReady(GetLifeSpace(state.CharacterPosition, state.Furniture));
        }
    }

    private void RenderExperience()
    {
        if (_experienceWindow is not { IsVisible: true } window || window.WindowState == WindowState.Minimized)
        {
            return;
        }
        if (_simulation.GetFlowerDrawing() is { OfferedAtUtc: null, DeferredAtUtc: null, ReceivedAtUtc: null } drawing && _simulation.ShowFlowerDrawing(drawing.Id))
        {
            UpdateTraySaveStatus();
        }
        window.Render(_simulation.State, _simulation.GetDiary);
    }

    private void SaveInteraction(string status)
    {
        string? error = UpdateTraySaveStatus();
        _experienceWindow?.ShowStatus(error is null ? status : $"{status} 저장 오류 · {error}");
    }

    private string? UpdateTraySaveStatus()
    {
        string? error = SaveNow();
        _trayIcon!.Text = error is null ? "Little Someone" : "Little Someone · 저장 오류";
        return error;
    }

    private string? SaveNow()
    {
        try
        {
            WriteSave();
            return null;
        }
        catch (Exception exception) when (IsSaveError(exception))
        {
            return exception.Message;
        }
    }

    private void WriteSave()
    {
        _lastSaveAttemptTimestamp = TIME_PROVIDER.GetTimestamp();
        _saveService!.Write(_simulation.State, _simulation.LastSimulatedAtUtc, TIME_PROVIDER.GetUtcNow(), _preferences);
    }

    private static bool IsSaveError(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or JsonException or NotSupportedException;
    }

    private static bool ConfirmRecovery(SaveData data)
    {
        string recordedAt = data.LastSavedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        string message = $"기본 저장본을 열 수 없습니다. {recordedAt}에 만든 백업으로 복구하시겠습니까?\n백업 이후의 변경은 복구본에 포함되지 않습니다.";
        return MessageBox.Show(message, "Little Someone 저장 복구", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }
}
