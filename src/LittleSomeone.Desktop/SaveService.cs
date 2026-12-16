using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using LittleSomeone.Core;

namespace LittleSomeone.Desktop;

internal sealed record SaveData(int Version, DateTimeOffset LastSavedAtUtc, DateTimeOffset LastSimulatedAtUtc, GameState State);

internal sealed class SaveService : IDisposable
{
    private const int SAVE_VERSION = 3;
    private static readonly TimeSpan LEGACY_REST_LIMIT = TimeSpan.FromMinutes(1);
    internal static readonly string SAVE_DIRECTORY = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LittleSomeone");
    private static readonly string SAVE_PATH = Path.Combine(SAVE_DIRECTORY, "save.json");
    private static readonly string BACKUP_PATH = Path.Combine(SAVE_DIRECTORY, "save.bak.json");
    private static readonly string OLDER_BACKUP_PATH = Path.Combine(SAVE_DIRECTORY, "save.previous.bak.json");
    private static readonly JsonSerializerOptions JSON_OPTIONS = new() { WriteIndented = true, RespectRequiredConstructorParameters = true };
    private readonly FileStream SAVE_LOCK;
    private bool _hasValidPrimary;
    private bool _hasDamagedPrimary;

    internal SaveService()
    {
        Directory.CreateDirectory(SAVE_DIRECTORY);
        SAVE_LOCK = new FileStream(Path.Combine(SAVE_DIRECTORY, "save.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    internal (SaveData? Data, bool FromBackup) Load()
    {
        try
        {
            SaveData? primary = Read(SAVE_PATH);
            if (primary is not null)
            {
                _hasValidPrimary = true;
                return (primary, false);
            }
        }
        catch (JsonException)
        {
            _hasDamagedPrimary = true;
        }

        bool hasDamagedBackup = false;
        foreach (string backupPath in new[] { BACKUP_PATH, OLDER_BACKUP_PATH })
        {
            try
            {
                SaveData? backup = Read(backupPath);
                if (backup is not null)
                {
                    return (backup, true);
                }
            }
            catch (JsonException)
            {
                hasDamagedBackup = true;
            }
        }
        if (_hasDamagedPrimary || hasDamagedBackup || Directory.EnumerateFiles(SAVE_DIRECTORY, "save.damaged-*.json").Any())
        {
            throw new JsonException("기존 저장본을 읽을 수 없고 복구 가능한 백업을 찾지 못했습니다.");
        }
        return (null, false);
    }

    internal void Write(GameState state, DateTimeOffset lastSimulatedAtUtc, DateTimeOffset utcNow)
    {
        string tempPath = Path.Combine(SAVE_DIRECTORY, $"save-{Guid.NewGuid():N}.tmp");
        try
        {
            using (FileStream stream = new(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new SaveData(SAVE_VERSION, utcNow, lastSimulatedAtUtc, state), JSON_OPTIONS);
                stream.Flush(flushToDisk: true);
            }
            if (Read(tempPath) is null)
            {
                throw new IOException("저장 직전 임시 파일을 다시 읽을 수 없습니다.");
            }
            if (_hasValidPrimary)
            {
                if (Read(SAVE_PATH) is null)
                {
                    throw new IOException("기존 저장본이 사라졌습니다. 이전 파일을 확인해 주세요.");
                }
                RotateBackup();
                File.Replace(tempPath, SAVE_PATH, BACKUP_PATH);
            }
            else if (_hasDamagedPrimary)
            {
                string damagedPath = Path.Combine(SAVE_DIRECTORY, $"save.damaged-{Guid.NewGuid():N}.json");
                File.Replace(tempPath, SAVE_PATH, damagedPath);
            }
            else
            {
                File.Move(tempPath, SAVE_PATH);
            }
            _hasValidPrimary = true;
            _hasDamagedPrimary = false;
        }
        finally
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Cleanup must not mask the original write error.
            }
        }
    }

    public void Dispose()
    {
        SAVE_LOCK.Dispose();
    }

    private static void RotateBackup()
    {
        try
        {
            if (Read(BACKUP_PATH) is not null)
            {
                File.Move(BACKUP_PATH, OLDER_BACKUP_PATH, overwrite: true);
            }
        }
        catch (JsonException)
        {
            // Keep the older good backup when the newer backup is damaged.
        }
    }

    private static SaveData? Read(string path)
    {
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using JsonDocument document = JsonDocument.Parse(stream);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(nameof(SaveData.Version), out JsonElement version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int versionNumber))
            {
                throw new JsonException("저장 파일의 형식 버전을 읽을 수 없습니다.");
            }
            SaveData? data = versionNumber switch
            {
                1 or 2 => ReadLegacySave(root, versionNumber),
                SAVE_VERSION => root.Deserialize<SaveData>(JSON_OPTIONS),
                _ => throw new NotSupportedException($"이 버전의 Little Someone에서 저장 형식 {versionNumber}을(를) 열 수 없습니다.")
            };
            if (data is null || !IsValid(data))
            {
                throw new JsonException("저장 파일에서 캐릭터, 위치 또는 행동 상태를 복원할 수 없습니다.");
            }
            return data;
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }

