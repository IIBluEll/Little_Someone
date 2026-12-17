using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LittleSomeone.Core;
using Microsoft.Win32;

namespace LittleSomeone.Editor;

public partial class ActivityEditorWindow : Window
{
    private const string WINDOW_TITLE = "Little Someone 행동 편집기";
    private ActivityRow[] _rows = [];
    private ActivityDefinition[] _savedDefinitions = [];
    private string? _filePath;
    private byte[]? _originalBytes;

    public ActivityEditorWindow()
    {
        InitializeComponent();
        _activityGrid.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler(OnActivityTextChangedActioned));
        _pathTxt.Text = "편집할 Activities.json을 열어 주세요.";
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string path = Path.Combine(directory.FullName, "Content", "Activities.json");
            if (File.Exists(Path.Combine(directory.FullName, "LittleSomeone.sln")) && File.Exists(path))
            {
                LoadFile(path);
                break;
            }
        }
    }

    private void OnOpenActioned(object sender, RoutedEventArgs eventArgs)
    {
        OpenFileDialog dialog = new() { Filter = "행동 정의 JSON (Activities.json)|Activities.json|JSON 파일 (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true && ConfirmDiscard())
        {
            LoadFile(dialog.FileName);
        }
    }

    private void OnLifeContentActioned(object sender, RoutedEventArgs eventArgs)
    {
        try
        {
            ActivityDefinition[] definitions = GetDefinitions();
            ActivityContent.Validate(definitions);
            new ContentEditorWindow(Path.GetDirectoryName(_filePath), definitions, _savedDefinitions) { Owner = this }.ShowDialog();
            RefreshPreview();
        }
        catch (JsonException exception)
        {
            SetFileStatus(exception.Message, isError: true);
        }
    }

    private void OnSaveActioned(object sender, RoutedEventArgs eventArgs)
    {
        if (_filePath is not { } path || _originalBytes is not { } originalBytes)
        {
            return;
        }
        _activityGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        _activityGrid.CommitEdit(DataGridEditingUnit.Row, true);
        string tempPath = Path.Combine(Path.GetDirectoryName(path)!, $"activities-{Guid.NewGuid():N}.tmp");
        try
        {
            ActivityDefinition[] definitions = GetDefinitions();
            using MemoryStream output = new();
            ActivityContent.Write(output, definitions);
            byte[] bytes = output.ToArray();
            using (FileStream stream = new(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(originalBytes))
            {
                throw new IOException("파일이 외부에서 변경되었습니다. 파일을 다시 열어 변경 내용을 확인해 주세요.");
            }
            File.Replace(tempPath, path, null);
            SetDocument(path, definitions, bytes);
            SetFileStatus("저장했습니다.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            SetFileStatus(exception.Message, isError: true);
        }
        finally
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Preserve the save result if temporary-file cleanup fails.
            }
        }
    }

    private void OnActivityTextChangedActioned(object sender, TextChangedEventArgs eventArgs)
    {
        Dispatcher.InvokeAsync(() => RefreshPreview(), DispatcherPriority.DataBind);
    }

    private void OnDrawActioned(object sender, RoutedEventArgs eventArgs)
    {
        RefreshPreview(draw: true);
    }

    private void OnContextChangedActioned(object sender, RoutedEventArgs eventArgs)
    {
        if (IsInitialized)
        {
            RefreshPreview();
        }
    }

    private void OnWindowClosingActioned(object? sender, CancelEventArgs eventArgs)
    {
        eventArgs.Cancel = !ConfirmDiscard();
    }

    private void LoadFile(string path)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            using MemoryStream input = new(bytes, writable: false);
            SetDocument(path, ActivityContent.Read(input), bytes);
            SetFileStatus(string.Empty);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            SetFileStatus(exception.Message, isError: true);
        }
    }

    private void SetDocument(string path, ActivityDefinition[] definitions, byte[] originalBytes)
    {
        _filePath = path;
        _originalBytes = originalBytes;
        _savedDefinitions = definitions;
        _rows = definitions.Select(definition => new ActivityRow(definition)).ToArray();
        _activityGrid.ItemsSource = _rows;
        _pathTxt.Text = path;
        _pathTxt.ToolTip = path;
        RefreshPreview();
    }

    private void RefreshPreview(bool draw = false)
    {
        bool isDirty = _rows.Any(row => row.IsDirty);
        Title = isDirty ? $"{WINDOW_TITLE} *" : WINDOW_TITLE;
        _saveBtn.IsEnabled = isDirty;
        if (_rows.Length == 0)
        {
            return;
        }
        try
        {
            ActivityDefinition[] definitions = GetDefinitions();
            ActivityContent.Validate(definitions);
            DAILY_CONDITION condition = (_conditionDrop.SelectedItem as ComboBoxItem)?.Tag is DAILY_CONDITION selectedCondition ? selectedCondition : DAILY_CONDITION.ORDINARY;
            ACTIVITY_KIND? lastActivity = (_lastActivityDrop.SelectedItem as ComboBoxItem)?.Tag is ACTIVITY_KIND selectedActivity ? selectedActivity : null;
            BehaviorContext context = new(condition, lastActivity, _cushionToggle.IsChecked == true, _walkAreaToggle.IsChecked == true, _bedToggle.IsChecked == true, _ballToggle.IsChecked == true,
                _nightToggle.IsChecked == true, _drawingToggle.IsChecked == true, _gardenToggle.IsChecked == true, (int)_drawingInterestSlider.Value, (int)_gardenInterestSlider.Value, _flowerGoalToggle.IsChecked == true);
            string? directory = Path.GetDirectoryName(_filePath);
            LifeContent? content = null;
            if (directory is not null && File.Exists(Path.Combine(directory, "Life.json")))
            {
                using FileStream input = File.OpenRead(Path.Combine(directory, "Life.json"));
                content = LifeContent.Read(input);
            }
            context = context with
            {
                Materials = _extraToolsToggle.IsChecked == true ? Enum.GetValues<MATERIAL_KIND>().ToHashSet() : null,
                EverydayTiming = _longDurationToggle.IsChecked == true,
                Facts = fact => fact switch
                {
                    LIFE_FACT.NIGHT => _nightToggle.IsChecked == true,
                    LIFE_FACT.HAS_CUSHION => _cushionToggle.IsChecked == true,
                    LIFE_FACT.COLOR_UNKNOWN => true,
                    _ => false
                }
            };
            ActivityCandidate[] candidates = BehaviorSelector.Evaluate(definitions, context, content);
            int total = candidates.Sum(candidate => candidate.Score);
            _drawBtn.IsEnabled = total > 0;
            _previewGrid.ItemsSource = candidates.Select(candidate => CreateCandidateRow(candidate, total, context)).ToArray();
            _previewStatusTxt.Foreground = Brushes.DarkSlateGray;
            ActivityCandidate? selected = draw ? BehaviorSelector.Select(candidates, Random.Shared) : null;
            if (selected is not null)
            {
                _previewStatusTxt.Text = $"{GetActivityName(selected.Definition.Kind)} 선택 · {selected.DurationSeconds}초";
            }
            else
            {
                _previewStatusTxt.Text = total == 0 ? "선택할 행동이 없어 캐릭터가 대기합니다." : string.Empty;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            _saveBtn.IsEnabled = false;
            _drawBtn.IsEnabled = false;
            _previewGrid.ItemsSource = null;
            _previewStatusTxt.Foreground = Brushes.Firebrick;
            _previewStatusTxt.Text = exception.Message;
        }
    }

    private ActivityDefinition[] GetDefinitions()
    {
        ActivityDefinition[] definitions = new ActivityDefinition[_rows.Length];
        for (int index = 0; index < _rows.Length; index++)
        {
            ActivityRow row = _rows[index];
            if (!int.TryParse(row.BaseWeight, out int weight) || !int.TryParse(row.DurationSeconds, out int duration))
            {
                throw new JsonException($"{row.Name}의 가중치와 지속 시간을 정수로 입력해 주세요.");
            }
            int? everyday = null;
            if (!string.IsNullOrWhiteSpace(row.EverydaySeconds))
            {
                if (!int.TryParse(row.EverydaySeconds, out int seconds))
                {
                    throw new JsonException($"{row.Name}의 느긋한 리듬 지속 시간은 정수로 입력해 주세요.");
                }
                everyday = seconds;
            }
            definitions[index] = new ActivityDefinition(row.Kind, weight, duration, everyday);
        }
        return definitions;
    }

    private bool ConfirmDiscard()
    {
        return !_rows.Any(row => row.IsDirty) || MessageBox.Show(this, "저장하지 않은 변경을 버리시겠습니까?", "행동 콘텐츠", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private void SetFileStatus(string message, bool isError = false)
    {
        _fileStatusTxt.Foreground = isError ? Brushes.Firebrick : Brushes.DarkSlateGray;
        _fileStatusTxt.Text = message;
    }

    private static CandidateRow CreateCandidateRow(ActivityCandidate candidate, int total, BehaviorContext context)
    {
        string probability = total > 0 ? ((double)candidate.Score / total).ToString("P1", CultureInfo.CurrentCulture) : "—";
        string location = candidate.Definition.Kind switch
        {
            ACTIVITY_KIND.REST => context.CushionAvailable ? "방석에서 휴식" : "제자리 휴식",
            ACTIVITY_KIND.PLAY => context.BallAvailable ? "공으로 놀이" : "제자리 놀이",
            ACTIVITY_KIND.SLEEP when context.BedAvailable => "침대에서 낮잠",
            ACTIVITY_KIND.SLEEP when context.CushionAvailable => "방석에서 낮잠",
            ACTIVITY_KIND.SLEEP => "제자리 낮잠",
            ACTIVITY_KIND.DRAW => context.FlowerGoalPending ? "꽃 그림 목표 진행" : "그림을 그릴 수 있음",
            ACTIVITY_KIND.GARDEN => "식물을 돌볼 수 있음",
            ACTIVITY_KIND.WALK => "산책 가능",
            _ => "도구 사용 가능"
        };
        return new CandidateRow(GetActivityName(candidate.Definition.Kind), candidate.Definition.BaseWeight, candidate.ConditionBonus, candidate.ContextBonus, -candidate.RepeatPenalty, candidate.DurationSeconds, candidate.Score, probability, candidate.ExclusionReason ?? location);
    }

    private static string GetActivityName(ACTIVITY_KIND kind)
    {
        return PersonalLife.ActivityName(kind);
    }

    public sealed class ActivityRow(ActivityDefinition definition)
    {
        private readonly string ORIGINAL_WEIGHT = definition.BaseWeight.ToString(CultureInfo.InvariantCulture);
        private readonly string ORIGINAL_DURATION = definition.DurationSeconds.ToString(CultureInfo.InvariantCulture);
        private readonly string ORIGINAL_EVERYDAY = definition.EverydaySeconds?.ToString(CultureInfo.InvariantCulture) ?? "";

        public ACTIVITY_KIND Kind { get; } = definition.Kind;
        public string Name => GetActivityName(Kind);
        public string BaseWeight { get; set; } = definition.BaseWeight.ToString(CultureInfo.InvariantCulture);
        public string DurationSeconds { get; set; } = definition.DurationSeconds.ToString(CultureInfo.InvariantCulture);
        public string EverydaySeconds { get; set; } = definition.EverydaySeconds?.ToString(CultureInfo.InvariantCulture) ?? "";
        internal bool IsDirty => BaseWeight != ORIGINAL_WEIGHT || DurationSeconds != ORIGINAL_DURATION || EverydaySeconds != ORIGINAL_EVERYDAY;
    }

    public sealed record CandidateRow(string Name, int BaseWeight, int ConditionBonus, int ContextBonus, int RepeatChange, int DurationSeconds, int Score, string Probability, string Result);
}
