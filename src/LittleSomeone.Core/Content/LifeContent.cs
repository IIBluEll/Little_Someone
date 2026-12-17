using System.Text.Json;
using System.Text.Json.Serialization;

namespace LittleSomeone.Core;

public enum LIFE_FACT
{
    FIRST_GIFT_IN_USE,
    FIRST_CRAYON_IN_USE,
    COLOR_UNKNOWN,
    FLOWER_OFFERED,
    GARDENING,
    FOCUSED,
    NIGHT,
    HAS_CUSHION,
    SPRING,
    SUMMER,
    AUTUMN,
    WINTER,
    COMMEMORATION
}

public sealed record LifeCondition(LIFE_FACT Fact, bool Expected = true);
public sealed record ConditionGroup(LifeCondition[] Conditions, bool Any = false)
{
    public bool Matches(Func<LIFE_FACT, bool> facts)
    {
        return Any ? Conditions.Any(condition => facts(condition.Fact) == condition.Expected) : Conditions.All(condition => facts(condition.Fact) == condition.Expected);
    }
}

public sealed record DialogueDefinition(string Id, string Group, string Text, int Weight = 1, int RepeatSeconds = 120, bool Active = true, bool Reviewed = true, bool AsksForColor = false, ConditionGroup? When = null);
public sealed record GestureDefinition(string Id, ACTIVITY_KIND Activity, ACTIVITY_GESTURE Gesture, int Weight, int Seconds, ConditionGroup? When = null);
public sealed record ActivityRule(ACTIVITY_KIND Activity, ConditionGroup When, int Bonus = 0, bool Required = false);
public sealed record InteractionDefinition(string Id, string Trigger, string DialogueGroup, bool Autonomous = false, ConditionGroup? When = null);
public sealed record SpriteFrame(int X, int Y, int Width, int Height, int Milliseconds, int OffsetX = 0, int OffsetY = 0);
public sealed record AnimationDefinition(string Id, ACTIVITY_KIND Activity, string Image, SpriteFrame[] Frames, bool Loop = true, string? OverlayImage = null)
{
    public int GetFrameIndex(TimeSpan elapsed)
    {
        int total = Frames.Sum(frame => frame.Milliseconds);
        double position = Loop ? elapsed.TotalMilliseconds % total : Math.Min(elapsed.TotalMilliseconds, total - 1);
        for (int index = 0; index < Frames.Length - 1; index++)
        {
            position -= Frames[index].Milliseconds;
            if (position < 0)
            {
                return index;
            }
        }
        return Frames.Length - 1;
    }
}
public sealed record FurnitureLayout(FURNITURE_KIND Kind, double OffsetX, double OffsetY);
public sealed record SoundDefinition(string Trigger, string File, double Volume = 0.45);

public sealed record LifeContent
{
    private static readonly JsonSerializerOptions OPTIONS = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public DialogueDefinition[] Dialogues { get; init; } = [];
    public GestureDefinition[] Gestures { get; init; } = [];
    public ActivityRule[] ActivityRules { get; init; } = [];
    public InteractionDefinition[] Interactions { get; init; } = [];
    public AnimationDefinition[] Animations { get; init; } = [];
    public FurnitureLayout[] Furniture { get; init; } = [];
    public SoundDefinition[] Sounds { get; init; } = [];

    public static LifeContent Read(Stream stream)
    {
        LifeContent content = JsonSerializer.Deserialize<LifeContent>(stream, OPTIONS) ?? throw new JsonException("콘텐츠 원본이 비어 있습니다.");
        content.Validate();
        return content;
    }

    public string ToJson()
    {
        Validate();
        return JsonSerializer.Serialize(this, OPTIONS);
    }

    public LifeContent ForRelease()
    {
        DialogueDefinition[] dialogues = Dialogues.Where(item => item.Active && item.Reviewed).ToArray();
        if (Interactions.Any(interaction => !dialogues.Any(line => line.Group == interaction.DialogueGroup)))
        {
            throw new JsonException("배포 대사에서 제외되는 그룹을 사용하는 상호작용이 있습니다.");
        }
        return this with { Dialogues = dialogues };
    }