    private static SaveData? ReadLegacySave(JsonElement root, int versionNumber)
    {
        if (JsonNode.Parse(root.GetRawText()) is not JsonObject upgrade || upgrade[nameof(SaveData.State)] is not JsonObject state ||
            state[nameof(GameState.Activity)] is not JsonObject activity || activity[nameof(ActivityState.Stage)] is not JsonValue stageValue ||
            !stageValue.TryGetValue(out int stageNumber) || !Enum.IsDefined((ACTIVITY_STAGE)stageNumber) || state["CushionId"] is not JsonValue cushionIdValue ||
            state["CushionPosition"] is not JsonObject cushionValue || state[nameof(GameState.CharacterPosition)] is not JsonObject characterValue)
        {
            throw new JsonException("이전 저장본의 가구와 활동 상태를 읽을 수 없습니다.");
        }
        ACTIVITY_STAGE stage = (ACTIVITY_STAGE)stageNumber;
        Guid cushionId = cushionIdValue.Deserialize<Guid>(JSON_OPTIONS);
        WorldPoint cushionPosition = cushionValue.Deserialize<WorldPoint>(JSON_OPTIONS);
        if (versionNumber == 1)
        {
            TimeSpan remaining = activity["RemainingRest"]?.Deserialize<TimeSpan>(JSON_OPTIONS) ?? throw new JsonException("이전 휴식의 남은 시간을 읽을 수 없습니다.");
            activity[nameof(ActivityState.Kind)] = stage == ACTIVITY_STAGE.WAITING ? null : JsonValue.Create((int)ACTIVITY_KIND.REST);
            activity[nameof(ActivityState.Destination)] = stage == ACTIVITY_STAGE.MOVING ? cushionValue.DeepClone() : JsonSerializer.SerializeToNode(default(WorldPoint), JSON_OPTIONS);
            activity[nameof(ActivityState.RemainingActivity)] = JsonSerializer.SerializeToNode(remaining > LEGACY_REST_LIMIT ? LEGACY_REST_LIMIT : remaining, JSON_OPTIONS);
            state[nameof(GameState.LastCompletedActivity)] = stage == ACTIVITY_STAGE.WAITING ? JsonValue.Create((int)ACTIVITY_KIND.REST) : null;
        }
        bool wasResting = activity[nameof(ActivityState.Kind)] is JsonValue kindValue && kindValue.TryGetValue(out int kindNumber) && kindNumber == (int)ACTIVITY_KIND.REST;
        activity[nameof(ActivityState.TargetFurnitureId)] = wasResting ? JsonValue.Create(cushionId) : null;
        activity[nameof(ActivityState.Waypoints)] = new JsonArray();
        if (stage == ACTIVITY_STAGE.ACTIVE)
        {
            activity[nameof(ActivityState.Destination)] = characterValue.DeepClone();
        }
        FurnitureState[] furniture = FurnitureState.CreateDefaults(cushionPosition, new WorldPoint(cushionPosition.X - 136, cushionPosition.Y - 24), new WorldPoint(cushionPosition.X - 260, cushionPosition.Y - 50), cushionId);
        state[nameof(GameState.Furniture)] = JsonSerializer.SerializeToNode(furniture, JSON_OPTIONS);
        upgrade[nameof(SaveData.Version)] = SAVE_VERSION;
        return upgrade.Deserialize<SaveData>(JSON_OPTIONS);
    }

