using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using LittleSomeone.Core;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;

namespace LittleSomeone.Editor;

public partial class ContentEditorWindow : Window
{
    private static readonly JsonSerializerOptions JSON_OPTIONS = new() { WriteIndented = true };
    private static readonly string[] CSV_HEADER = ["id", "group", "text", "weight", "repeatSeconds", "active", "reviewed", "asksForColor"];
    private readonly ActivityDefinition[] DEFINITIONS;
    private readonly ActivityDefinition[] SAVED_DEFINITIONS;
    private readonly ObservableCollection<DialogueRow> LINES = [];
    private readonly DispatcherTimer SPRITE_TIMER = new() { Interval = TimeSpan.FromMilliseconds(20) };
    private readonly Stack<DialogueDefinition[]> DIALOGUE_UNDO = new();
    private readonly Dictionary<string, TextBox> SECTIONS;
    private readonly string? INITIAL_DIRECTORY;
    private string? _path;
    private byte[]? _originalBytes;
    private string? _originalText;

    internal ContentEditorWindow(string? directory, ActivityDefinition[] definitions, ActivityDefinition[] savedDefinitions)
    {
        InitializeComponent();
        INITIAL_DIRECTORY = directory;
        DEFINITIONS = definitions;
        SAVED_DEFINITIONS = savedDefinitions;
        SECTIONS = new()
        {
            ["gestures"] = _gestureInput, ["activityRules"] = _rulesInput, ["interactions"] = _interactionInput,
            ["animations"] = _animationsInput, ["furniture"] = _furnitureInput, ["sounds"] = _soundsInput
        };
        _dialogueGrid.ItemsSource = LINES;
        CollectionViewSource.GetDefaultView(LINES).Filter = item => item is DialogueRow row && MatchesFilter(row);
        Closed += (_, _) => SPRITE_TIMER.Stop();
        string path = System.IO.Path.Combine(directory ?? AppContext.BaseDirectory, "Life.json");
        Run(() =>
        {
            if (File.Exists(path))
            {
                LoadFile(path);
            }
            else
            {
                SetDocument(path, new LifeContent(), null);
            }
        });
    }

    private void LoadFile(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        using MemoryStream input = new(bytes, writable: false);
        SetDocument(path, LifeContent.Read(input), bytes);
    }

    private void SetDocument(string path, LifeContent content, byte[]? originalBytes)
    {
        _path = path;
        _originalBytes = originalBytes;
        _pathTxt.Text = path;
        _pathTxt.ToolTip = path;
        JsonObject root = JsonNode.Parse(content.ToJson())!.AsObject();
        foreach ((string property, TextBox field) in SECTIONS)
        {
            field.Text = root[property]!.ToJsonString(JSON_OPTIONS);
        }
        JsonObject conditions = new();
        foreach (JsonNode? entry in root["dialogues"]!.AsArray())
        {
            if (entry!["when"] is { } when)
            {
                conditions[entry["id"]!.GetValue<string>()] = when.DeepClone();
            }
        }
        _dialogueConditionsInput.Text = conditions.ToJsonString(JSON_OPTIONS);
        SetRows(content.Dialogues);
        DIALOGUE_UNDO.Clear();
        _originalText = GetEditText();
    }

    private LifeContent GetContent()
    {
        _dialogueGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        _dialogueGrid.CommitEdit(DataGridEditingUnit.Row, true);
        JsonObject root = new();
        foreach ((string property, TextBox field) in SECTIONS)
        {
            root[property] = JsonNode.Parse(field.Text) as JsonArray ?? throw new JsonException($"{property}에는 JSON 배열이 필요합니다.");
        }
        JsonObject conditions = JsonNode.Parse(_dialogueConditionsInput.Text) as JsonObject ?? throw new JsonException("대사 조건은 ID를 키로 사용하는 JSON 객체여야 합니다.");
        JsonArray dialogues = new();
        foreach (DialogueRow row in LINES)
        {
            JsonObject item = new()
            {
                ["id"] = row.Id, ["group"] = row.Group, ["text"] = row.Text,
                ["weight"] = row.Weight, ["repeatSeconds"] = row.RepeatSeconds,
                ["active"] = row.Active, ["reviewed"] = row.Reviewed, ["asksForColor"] = row.AsksForColor,
                ["when"] = conditions[row.Id]?.DeepClone()
            };
            dialogues.Add(item);
        }
        if (conditions.Any(entry => !LINES.Any(row => row.Id == entry.Key)))
        {
            throw new JsonException("대사 조건의 ID에 해당하는 문장이 없습니다.");
        }
        root["dialogues"] = dialogues;
        using MemoryStream input = new(Encoding.UTF8.GetBytes(root.ToJsonString()), writable: false);
        return LifeContent.Read(input);
    }

