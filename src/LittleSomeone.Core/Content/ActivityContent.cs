using System.Text.Json;
using System.Text.Json.Serialization;

namespace LittleSomeone.Core;

public enum ACTIVITY_KIND
{
    REST,
    WALK,
    PLAY,
    SLEEP,
    DRAW,
    GARDEN
}

public sealed record ActivityDefinition(ACTIVITY_KIND Kind, int BaseWeight, int DurationSeconds);

public static class ActivityContent
{
    private static readonly JsonSerializerOptions JSON_OPTIONS = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<ACTIVITY_KIND>(allowIntegerValues: false) }
    };

    public static ActivityDefinition[] Read(Stream stream)
    {
        ActivityDefinition[] definitions = JsonSerializer.Deserialize<ActivityDefinition[]>(stream, JSON_OPTIONS) ?? [];
        if (definitions.Length == 3 && definitions.All(definition => definition is not null && definition.Kind != ACTIVITY_KIND.SLEEP))
        {
            definitions = [.. definitions, new ActivityDefinition(ACTIVITY_KIND.SLEEP, 12, 75)];
        }
        if (definitions.Length == 4 && definitions.All(definition => definition is not null && definition.Kind is not (ACTIVITY_KIND.DRAW or ACTIVITY_KIND.GARDEN)))
        {
            definitions = [.. definitions, new ActivityDefinition(ACTIVITY_KIND.DRAW, 32, 22), new ActivityDefinition(ACTIVITY_KIND.GARDEN, 30, 18)];
        }
        Validate(definitions);
        return definitions;
    }

    public static void Write(Stream stream, ActivityDefinition[] definitions)
    {
        Validate(definitions);
        JsonSerializer.Serialize(stream, definitions, JSON_OPTIONS);
    }

    public static void Validate(ActivityDefinition[] definitions)
    {
        HashSet<ACTIVITY_KIND> kinds = [];
        foreach (ActivityDefinition definition in definitions)
        {
            if (definition is null || !Enum.IsDefined(definition.Kind) || !kinds.Add(definition.Kind))
            {
                throw new JsonException("행동 ID가 비어 있거나 중복되었습니다.");
            }
            if (definition.BaseWeight is < 0 or > 1000 || definition.DurationSeconds is < 1 or > 86400)
            {
                throw new JsonException($"{definition.Kind}의 가중치는 0~1000, 지속 시간은 1~86400초로 입력해 주세요.");
            }
        }
        if (kinds.Count != Enum.GetValues<ACTIVITY_KIND>().Length)
        {
            throw new JsonException("휴식, 산책, 혼자 놀기, 낮잠, 그림, 원예 정의가 각각 하나씩 필요합니다.");
        }
    }
}