    public void Validate()
    {
        if (Dialogues is null || Gestures is null || ActivityRules is null || Interactions is null || Animations is null || Furniture is null || Sounds is null)
        {
            throw new JsonException("콘텐츠 목록에는 null을 사용할 수 없습니다.");
        }
        CheckIds(Dialogues.Select(item => item?.Id), "대사");
        CheckIds(Gestures.Select(item => item?.Id), "몸짓");
        CheckIds(Interactions.Select(item => item?.Id), "상호작용");
        CheckIds(Animations.Select(item => item?.Id), "애니메이션");
        foreach (DialogueDefinition item in Dialogues)
        {
            if (string.IsNullOrWhiteSpace(item.Group) || string.IsNullOrWhiteSpace(item.Text) || item.Weight is < 1 or > 1000 || item.RepeatSeconds is < 0 or > 86400 ||
                item.Text.Replace("{character}", "").Replace("{player}", "").IndexOfAny(['{', '}']) >= 0)
            {
                throw new JsonException($"대사 {item.Id}의 그룹, 본문, 변수 또는 수치가 올바르지 않습니다.");
            }
            CheckConditions(item.When);
        }
        foreach (GestureDefinition item in Gestures)
        {
            if (!Enum.IsDefined(item.Activity) || !Enum.IsDefined(item.Gesture) || item.Weight is < 1 or > 1000 || item.Seconds is < 1 or > 120)
            {
                throw new JsonException($"몸짓 {item.Id}의 설정이 올바르지 않습니다.");
            }
            CheckConditions(item.When);
        }
        foreach (ActivityRule item in ActivityRules)
        {
            if (item is null || !Enum.IsDefined(item.Activity) || item.When is null || item.Bonus is < -1000 or > 1000)
            {
                throw new JsonException("행동 조건의 활동 또는 보정값이 올바르지 않습니다.");
            }
            CheckConditions(item.When);
        }
        foreach (InteractionDefinition item in Interactions)
        {
            if (string.IsNullOrWhiteSpace(item.Trigger) || string.IsNullOrWhiteSpace(item.DialogueGroup) || item.Trigger.Length > 60 || item.DialogueGroup.Length > 60 || !Dialogues.Any(line => line.Group == item.DialogueGroup))
            {
                throw new JsonException($"상호작용 {item.Id}의 트리거 또는 대사 그룹을 확인해 주세요.");
            }
            CheckConditions(item.When);
        }
        if (Furniture.Any(item => item is null || !Enum.IsDefined(item.Kind) || Math.Abs(item.OffsetX) > 256 || Math.Abs(item.OffsetY) > 256) || Furniture.Select(item => item.Kind).Distinct().Count() != Furniture.Length)
        {
            throw new JsonException("가구 사용 지점이 중복되었거나 256픽셀 범위를 넘었습니다.");
        }
        if (Animations.Select(item => item.Activity).Distinct().Count() != Animations.Length)
        {
            throw new JsonException("활동별 애니메이션은 하나씩 지정해 주세요.");
        }
        foreach (AnimationDefinition item in Animations)
        {
            if (!Enum.IsDefined(item.Activity) || !IsPng(item.Image) || (item.OverlayImage is { } layer && !IsPng(layer)) ||
                item.Frames is not { Length: > 0 and <= 128 } ||
                item.Frames.Any(frame => frame is null || frame.X is < 0 or > 8192 || frame.Y is < 0 or > 8192 || frame.Width is < 1 or > 1024 || frame.Height is < 1 or > 1024 ||
                    frame.Milliseconds is < 16 or > 60000 || frame.OffsetX is < -72 or > 72 || frame.OffsetY is < -72 or > 72))
            {
                throw new JsonException($"애니메이션 {item.Id}의 PNG 경로 또는 프레임을 확인해 주세요.");
            }
        }
        CheckIds(Sounds.Select(item => item?.Trigger), "오디오 트리거");
        foreach (SoundDefinition item in Sounds)
        {
            if (!IsAssetPath(item.File) || !item.File.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || item.Volume is < 0 or > 1)
            {
                throw new JsonException($"오디오 트리거 {item.Trigger}의 WAV 경로 또는 음량을 확인해 주세요.");
            }
        }
    }

    public DialogueDefinition[] GetDialogueCandidates(string group, Func<LIFE_FACT, bool> facts)
    {
        return Dialogues.Where(line => line.Group == group && line.Active && line.Reviewed && (line.When?.Matches(facts) ?? true)).ToArray();
    }

    private static void CheckIds(IEnumerable<string?> ids, string label)
    {
        HashSet<string> unique = new(StringComparer.Ordinal);
        if (ids.Any(id => string.IsNullOrWhiteSpace(id) || id.Length > 80 || !unique.Add(id)))
        {
            throw new JsonException($"{label} ID가 비어 있거나 중복되었습니다.");
        }
    }

    private static void CheckConditions(ConditionGroup? group)
    {
        if (group is not null && (group.Conditions is not { Length: > 0 } || group.Conditions.Any(condition => condition is null || !Enum.IsDefined(condition.Fact))))
        {
            throw new JsonException("조건 그룹에는 지원되는 조건이 하나 이상 필요합니다.");
        }
    }

    private static bool IsAssetPath(string? path)
    {
        return !string.IsNullOrWhiteSpace(path) && path.IndexOfAny([':', '\\', '?', '*']) < 0 && path.Split('/').All(segment => segment is not ("" or "." or ".."));
    }

    private static bool IsPng(string path) => IsAssetPath(path) && path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
}
