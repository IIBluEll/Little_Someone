using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using LittleSomeone.Core;

namespace LittleSomeone.Desktop;

internal sealed record SaveData(int Version, DateTimeOffset LastSavedAtUtc, DateTimeOffset LastSimulatedAtUtc, GameState State, DesktopPreferences? Preferences = null);

internal sealed class SaveService : IDisposable
{
    private const int SAVE_VERSION = 6;
    private static readonly TimeSpan LEGACY_REST_LIMIT = TimeSpan.FromMinutes(1);
    internal static readonly string SAVE_DIRECTORY = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LittleSomeone");
    private static readonly JsonSerializerOptions JSON_OPTIONS = new() { WriteIndented = true, RespectRequiredConstructorParameters = true };
    private readonly string DIRECTORY_PATH;
    private readonly string SAVE_PATH;
    private readonly string BACKUP_PATH;
    private readonly string OLDER_BACKUP_PATH;
    private readonly FileStream SAVE_LOCK;
    private bool _hasValidPrimary;
    private bool _hasDamagedPrimary;

    internal SaveService(string? directory = null)
    {
        DIRECTORY_PATH = directory ?? SAVE_DIRECTORY;
        SAVE_PATH = Path.Combine(DIRECTORY_PATH, "save.json");
        BACKUP_PATH = Path.Combine(DIRECTORY_PATH, "save.bak.json");
        OLDER_BACKUP_PATH = Path.Combine(DIRECTORY_PATH, "save.previous.bak.json");
        Directory.CreateDirectory(DIRECTORY_PATH);
        SAVE_LOCK = new FileStream(Path.Combine(DIRECTORY_PATH, "save.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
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
        if (_hasDamagedPrimary || hasDamagedBackup || Directory.EnumerateFiles(DIRECTORY_PATH, "save.damaged-*.json").Any())
        {
            throw new JsonException("기존 저장본을 읽을 수 없고 복구 가능한 백업을 찾지 못했습니다.");
        }
        return (null, false);
    }

    internal void Write(GameState state, DateTimeOffset lastSimulatedAtUtc, DateTimeOffset utcNow, DesktopPreferences? preferences = null)
    {
        string tempPath = Path.Combine(DIRECTORY_PATH, $"save-{Guid.NewGuid():N}.tmp");
        try
        {
            using (FileStream stream = new(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new SaveData(SAVE_VERSION, utcNow, lastSimulatedAtUtc, state, preferences), JSON_OPTIONS);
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
                string damagedPath = Path.Combine(DIRECTORY_PATH, $"save.damaged-{Guid.NewGuid():N}.json");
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

    internal SaveData Import(string path)
    {
        return Read(path) ?? throw new FileNotFoundException("가져올 저장본을 찾을 수 없습니다.", path);
    }

    internal void Export(string path, GameState state, DateTimeOffset simulatedAtUtc, DateTimeOffset utcNow, DesktopPreferences preferences)
    {
        string directory = Path.GetFullPath(DIRECTORY_PATH);
        string destination = Path.GetFullPath(path);
        string relative = Path.GetRelativePath(directory, destination);
        if (relative == "." || (!Path.IsPathRooted(relative) && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) && relative != ".."))
        {
            throw new IOException("내보내는 파일은 게임 저장 폴더 밖에 두어 주세요.");
        }
        string tempPath = destination + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (FileStream output = new(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(output, new SaveData(SAVE_VERSION, utcNow, simulatedAtUtc, state, preferences), JSON_OPTIONS);
                output.Flush(flushToDisk: true);
            }
            _ = Import(tempPath);
            File.Move(tempPath, destination, overwrite: true);
        }
        finally
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Preserve the export error if cleanup fails.
            }
        }
    }

    public void Dispose()
    {
        SAVE_LOCK.Dispose();
    }

    private void RotateBackup()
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
                1 or 2 or 3 or 4 or 5 => ReadLegacySave(root, versionNumber),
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
        if (JsonNode.Parse(root.GetRawText()) is not JsonObject upgrade || upgrade[nameof(SaveData.State)] is not JsonObject state)
        {
            throw new JsonException("이전 저장본에서 캐릭터를 읽을 수 없습니다.");
        }
        if (versionNumber == 3)
        {
            FurnitureState[]? existing = state[nameof(GameState.Furniture)]?.Deserialize<FurnitureState[]>(JSON_OPTIONS);
            FurnitureState? cushion = existing?.FirstOrDefault(item => item is not null && item.Kind == FURNITURE_KIND.CUSHION);
            if (existing is not { Length: 3 } || cushion is null)
            {
                throw new JsonException("이전 저장본에서 가구 배치를 읽을 수 없습니다.");
            }
            FurnitureState[] layout = [.. existing, .. FurnitureState.CreateHobbyFurniture(cushion.Position)];
            state[nameof(GameState.Furniture)] = JsonSerializer.SerializeToNode(layout, JSON_OPTIONS);
        }
        else if (versionNumber < 3)
        {
            MigrateFirstFurniture(state, versionNumber);
        }
        if (versionNumber < 4)
        {
            state[nameof(GameState.Experience)] = JsonSerializer.SerializeToNode(ExperienceState.EMPTY, JSON_OPTIONS);
        }
        if (versionNumber < 5)
        {
            state[nameof(GameState.Social)] = JsonSerializer.SerializeToNode(SocialState.EMPTY, JSON_OPTIONS);
        }
        upgrade[nameof(SaveData.Version)] = SAVE_VERSION;
        return upgrade.Deserialize<SaveData>(JSON_OPTIONS);
    }

    private static void MigrateFirstFurniture(JsonObject state, int versionNumber)
    {
        if (state[nameof(GameState.Activity)] is not JsonObject activity || activity[nameof(ActivityState.Stage)] is not JsonValue stageValue ||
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
        if (activity.Waypoints is not { Length: <= 2 } || activity.Waypoints.Any(point => !IsScreenPoint(point)) || !IsValidTarget(state, activity) || !IsValidExperience(state.Experience, activity) || !IsValidSocial(state.Social, data.LastSimulatedAtUtc))
        {
            return false;
        }
        if (data.Preferences is { } settings && !settings.IsValid() || state.Life is { } life && !IsValidLife(life, state))
        {
            return false;
        }
        return activity.Stage switch
        {
            ACTIVITY_STAGE.WAITING => activity.Kind is null && activity.RemainingActivity == TimeSpan.Zero && activity.Waypoints.Length == 0,
            ACTIVITY_STAGE.MOVING => IsValidMovement(activity),
            ACTIVITY_STAGE.ACTIVE => activity.Kind is { } kind && Enum.IsDefined(kind) && kind != ACTIVITY_KIND.WALK && activity.RemainingActivity > TimeSpan.Zero && state.CharacterPosition == activity.Destination && activity.Waypoints.Length == 0,
            _ => false
        };
    }

    private static bool IsValidLife(PersonalLife life, GameState state)
    {
        return life.Temperament is { } temperament && temperament.IsValid() && life.Learned is { } learned && learned.IsValid() &&
            Enum.IsDefined(life.BodyColor) && Enum.IsDefined(life.Mood) && (life.MetAtUtc is null || life.MetAtUtc >= state.BornAtUtc) &&
            IsValidHabit(life.Habit, ACTIVITY_KIND.REST, state) && IsValidHabit(life.SleepHabit, ACTIVITY_KIND.SLEEP, state) &&
            (life.Proposal is null || Enum.IsDefined(life.Proposal.Activity)) && life.Hobbies is not null && life.Moments is not null &&
            life.Moments.All(moment => moment is not null && !string.IsNullOrWhiteSpace(moment.Kind) && moment.Day != default &&
                (moment.ItemId is null || state.Experience.Items.Any(owned => owned.Id == moment.ItemId))) &&
            life.Hobbies.All(item => item is not null && item.CompletedCount >= 0 && item.Work >= TimeSpan.Zero && item.Work < PersonalLife.WorkRequired(item.Activity) &&
                PersonalLife.ToolFor(item.Activity) is { } tool && state.Experience.Items.Any(owned => owned.Id == item.ItemId && owned.Kind == tool)) &&
            life.Hobbies.Select(item => item.ItemId).Distinct().Count() == life.Hobbies.Length;
    }

    private static bool IsValidHabit(RestHabit? habit, ACTIVITY_KIND kind, GameState state)
    {
        return habit is null || (habit.Activity == kind && habit.Days is >= 1 and <= 100 && state.Furniture.Any(item => item.Id == habit.FurnitureId));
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
        if (activity.Perching && (activity.Kind != ACTIVITY_KIND.REST || activity.TargetFurnitureId.HasValue))
        {
            return false;
        }
        if (activity.TargetFurnitureId is not { } id)
        {
            return activity.Kind != ACTIVITY_KIND.GARDEN;
        }
        FurnitureState? item = state.Furniture.FirstOrDefault(item => item.Id == id && item.IsPlaced);
        return (activity.Kind, item?.Kind) switch
        {
            (ACTIVITY_KIND.REST or ACTIVITY_KIND.READ or ACTIVITY_KIND.MUSIC or ACTIVITY_KIND.GAME, FURNITURE_KIND.CUSHION) => true,
            (ACTIVITY_KIND.SLEEP, FURNITURE_KIND.BED or FURNITURE_KIND.CUSHION) => true,
            (ACTIVITY_KIND.PLAY, FURNITURE_KIND.BALL) => true,
            (ACTIVITY_KIND.DRAW or ACTIVITY_KIND.CRAFT, FURNITURE_KIND.DRAWING_DESK) => true,
            (ACTIVITY_KIND.GARDEN, FURNITURE_KIND.PLANTER) => true,
            _ => false
        };
    }

    private static bool IsValidExperience(ExperienceState experience, ActivityState activity)
    {
        if (experience is null || experience.Items is null || experience.Drawings is null || experience.Plants is null || experience.Memories is null || experience.Drawing is null || experience.Gardening is null || experience.ExplorationCount is < 0 or > 3 || activity.HobbyWork < TimeSpan.Zero)
        {
            return false;
        }
        Dictionary<Guid, OwnedMaterial> items = [];
        foreach (OwnedMaterial item in experience.Items)
        {
            if (item is null || item.Id == Guid.Empty || !Enum.IsDefined(item.Kind) || !Enum.IsDefined(item.Origin) || item.MeaningfulUses < 0 || !items.TryAdd(item.Id, item))
            {
                return false;
            }
        }
        if (experience.LastUsedItemId is { } lastItem && !items.ContainsKey(lastItem))
        {
            return false;
        }
        Dictionary<Guid, GardenPlant> plants = [];
        HashSet<Guid> seeds = [];
        foreach (GardenPlant plant in experience.Plants)
        {
            if (plant is null || plant.Id == Guid.Empty || plant.Care < TimeSpan.Zero || !plants.TryAdd(plant.Id, plant) || !seeds.Add(plant.SeedId) || !items.TryGetValue(plant.SeedId, out OwnedMaterial? seed) || seed.Kind != MATERIAL_KIND.SEED)
            {
                return false;
            }
        }
        Dictionary<Guid, DrawingProject> drawings = [];
        foreach (DrawingProject drawing in experience.Drawings)
        {
            if (drawing is null || drawing.Id == Guid.Empty || drawing.Work < TimeSpan.Zero || drawing.Work > DrawingProject.REQUIRED_WORK || !drawings.TryAdd(drawing.Id, drawing) || !items.TryGetValue(drawing.ToolId, out OwnedMaterial? tool) || tool.Kind != MATERIAL_KIND.CRAYON || (drawing.FlowerId is { } flower && (!plants.TryGetValue(flower, out GardenPlant? source) || source.BloomedAtUtc is null)) || !IsValidDrawingInteraction(drawing))
            {
                return false;
            }
        }
        HashSet<Guid> memories = [];
        HashSet<MEMORY_KIND> firstMoments = [];
        foreach (ExperienceMemory memory in experience.Memories)
        {
            if (memory is null || memory.Id == Guid.Empty || !memories.Add(memory.Id) || !items.TryGetValue(memory.ItemId, out OwnedMaterial? item) || memory.RecallCount < 0 || !IsMemoryLinked(memory, item, drawings, plants))
            {
                return false;
            }
            if ((memory.Kind is MEMORY_KIND.FIRST_GIFT or MEMORY_KIND.FIRST_SPROUT_SEEN or MEMORY_KIND.FIRST_FLOWER_SEEN) && !firstMoments.Add(memory.Kind))
            {
                return false;
            }
        }
        return activity.Kind switch
        {
            ACTIVITY_KIND.DRAW => activity.ProjectId is { } drawing && drawings.ContainsKey(drawing),
            ACTIVITY_KIND.GARDEN => activity.ProjectId is { } plant && plants.ContainsKey(plant),
            var kind when kind is { } hobby && PersonalLife.ToolFor(hobby) is { } tool => activity.ProjectId is { } material && items.TryGetValue(material, out OwnedMaterial? owned) && owned.Kind == tool && activity.HobbyWork == TimeSpan.Zero,
            _ => activity.ProjectId is null && activity.HobbyWork == TimeSpan.Zero
        };
    }

    private static bool IsMemoryLinked(ExperienceMemory memory, OwnedMaterial item, Dictionary<Guid, DrawingProject> drawings, Dictionary<Guid, GardenPlant> plants)
    {
        DrawingProject? drawing = null;
        GardenPlant? plant = null;
        if (memory.ProjectId is { } id)
        {
            drawings.TryGetValue(id, out drawing);
            plants.TryGetValue(id, out plant);
        }
        return memory.Kind switch
        {
            MEMORY_KIND.DISCOVERY => item.Origin == ITEM_ORIGIN.DISCOVERED && memory.ProjectId is null,
            MEMORY_KIND.FIRST_GIFT or MEMORY_KIND.GIFT => item.Origin == ITEM_ORIGIN.GIFT && memory.ProjectId is null,
            MEMORY_KIND.FIRST_USE => item.FirstUsedAtUtc.HasValue && (drawing?.ToolId == item.Id || plant?.SeedId == item.Id),
            MEMORY_KIND.DRAWING_COMPLETED => drawing is { CompletedAtUtc: { } completed } && drawing.ToolId == item.Id && completed <= memory.OccurredAtUtc,
            MEMORY_KIND.FIRST_SPROUT_SEEN => plant is { SproutedAtUtc: { } sprouted } && plant.SeedId == item.Id && sprouted <= memory.OccurredAtUtc,
            MEMORY_KIND.FIRST_FLOWER_SEEN => plant is { BloomedAtUtc: { } bloomed } && plant.SeedId == item.Id && bloomed <= memory.OccurredAtUtc,
            MEMORY_KIND.DRAWING_OFFERED => drawing is not null && drawing.ToolId == item.Id && drawing.OfferedAtUtc == memory.OccurredAtUtc,
            MEMORY_KIND.DRAWING_DEFERRED => drawing is { OfferedAtUtc: { } offered } && drawing.ToolId == item.Id && offered <= memory.OccurredAtUtc && (drawing.ReceivedAtUtc is null || memory.OccurredAtUtc <= drawing.ReceivedAtUtc),
            MEMORY_KIND.DRAWING_RECEIVED => drawing is not null && drawing.ToolId == item.Id && drawing.ReceivedAtUtc == memory.OccurredAtUtc,
            _ => false
        };
    }

    private static bool IsValidDrawingInteraction(DrawingProject drawing)
    {
        if (drawing.AccentColor is { } color && (!Enum.IsDefined(color) || drawing.FlowerId is null || drawing.CompletedAtUtc is null))
        {
            return false;
        }
        if (drawing.OfferedAtUtc is not { } offered)
        {
            return drawing.DeferredAtUtc is null && drawing.ReceivedAtUtc is null;
        }
        return drawing.FlowerId.HasValue && drawing.CompletedAtUtc is { } completed && completed <= offered &&
            (drawing.DeferredAtUtc is null || (drawing.ReceivedAtUtc is null && offered <= drawing.DeferredAtUtc)) && (drawing.ReceivedAtUtc is null || offered <= drawing.ReceivedAtUtc);
    }

    private static bool IsValidSocial(SocialState social, DateTimeOffset lastSimulatedAtUtc)
    {
        if (social is null || social.Player is null || social.ShownLines is null || (social.Player.FavoriteColor is { } color && !Enum.IsDefined(color)))
        {
            return false;
        }
        HashSet<string> lines = new(StringComparer.Ordinal);
        return IsValidName(social.Player.CharacterName) && IsValidName(social.Player.PlayerAddress) && social.ShownLines.All(use => use is not null && !string.IsNullOrWhiteSpace(use.LineId) && lines.Add(use.LineId) && use.ShownAtUtc <= lastSimulatedAtUtc);
    }

    private static bool IsValidName(string? name)
    {
        return name is null || (name.Length is > 0 and <= 24 && name == name.Trim() && !name.Any(char.IsControl));
    }

    private static bool IsValidMovement(ActivityState activity)
    {
        if (activity.RemainingActivity <= TimeSpan.Zero || activity.TravelDuration <= activity.TimeInStage || !IsScreenPoint(activity.TravelOrigin) || !IsScreenPoint(activity.Destination))
        {
            return false;
        }
        return activity.Kind == ACTIVITY_KIND.WALK ? activity.RemainingActivity == activity.TravelDuration - activity.TimeInStage : activity.TargetFurnitureId.HasValue || activity.Perching;
    }

    private static bool IsScreenPoint(WorldPoint position)
    {
        return position.X is >= int.MinValue and <= int.MaxValue && position.Y is >= int.MinValue and <= int.MaxValue;
    }
}