    private static bool IsValid(SaveData data)
    {
        if (data.State is not { } state || state.Activity is not { } activity || state.CharacterId == Guid.Empty || !IsValidFurniture(state.Furniture))
        {
            return false;
        }
        if (data.LastSavedAtUtc == default || state.BornAtUtc == default || data.LastSimulatedAtUtc < state.BornAtUtc || state.LastPettedAtUtc > data.LastSimulatedAtUtc)
        {
            return false;
        }
        if (state.ConditionDate == default || !Enum.IsDefined(state.DailyCondition) || !IsScreenPoint(state.CharacterPosition) || activity.TimeInStage < TimeSpan.Zero || activity.TimeInStage > DateTimeOffset.MaxValue - DateTimeOffset.MinValue)
        {
            return false;
        }
        if (state.LastCompletedActivity is { } lastActivity && !Enum.IsDefined(lastActivity))
        {
            return false;
        }
        if (activity.Waypoints is not { Length: <= 2 } || activity.Waypoints.Any(point => !IsScreenPoint(point)) || !IsValidTarget(state, activity))
        {
            return false;
        }
        return activity.Stage switch
        {
            ACTIVITY_STAGE.WAITING => activity.Kind is null && activity.RemainingActivity == TimeSpan.Zero && activity.Waypoints.Length == 0,
            ACTIVITY_STAGE.MOVING => IsValidMovement(activity),
            ACTIVITY_STAGE.ACTIVE => (activity.Kind is ACTIVITY_KIND.REST or ACTIVITY_KIND.PLAY or ACTIVITY_KIND.SLEEP) && activity.RemainingActivity > TimeSpan.Zero && state.CharacterPosition == activity.Destination && activity.Waypoints.Length == 0,
            _ => false
        };
    }

    private static bool IsValidFurniture(FurnitureState[]? furniture)
    {
        if (furniture is null || furniture.Length != Enum.GetValues<FURNITURE_KIND>().Length)
        {
            return false;
        }
        HashSet<Guid> ids = [];
        HashSet<FURNITURE_KIND> kinds = [];
        foreach (FurnitureState item in furniture)
        {
            if (item is null || item.Id == Guid.Empty || !ids.Add(item.Id) || !Enum.IsDefined(item.Kind) || !kinds.Add(item.Kind) || !IsScreenPoint(item.Position) || item.ScalePercent is not (75 or 100 or 125 or 150))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsValidTarget(GameState state, ActivityState activity)
    {
        if (activity.TargetFurnitureId is not { } id)
        {
            return true;
        }
        FurnitureState? item = state.Furniture.FirstOrDefault(item => item.Id == id && item.IsPlaced);
        return (activity.Kind, item?.Kind) switch
        {
            (ACTIVITY_KIND.REST, FURNITURE_KIND.CUSHION) => activity.Destination == item!.Position,
            (ACTIVITY_KIND.SLEEP, FURNITURE_KIND.BED or FURNITURE_KIND.CUSHION) => activity.Destination == item!.Position,
            (ACTIVITY_KIND.PLAY, FURNITURE_KIND.BALL) => true,
            _ => false
        };
    }

    private static bool IsValidMovement(ActivityState activity)
    {
        if (activity.RemainingActivity <= TimeSpan.Zero || activity.TravelDuration <= activity.TimeInStage || !IsScreenPoint(activity.TravelOrigin) || !IsScreenPoint(activity.Destination))
        {
            return false;
        }
        return activity.Kind == ACTIVITY_KIND.WALK ? activity.RemainingActivity == activity.TravelDuration - activity.TimeInStage : activity.TargetFurnitureId.HasValue;
    }

    private static bool IsScreenPoint(WorldPoint position)
    {
        return position.X is >= int.MinValue and <= int.MaxValue && position.Y is >= int.MinValue and <= int.MaxValue;
    }
}
