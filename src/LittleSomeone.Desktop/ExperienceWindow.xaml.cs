using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LittleSomeone.Core;

namespace LittleSomeone.Desktop;

public partial class ExperienceWindow : Window
{
    private ExperienceState? _snapshot;
    private PlayerMemory? _player;
    private ACTIVITY_KIND? _currentActivity;
    private DrawingProject? _offeredDrawing;
    private PersonalLife? _life;
    private DateOnly _calendarDay;

    internal event Action<MATERIAL_KIND>? GiftRequested;
    internal event EventHandler? RecallRequested;
    internal event Action<Guid, bool>? DrawingResponseRequested;
    internal event Action<Guid>? DrawingReopenRequested;
    internal event EventHandler? TalkRequested;
    internal event Action<string, string>? NamesSubmitted;
    internal event Action<PREFERRED_COLOR?>? ColorSubmitted;
    internal event Action<ACTIVITY_KIND>? ProposalRequested;
    internal event Action<DateOnly?>? BirthdaySubmitted;

    public ExperienceWindow()
    {
        InitializeComponent();
        _giftDrop.ItemsSource = Enum.GetValues<MATERIAL_KIND>().Select(kind => new Choice<MATERIAL_KIND>(kind, PersonalLife.ItemName(kind))).ToArray();
        _giftDrop.SelectedIndex = 0;
        _proposalDrop.ItemsSource = new[] { ACTIVITY_KIND.DRAW, ACTIVITY_KIND.GARDEN, ACTIVITY_KIND.READ, ACTIVITY_KIND.MUSIC, ACTIVITY_KIND.GAME, ACTIVITY_KIND.CRAFT }
            .Select(kind => new Choice<ACTIVITY_KIND>(kind, PersonalLife.ActivityName(kind))).ToArray();
        _proposalDrop.SelectedIndex = 0;
        DrawPreview();
    }

    internal void Render(GameState state, Func<DiaryEntry[]> getDiary)
    {
        ExperienceState experience = state.Experience;
        PlayerMemory player = state.Social.Player;
        PersonalLife? life = state.Life;
        if (ReferenceEquals(_snapshot, experience) && _currentActivity == state.Activity.Kind && _player == player && ReferenceEquals(_life, life) && _calendarDay == state.ConditionDate)
        {
            return;
        }
        ExperienceState? previous = _snapshot;
        PersonalLife? previousLife = _life;
        _snapshot = experience;
        _life = life;
        _calendarDay = state.ConditionDate;
        _currentActivity = state.Activity.Kind;
        string now = state.Activity.Kind switch
        {
            ACTIVITY_KIND.DRAW => "그림을 준비하거나 그리고 있습니다.",
            ACTIVITY_KIND.GARDEN => "화분을 살피고 있습니다.",
            { } kind when PersonalLife.ToolFor(kind).HasValue => PersonalLife.ActivityName(kind) + " 중입니다.",
            _ => string.Empty
        };
        _practiceTxt.Text = $"그림 {DescribePractice(experience.Drawing)} · 원예 {DescribePractice(experience.Gardening)}\n{now}".TrimEnd();
        _goalTxt.Text = DescribeGoal(experience);
        RenderPlayer(player);
        RenderOffer(experience.Drawings.FirstOrDefault(project => project.FlowerId.HasValue && project.CompletedAtUtc.HasValue));

        if (!ReferenceEquals(previous?.Items, experience.Items))
        {
            _itemsList.ItemsSource = experience.Items.Select(item => $"{NameOf(experience, item.Id)}   ·   {OriginOf(item)}   ·   {(item.FirstUsedAtUtc is { } used ? $"처음 사용 {used.ToLocalTime():MM-dd HH:mm}" : "아직 사용하지 않음")}").ToArray();
        }
        if (!ReferenceEquals(previous?.Drawings, experience.Drawings))
        {
            Guid? selectedId = (_drawingsList.SelectedItem as DrawingRow)?.Project.Id;
            DrawingRow[] rows = experience.Drawings.Reverse().Select(project => new DrawingRow(project, $"{DrawingName(project)} · {ProgressText(project)}")).ToArray();
            _drawingsList.ItemsSource = rows;
            _drawingsList.SelectedItem = rows.FirstOrDefault(row => row.Project.Id == selectedId) ?? rows.FirstOrDefault();
            DrawPreview();
        }
        if (!ReferenceEquals(previous?.Plants, experience.Plants))
        {
            _plantsList.ItemsSource = experience.Plants.Reverse().Select(plant => $"{NameOf(experience, plant.SeedId)}에서 자란 식물 · {PlantStage(plant)}").ToArray();
        }
        if (!ReferenceEquals(previous?.Memories, experience.Memories) || !ReferenceEquals(previous?.Items, experience.Items))
        {
            _memoriesList.ItemsSource = experience.Memories.Reverse().Select(memory => $"{memory.OccurredAtUtc.ToLocalTime():MM-dd HH:mm}   {DescribeMemory(memory.Kind)} · {NameOf(experience, memory.ItemId)}").ToArray();
        }
        if (!ReferenceEquals(previous?.Memories, experience.Memories) || !ReferenceEquals(previousLife?.Moments, life?.Moments))
        {
            _diaryList.ItemsSource = getDiary();
        }
        if (!ReferenceEquals(previousLife?.Hobbies, life?.Hobbies))
        {
            _hobbiesList.ItemsSource = life?.Hobbies.Select(result => $"{PersonalLife.ActivityName(result.Activity)} · {NameOf(experience, result.ItemId)} · {result.Work / PersonalLife.WorkRequired(result.Activity):P0} · 완성 {result.CompletedCount}회").ToArray();
        }
        if (previousLife?.PlayerBirthday != life?.PlayerBirthday)
        {
            _birthdayInput.SelectedDate = life?.PlayerBirthday?.ToDateTime(TimeOnly.MinValue);
        }
        int days = Math.Max(0, state.ConditionDate.DayNumber - DateOnly.FromDateTime(state.BornAtUtc.LocalDateTime).DayNumber);
        _togetherTxt.Text = $"{PersonalLife.Season(state.ConditionDate)} · 함께한 지 {days}일 · {state.BornAtUtc.ToLocalTime():yyyy-MM-dd} 시작";
        if (!ReferenceEquals(previousLife?.Moments, life?.Moments))
        {
            _momentsList.ItemsSource = life?.Moments.Reverse().Select(moment => $"{moment.Day:yyyy-MM-dd} · {PersonalLife.MomentName(moment)}").ToArray();
        }
    }