    private string GetEditText()
    {
        return JsonSerializer.Serialize(LINES) + _dialogueConditionsInput.Text + string.Join("\n", SECTIONS.Values.Select(input => input.Text));
    }

    private bool ConfirmDiscard()
    {
        return _originalText is null || _originalText == GetEditText() ||
            MessageBox.Show(this, "저장하지 않은 생활 콘텐츠를 닫으시겠습니까?", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    private void OnClosingActioned(object? sender, CancelEventArgs args)
    {
        _dialogueGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        args.Cancel = !ConfirmDiscard();
    }

    private void OnOpenActioned(object sender, RoutedEventArgs args)
    {
        OpenFileDialog dialog = new() { Filter = "생활 콘텐츠 JSON (*.json)|*.json", InitialDirectory = INITIAL_DIRECTORY ?? "" };
        if (dialog.ShowDialog(this) == true && ConfirmDiscard())
        {
            Run(() => LoadFile(dialog.FileName));
        }
    }

    private void OnSaveActioned(object sender, RoutedEventArgs args)
    {
        Run(() =>
        {
            string path = _path ?? throw new IOException("먼저 원본 위치를 선택해 주세요.");
            LifeContent content = GetContent();
            if (File.Exists(path) ? _originalBytes is null || !File.ReadAllBytes(path).AsSpan().SequenceEqual(_originalBytes) : _originalBytes is not null)
            {
                throw new IOException("원본이 외부에서 변경되었습니다. 파일을 다시 열어 주세요.");
            }
            byte[] bytes = Encoding.UTF8.GetBytes(content.ToJson());
            WriteCopy(path, bytes);
            SetDocument(path, content, bytes);
            _statusTxt.Text = "생활 콘텐츠 원본을 저장했습니다.";
        });
    }

    private void OnValidateActioned(object sender, RoutedEventArgs args)
    {
        Run(() =>
        {
            LifeContent content = GetContent();
            string[] missing = MissingAssets(content);
            _statusTxt.Text = missing.Length == 0 ? "정의와 파일 참조를 확인했습니다." : $"원본 정의를 확인했습니다. 준비할 리소스 {string.Join(", ", missing)}";
        });
    }

    private void OnExportReleaseActioned(object sender, RoutedEventArgs args)
    {
        Run(() =>
        {
            LifeContent release = GetContent().ForRelease();
            string[] missing = MissingAssets(release);
            if (missing.Length > 0)
            {
                throw new IOException($"배포본에 필요한 파일을 찾을 수 없습니다. {string.Join(", ", missing)}");
            }
            SaveFileDialog dialog = new() { Filter = "검수된 콘텐츠 JSON (*.json)|*.json", FileName = "Life.json" };
            if (dialog.ShowDialog(this) == true)
            {
                if (_path is not null && System.IO.Path.GetFullPath(_path).Equals(System.IO.Path.GetFullPath(dialog.FileName), StringComparison.OrdinalIgnoreCase))
                {
                    throw new IOException("배포본은 편집 원본과 다른 경로에 저장해 주세요.");
                }
                WriteCopy(dialog.FileName, Encoding.UTF8.GetBytes(release.ToJson()));
                _statusTxt.Text = "활성·검수 완료 대사를 포함한 배포본을 생성했습니다.";
            }
        });
    }

    private string AssetPath(string relative) => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(_path) ?? AppContext.BaseDirectory, "Assets", relative);

    private string[] MissingAssets(LifeContent content)
    {
        return content.Animations.SelectMany(item => item.OverlayImage is { } overlay ? new[] { item.Image, overlay } : new[] { item.Image })
            .Concat(content.Sounds.Select(item => item.File)).Distinct().Where(path => !File.Exists(AssetPath(path))).ToArray();
    }

    private void OnFilterActioned(object sender, TextChangedEventArgs args)
    {
        if (_dialogueGrid?.ItemsSource is { } source)
        {
            CollectionViewSource.GetDefaultView(source).Refresh();
        }
    }

    private bool MatchesFilter(DialogueRow row)
    {
        string query = _filterInput.Text.Trim();
        return row.Id.Contains(query, StringComparison.OrdinalIgnoreCase) || row.Group.Contains(query, StringComparison.OrdinalIgnoreCase) || row.Text.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private void SetRows(IEnumerable<DialogueDefinition> lines)
    {
        LINES.Clear();
        foreach (DialogueDefinition line in lines)
        {
            LINES.Add(new DialogueRow(line));
        }
    }

    private void OnAddDialogueActioned(object sender, RoutedEventArgs args)
    {
        EditDialogue(null);
    }

    private void OnDuplicateDialogueActioned(object sender, RoutedEventArgs args)
    {
        if (_dialogueGrid.SelectedItem is DialogueRow original)
        {
            EditDialogue(original);
        }
    }

    private void EditDialogue(DialogueRow? original)
    {
        DIALOGUE_UNDO.Push(LINES.Select(row => row.Definition()).ToArray());
        DialogueDefinition row = original?.Definition() ?? new DialogueDefinition("", "talk", "", Active: false, Reviewed: false);
        DialogueRow created = new(row with { Id = $"draft-{Guid.NewGuid():N}", Active = false, Reviewed = false });
        LINES.Add(created);
        _filterInput.Clear();
        _dialogueGrid.SelectedItem = created;
        _dialogueGrid.ScrollIntoView(created);
    }

    private void OnUndoDialogueActioned(object sender, RoutedEventArgs args)
    {
        if (DIALOGUE_UNDO.TryPop(out DialogueDefinition[]? previous))
        {
            SetRows(previous);
        }
    }

    private void OnPreviewLineActioned(object sender, RoutedEventArgs args)
    {
        Run(() =>
        {
            LifeContent content = GetContent();
            if (_dialogueGrid.SelectedItem is not DialogueRow row)
            {
                return;
            }
            DialogueDefinition definition = content.Dialogues.First(item => item.Id == row.Id);
            string condition = definition.When is { } when ? string.Join(when.Any ? " 또는 " : " 그리고 ", when.Conditions.Select(item => $"{item.Fact}={item.Expected}")) : "항상";
            string usage = string.Join(", ", content.Interactions.Where(item => item.DialogueGroup == definition.Group).Select(item => item.Trigger));
            int sample = _dialogueScenarioDrop.SelectedIndex;
            bool IsFactTrue(LIFE_FACT fact) => fact switch
            {
                LIFE_FACT.FIRST_GIFT_IN_USE or LIFE_FACT.FIRST_CRAYON_IN_USE => sample == 0,
                LIFE_FACT.COLOR_UNKNOWN or LIFE_FACT.HAS_CUSHION => true,
                LIFE_FACT.FOCUSED or LIFE_FACT.GARDENING => sample == 2,
                _ => false
            };
            bool eligible = content.GetDialogueCandidates(definition.Group, IsFactTrue).Any(item => item.Id == definition.Id);
            _linePreviewTxt.Text = definition.Text.Replace("{character}", "아이").Replace("{player}", "친구, ") + Environment.NewLine +
                $"조건 {condition} · 사용처 {(usage.Length > 0 ? usage : "없음")} · {(eligible ? "이 상황의 대사 후보" : "이 상황에서 제외")}";
        });
    }

    private void OnImportCsvActioned(object sender, RoutedEventArgs args)
    {
        OpenFileDialog dialog = new() { Filter = "대사 CSV (*.csv)|*.csv", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }
        Run(() =>
        {
            _dialogueGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            DialogueDefinition[] before = LINES.Select(row => row.Definition()).ToArray();
            Dictionary<string, DialogueDefinition> merged = before.ToDictionary(item => item.Id, StringComparer.Ordinal);
            HashSet<string> seen = new(StringComparer.Ordinal);
            using TextFieldParser parser = new(dialog.FileName, Encoding.UTF8) { TextFieldType = FieldType.Delimited, HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
            parser.SetDelimiters(",");
            if (parser.ReadFields() is not { } header || !header.SequenceEqual(CSV_HEADER))
            {
                throw new IOException("대사 CSV 열 이름이 일치하지 않습니다. 편집기에서 내보낸 CSV 양식을 사용해 주세요.");
            }
            int added = 0;
            int changed = 0;
            while (!parser.EndOfData)
            {
                long line = parser.LineNumber;
                string[] fields = parser.ReadFields() ?? [];
                if (fields.Length != CSV_HEADER.Length || !int.TryParse(fields[3], out int weight) || !int.TryParse(fields[4], out int interval) ||
                    !bool.TryParse(fields[5], out bool active) || !bool.TryParse(fields[6], out bool reviewed) || !bool.TryParse(fields[7], out bool asks))
                {
                    throw new IOException($"CSV {line}행의 열 수 또는 값이 올바르지 않습니다.");
                }
                string id = fields[0].Trim();
                if (id.Length > 0 && (!seen.Add(id) || !merged.ContainsKey(id)))
                {
                    throw new IOException($"CSV {line}행의 ID가 중복되었거나 원본에 없습니다. 새 대사는 ID를 비워 주세요.");
                }
                bool exists = id.Length > 0;
                id = exists ? id : $"draft-{Guid.NewGuid():N}";
                DialogueDefinition updated = new(id, fields[1], fields[2], weight, interval, active, reviewed, asks);
                if (exists && merged[id] == updated)
                {
                    continue;
                }
                merged[id] = updated with { Reviewed = false };
                added += exists ? 0 : 1;
                changed += exists ? 1 : 0;
            }
            if (added + changed == 0)
            {
                _statusTxt.Text = "가져올 변경이 없습니다.";
                return;
            }
            if (MessageBox.Show(this, $"추가 {added}개, 변경 {changed}개를 적용하시겠습니까? 변경된 대사를 다시 검수할 수 있습니다.", "대사 CSV",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
            {
                DIALOGUE_UNDO.Push(before);
                SetRows(merged.Values);
                _statusTxt.Text = "CSV 변경을 적용했습니다. 오류 검사 후 원본을 저장하세요.";
            }
        });
    }

    private void OnExportCsvActioned(object sender, RoutedEventArgs args)
    {
        SaveFileDialog dialog = new() { Filter = "대사 CSV (*.csv)|*.csv", FileName = "Dialogue.csv" };
        if (dialog.ShowDialog(this) == true)
        {
            Run(() =>
            {
                _dialogueGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                string[] lines = LINES.Where(MatchesFilter).Select(row => string.Join(",", new[] { Csv(row.Id), Csv(row.Group), Csv(row.Text),
                    row.Weight.ToString(CultureInfo.InvariantCulture), row.RepeatSeconds.ToString(CultureInfo.InvariantCulture), row.Active.ToString(), row.Reviewed.ToString(), row.AsksForColor.ToString() })).ToArray();
                WriteCopy(dialog.FileName, Encoding.UTF8.GetBytes(string.Join("\r\n", new[] { string.Join(",", CSV_HEADER) }.Concat(lines))));
                _statusTxt.Text = $"대사 {lines.Length}개를 내보냈습니다.";
            });
        }
    }

    private static string Csv(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

    private void OnSpritePreviewActioned(object sender, RoutedEventArgs args)
    {
        Run(() =>
        {
            SPRITE_TIMER.Stop();
            AnimationDefinition animation = GetContent().Animations.FirstOrDefault(item => item.Id == _animationIdInput.Text.Trim()) ?? throw new IOException("미리 볼 애니메이션 ID를 입력해 주세요.");
            BitmapSource image = ReadPreviewImage(animation.Image);
            BitmapSource? overlay = animation.OverlayImage is { } layer ? ReadPreviewImage(layer) : null;
            ImageSource[] frames = animation.Frames.Select(frame =>
            {
                Int32Rect bounds = new(frame.X, frame.Y, frame.Width, frame.Height);
                int right = bounds.X + bounds.Width;
                int bottom = bounds.Y + bounds.Height;
                if (right > image.PixelWidth || bottom > image.PixelHeight || (overlay is not null && (right > overlay.PixelWidth || bottom > overlay.PixelHeight)))
                {
                    throw new IOException("프레임 중 하나 이상이 PNG 이미지 범위를 벗어납니다.");
                }
                DrawingGroup group = new();
                Rect destination = new(frame.OffsetX + 72, frame.OffsetY + 72, 72, 72);
                group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 216, 216))));
                group.Children.Add(new ImageDrawing(new CroppedBitmap(image, bounds), destination));
                if (overlay is not null)
                {
                    group.Children.Add(new ImageDrawing(new CroppedBitmap(overlay, bounds), destination));
                }
                return (ImageSource)new DrawingImage(group);
            }).ToArray();
            _previewImg.Source = frames[0];
            EventHandler? tick = null;
            System.Diagnostics.Stopwatch stopwatch = System.Diagnostics.Stopwatch.StartNew();
            tick = (_, _) =>
            {
                int index = animation.GetFrameIndex(stopwatch.Elapsed);
                _previewImg.Source = frames[index];
                if (!animation.Loop && index == frames.Length - 1)
                {
                    SPRITE_TIMER.Stop();
                    SPRITE_TIMER.Tick -= tick;
                }
            };
            if (_spriteTick is not null)
            {
                SPRITE_TIMER.Tick -= _spriteTick;
            }
            _spriteTick = tick;
            SPRITE_TIMER.Tick += tick;
            SPRITE_TIMER.Start();
        });
    }

    private EventHandler? _spriteTick;

    private BitmapSource ReadPreviewImage(string path)
    {
        using FileStream source = File.OpenRead(AssetPath(path));
        BitmapImage image = new();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = source;
        image.EndInit();
        return image;
    }

    private void OnFurniturePreviewActioned(object sender, RoutedEventArgs args)
    {
        Run(() =>
        {
            _furniturePreview.Children.Clear();
            double y = 16;
            foreach (FurnitureLayout layout in GetContent().Furniture)
            {
                TextBlock label = new() { Text = $"{layout.Kind} ({layout.OffsetX:+0;-0;0}, {layout.OffsetY:+0;-0;0})", FontSize = 11 };
                Canvas.SetLeft(label, 10);
                Canvas.SetTop(label, y);
                _furniturePreview.Children.Add(label);
                Ellipse point = new() { Width = 7, Height = 7, Fill = Brushes.Teal };
                Canvas.SetLeft(point, 155 + layout.OffsetX / 8);
                Canvas.SetTop(point, y + 4 + layout.OffsetY / 10);
                _furniturePreview.Children.Add(point);
                y += 22;
            }
        });
    }

    private Scenario ReadScenario()
    {
        if (!DateTimeOffset.TryParse(_scenarioTimeInput.Text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset start) ||
            !int.TryParse(_scenarioSeedInput.Text, out int seed) || !int.TryParse(_scenarioMinutesInput.Text, out int minutes) || minutes is < 1 or > 1440 ||
            start.Year is < 1900 or > 9998)
        {
            throw new IOException("시작 시각, 정수 시드와 1~1440분 범위의 진행 시간을 입력해 주세요.");
        }
        return new Scenario(start, seed, minutes, _scenarioToolsToggle.IsChecked == true, _scenarioFocusToggle.IsChecked == true, _scenarioCushionToggle.IsChecked == true, _scenarioRhythmToggle.IsChecked == true);
    }

    private string Simulate(Scenario scenario, LifeContent content, ActivityDefinition[] definitions)
    {
        FurnitureState[] furniture = FurnitureState.CreateDefaults(new(600, 350), new(420, 330), new(350, 350))
            .Select(item => item.Kind == FURNITURE_KIND.CUSHION ? item with { IsPlaced = scenario.Cushion } : item).ToArray();
        GameSimulation simulation = GameSimulation.Create(scenario.Start, TimeZoneInfo.Utc, new WorldPoint(500, 260), furniture, definitions, content, scenario.Seed);
        simulation.Focused = scenario.Focus;
        simulation.EverydayTiming = scenario.EverydayTiming;
        if (scenario.Tools)
        {
            foreach (MATERIAL_KIND kind in Enum.GetValues<MATERIAL_KIND>())
            {
                simulation.Give(kind);
            }
        }
        LifeSpace space = new(new WorldBounds(0, 0, 800, 600), new WorldBounds(390, 300, 455, 355));
        Dictionary<ACTIVITY_KIND, int> minutes = [];
        for (int minute = 1; minute <= scenario.Minutes; minute++)
        {
            simulation.AdvanceOffline(scenario.Start.AddMinutes(minute), space);
            if (simulation.State.Activity.Kind is { } kind)
            {
                minutes[kind] = minutes.GetValueOrDefault(kind) + 1;
            }
        }
        string[] candidates = simulation.LastCandidates.Select(candidate => $"{PersonalLife.ActivityName(candidate.Definition.Kind)} · {candidate.ExclusionReason ?? $"기본 {candidate.Definition.BaseWeight}, 상태 {candidate.ConditionBonus:+0;-0;0}, 상황 {candidate.ContextBonus:+0;-0;0}, 반복 -{candidate.RepeatPenalty}, 결과 {candidate.Score}"}").ToArray();
        string counts = string.Join(", ", minutes.OrderBy(pair => pair.Key).Select(pair => $"{PersonalLife.ActivityName(pair.Key)} {pair.Value}"));
        return $"분마다 관찰한 활동 횟수\n{counts}\n\n마지막 행동 후보\n{string.Join("\n", candidates)}\n\n기억 {simulation.State.Experience.Memories.Length}개 · 그림 {simulation.State.Experience.Drawings.Length}개 · 식물 {simulation.State.Experience.Plants.Length}개";
    }

    private void OnRunScenarioActioned(object sender, RoutedEventArgs args)
    {
        Run(() => _scenarioOutput.Text = Simulate(ReadScenario(), GetContent(), DEFINITIONS));
    }

    private void OnCompareScenarioActioned(object sender, RoutedEventArgs args)
    {
        Run(() =>
        {
            Scenario scenario = ReadScenario();
            using MemoryStream original = new(_originalBytes ?? Encoding.UTF8.GetBytes("{}"), writable: false);
            _scenarioOutput.Text = "저장된 콘텐츠\n" + Simulate(scenario, LifeContent.Read(original), SAVED_DEFINITIONS) + "\n\n편집 중인 콘텐츠\n" + Simulate(scenario, GetContent(), DEFINITIONS);
        });
    }

    private void OnSaveScenarioActioned(object sender, RoutedEventArgs args)
    {
        SaveFileDialog dialog = new() { Filter = "가상 상황 JSON (*.json)|*.json", FileName = "LifeScenario.json" };
        if (dialog.ShowDialog(this) == true)
        {
            Run(() => WriteCopy(dialog.FileName, JsonSerializer.SerializeToUtf8Bytes(ReadScenario(), JSON_OPTIONS)));
        }
    }

    private void OnOpenScenarioActioned(object sender, RoutedEventArgs args)
    {
        OpenFileDialog dialog = new() { Filter = "가상 상황 JSON (*.json)|*.json", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true)
        {
            Run(() =>
            {
                Scenario scenario = JsonSerializer.Deserialize<Scenario>(File.ReadAllBytes(dialog.FileName)) ?? throw new JsonException("가상 상황이 비어 있습니다.");
                _scenarioTimeInput.Text = scenario.Start.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                _scenarioMinutesInput.Text = scenario.Minutes.ToString(CultureInfo.InvariantCulture);
                _scenarioSeedInput.Text = scenario.Seed.ToString(CultureInfo.InvariantCulture);
                _scenarioToolsToggle.IsChecked = scenario.Tools;
                _scenarioFocusToggle.IsChecked = scenario.Focus;
                _scenarioCushionToggle.IsChecked = scenario.Cushion;
                _scenarioRhythmToggle.IsChecked = scenario.EverydayTiming;
            });
        }
    }

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or NotSupportedException or MalformedLineException or FormatException)
        {
            _statusTxt.Text = exception.Message;
        }
    }