    internal void ShowStatus(string message)
    {
        _statusTxt.Text = message;
    }

    internal void ShowDialogue(DialogueLine? line)
    {
        _dialogueTxt.Text = line?.Text ?? "잠시 조용히 지내고 있습니다.";
        _colorChoices.Visibility = line?.AsksForColor == true ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void ShowRecall(MemoryRecall? recall)
    {
        if (recall is null || _snapshot is null)
        {
            _recallTxt.Text = "지금 떠올릴 새로운 기억이 없습니다.";
            return;
        }
        string item = NameOf(_snapshot, recall.Item.Id);
        _recallTxt.Text = recall.Memory.Kind == MEMORY_KIND.FIRST_GIFT && recall.IsCurrentItem
            ? $"지금 사용하는 물건은 첫 선물로 받은 {item}입니다."
            : $"{recall.Memory.OccurredAtUtc.ToLocalTime():MM-dd} · {DescribeMemory(recall.Memory.Kind)} · {item}";
    }

    private void OnCrayonGiftActioned(object sender, RoutedEventArgs eventArgs)
    {
        GiftRequested?.Invoke(MATERIAL_KIND.CRAYON);
    }

    private void OnSeedGiftActioned(object sender, RoutedEventArgs eventArgs)
    {
        GiftRequested?.Invoke(MATERIAL_KIND.SEED);
    }

    private void OnGiftSelectionActioned(object sender, RoutedEventArgs eventArgs)
    {
        if (_giftDrop.SelectedItem is Choice<MATERIAL_KIND> choice)
        {
            GiftRequested?.Invoke(choice.Value);
        }
    }

    private void OnProposalActioned(object sender, RoutedEventArgs eventArgs)
    {
        if (_proposalDrop.SelectedItem is Choice<ACTIVITY_KIND> choice)
        {
            ProposalRequested?.Invoke(choice.Value);
        }
    }

    private void OnBirthdayActioned(object sender, RoutedEventArgs eventArgs)
    {
        if (_birthdayInput.SelectedDate is { } date)
        {
            BirthdaySubmitted?.Invoke(DateOnly.FromDateTime(new DateTime(2000, date.Month, date.Day)));
        }
    }

    private void OnClearBirthdayActioned(object sender, RoutedEventArgs eventArgs)
    {
        _birthdayInput.SelectedDate = null;
        BirthdaySubmitted?.Invoke(null);
    }

    private void OnRecallActioned(object sender, RoutedEventArgs eventArgs)
    {
        RecallRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnAcceptDrawingActioned(object sender, RoutedEventArgs eventArgs)
    {
        if (_offeredDrawing is { } drawing)
        {
            DrawingResponseRequested?.Invoke(drawing.Id, true);
        }
    }

    private void OnDeferDrawingActioned(object sender, RoutedEventArgs eventArgs)
    {
        if (_offeredDrawing is { } drawing)
        {
            DrawingResponseRequested?.Invoke(drawing.Id, false);
        }
    }

    private void OnReopenDrawingActioned(object sender, RoutedEventArgs eventArgs)
    {
        if (_offeredDrawing is { } drawing)
        {
            DrawingReopenRequested?.Invoke(drawing.Id);
        }
    }

    private void OnTalkActioned(object sender, RoutedEventArgs eventArgs)
    {
        TalkRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnNamesActioned(object sender, RoutedEventArgs eventArgs)
    {
        NamesSubmitted?.Invoke(_characterNameInput.Text, _playerAddressInput.Text);
    }

    private void OnAskColorActioned(object sender, RoutedEventArgs eventArgs)
    {
        _dialogueTxt.Text = "어떤 색을 좋아해?";
        _colorChoices.Visibility = Visibility.Visible;
    }

    private void OnColorChoiceActioned(object sender, RoutedEventArgs eventArgs)
    {
        if (sender is Button { Tag: PREFERRED_COLOR color })
        {
            ColorSubmitted?.Invoke(color);
            _colorChoices.Visibility = Visibility.Collapsed;
            _dialogueTxt.Text = $"{ColorName(color)}, 기억해 둘게.";
        }
    }

    private void OnSkipColorActioned(object sender, RoutedEventArgs eventArgs)
    {
        _colorChoices.Visibility = Visibility.Collapsed;
        _dialogueTxt.Text = "나중에 이야기해도 좋아.";
    }

    private void OnClearColorActioned(object sender, RoutedEventArgs eventArgs)
    {
        ColorSubmitted?.Invoke(null);
        _colorChoices.Visibility = Visibility.Collapsed;
        _dialogueTxt.Text = "좋아하는 색은 나중에 다시 알려줘도 좋아.";
    }

    private void OnDrawingSelectedActioned(object sender, SelectionChangedEventArgs eventArgs)
    {
        DrawPreview();
    }

    private void DrawPreview()
    {
        DrawingProject? drawing = (_drawingsList.SelectedItem as DrawingRow)?.Project;
        double progress = drawing?.Work.TotalSeconds / DrawingProject.REQUIRED_WORK.TotalSeconds ?? 0;
        bool isFlower = drawing?.FlowerId.HasValue == true;
        _studyFill.Visibility = drawing?.IsColorStudy == true && progress >= 0.55 ? Visibility.Visible : Visibility.Collapsed;
        _firstStroke.Visibility = progress >= 0.12 && !isFlower ? Visibility.Visible : Visibility.Collapsed;
        _secondStroke.Visibility = progress >= 0.35 && !isFlower ? Visibility.Visible : Visibility.Collapsed;
        _thirdStroke.Visibility = progress >= 0.65 && !isFlower ? Visibility.Visible : Visibility.Collapsed;
        _flowerDrawing.Opacity = Math.Clamp(progress * 1.25, 0, 1);
        _flowerDrawing.Visibility = isFlower ? Visibility.Visible : Visibility.Collapsed;
        _flowerDrawing.Content = FlowerBrush(drawing?.AccentColor);
        _signatureStroke.Visibility = drawing?.CompletedAtUtc is not null ? Visibility.Visible : Visibility.Collapsed;
        _drawingTxt.Text = drawing is not null && _snapshot is not null ? $"사용한 도구\n{NameOf(_snapshot, drawing.ToolId)}" : string.Empty;
    }

    private void RenderOffer(DrawingProject? drawing)
    {
        _offeredDrawing = drawing;
        bool available = drawing is { ReceivedAtUtc: null, OfferedAtUtc: not null };
        _offerBorder.Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        if (!available || drawing is null)
        {
            return;
        }
        bool deferred = drawing.DeferredAtUtc.HasValue;
        _offerPictureContent.Content = FlowerBrush(drawing.AccentColor);
        _offerTxt.Text = deferred ? "꽃 그림을 보관해 두었어요." : "처음 본 꽃을 그렸어. 이 그림, 받아 줄래?";
        _acceptDrawingBtn.Visibility = deferred ? Visibility.Collapsed : Visibility.Visible;
        _deferDrawingBtn.Visibility = deferred ? Visibility.Collapsed : Visibility.Visible;
        _reopenDrawingBtn.Visibility = deferred ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderPlayer(PlayerMemory player)
    {
        if (_player == player)
        {
            return;
        }
        if (_player?.CharacterName != player.CharacterName)
        {
            _characterNameInput.Text = player.CharacterName ?? string.Empty;
        }
        if (_player?.PlayerAddress != player.PlayerAddress)
        {
            _playerAddressInput.Text = player.PlayerAddress ?? string.Empty;
        }
        Title = player.CharacterName is { } name ? $"{name}의 생활 기록" : "Little Someone 생활 기록";
        _favoriteColorTxt.Text = player.FavoriteColor is { } color ? $"기억하는 색 · {ColorName(color)}" : "아직 기억하는 색이 없습니다.";
        _clearColorBtn.IsEnabled = player.FavoriteColor.HasValue;
        _player = player;
    }

    private static Brush FlowerBrush(PREFERRED_COLOR? color) => color switch
    {
        PREFERRED_COLOR.RED => Brushes.IndianRed,
        PREFERRED_COLOR.BLUE => Brushes.CornflowerBlue,
        PREFERRED_COLOR.GREEN => Brushes.MediumSeaGreen,
        PREFERRED_COLOR.YELLOW => Brushes.Gold,
        PREFERRED_COLOR.PURPLE => Brushes.MediumPurple,
        _ => Brushes.Pink
    };

    private static string ColorName(PREFERRED_COLOR color) => color switch
    {
        PREFERRED_COLOR.RED => "빨강",
        PREFERRED_COLOR.BLUE => "파랑",
        PREFERRED_COLOR.GREEN => "초록",
        PREFERRED_COLOR.YELLOW => "노랑",
        _ => "보라"
    };

    private static string NameOf(ExperienceState experience, Guid id)
    {
        int ordinal = 0;
        MATERIAL_KIND kind = experience.Items.First(item => item.Id == id).Kind;
        foreach (OwnedMaterial item in experience.Items.Where(item => item.Kind == kind))
        {
            ordinal++;
            if (item.Id == id)
            {
                break;
            }
        }
        return $"{PersonalLife.ItemName(kind)} {ordinal}";
    }

    private static string OriginOf(OwnedMaterial item) => item.Origin == ITEM_ORIGIN.GIFT ? "선물" : "스스로 발견";

    private static string DrawingName(DrawingProject project) => project.FlowerId.HasValue ? "첫 꽃을 그린 그림" : project.IsColorStudy ? "색을 채운 모양 그림" : "바탕화면 낙서";

    private static string ProgressText(DrawingProject project) => project.ReceivedAtUtc.HasValue ? "전달 완료" : project.CompletedAtUtc.HasValue ? "완성 · 보관 중" : $"{project.Work.TotalSeconds / DrawingProject.REQUIRED_WORK.TotalSeconds:P0}";

    private static string PlantStage(GardenPlant plant) => plant.BloomedAtUtc.HasValue ? "꽃이 핌" : plant.SproutedAtUtc.HasValue ? "싹이 남" : plant.PlantedAtUtc.HasValue ? "씨앗을 심음" : "심을 준비 중";

    private static string DescribePractice(HobbyPractice practice) => practice.PracticeDays >= 2 && practice.MeaningfulSessions >= 3 ? "자주 즐김" : practice.MeaningfulSessions > 0 ? "관심을 보임" : "알아가는 중";

    private static string DescribeGoal(ExperienceState experience)
    {
        if (experience.FirstFlowerGoalId is not { } flower)
        {
            return string.Empty;
        }
        DrawingProject? project = experience.Drawings.FirstOrDefault(drawing => drawing.FlowerId == flower);
        if (project?.ReceivedAtUtc is not null)
        {
            return "첫 꽃을 담은 그림을 건넸습니다.";
        }
        return project?.CompletedAtUtc is not null ? "보여줄 꽃 그림을 완성해 보관 중입니다." : project is not null ? "처음 본 꽃을 그림으로 남기고 있습니다." : "처음 본 꽃을 그림으로 남기고 싶어 합니다.";
    }

    private static string DescribeMemory(MEMORY_KIND kind)
    {
        return kind switch
        {
            MEMORY_KIND.DISCOVERY => "스스로 발견",
            MEMORY_KIND.FIRST_GIFT => "처음 받은 선물",
            MEMORY_KIND.GIFT => "받은 선물",
            MEMORY_KIND.FIRST_USE => "처음 사용함",
            MEMORY_KIND.DRAWING_COMPLETED => "그림을 완성함",
            MEMORY_KIND.FIRST_SPROUT_SEEN => "처음 싹을 발견함",
            MEMORY_KIND.FIRST_FLOWER_SEEN => "처음 꽃을 발견함",
            MEMORY_KIND.DRAWING_OFFERED => "꽃 그림을 보여줌",
            MEMORY_KIND.DRAWING_DEFERRED => "꽃 그림을 나중에 받기로 함",
            MEMORY_KIND.DRAWING_RECEIVED => "꽃 그림을 건넴",
            _ => "생활 기억"
        };
    }

    public sealed record DrawingRow(DrawingProject Project, string Label);
    private sealed record Choice<T>(T Value, string Label);
}