    private static void WriteCopy(string path, byte[] bytes)
    {
        string temp = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public sealed class DialogueRow(DialogueDefinition line) : INotifyPropertyChanged
    {
        private string _text = line.Text;
        private string _group = line.Group;
        public string Id { get; set; } = line.Id;
        public string Group
        {
            get => _group;
            set => ChangeReviewedField(ref _group, value);
        }
        public string Text
        {
            get => _text;
            set => ChangeReviewedField(ref _text, value);
        }
        public int Weight { get; set; } = line.Weight;
        public int RepeatSeconds { get; set; } = line.RepeatSeconds;
        public bool Active { get; set; } = line.Active;
        public bool Reviewed { get; set; } = line.Reviewed;
        public bool AsksForColor { get; set; } = line.AsksForColor;
        public event PropertyChangedEventHandler? PropertyChanged;

        internal DialogueDefinition Definition() => new(Id, Group, Text, Weight, RepeatSeconds, Active, Reviewed, AsksForColor);

        private void ChangeReviewedField(ref string field, string value)
        {
            if (field != value)
            {
                field = value;
                Reviewed = false;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Reviewed)));
            }
        }
    }

    public sealed record Scenario(DateTimeOffset Start, int Seed, int Minutes, bool Tools, bool Focus, bool Cushion, bool EverydayTiming = false);
}
