namespace LittleSomeone.Core;

public enum MATERIAL_KIND
{
    CRAYON,
    SEED,
    BOOK,
    MUSIC_BOX,
    HANDHELD,
    PAPER
}

public enum ITEM_ORIGIN
{
    DISCOVERED,
    GIFT
}

public enum MEMORY_KIND
{
    DISCOVERY,
    FIRST_GIFT,
    GIFT,
    FIRST_USE,
    DRAWING_COMPLETED,
    FIRST_SPROUT_SEEN,
    FIRST_FLOWER_SEEN,
    DRAWING_OFFERED,
    DRAWING_DEFERRED,
    DRAWING_RECEIVED
}

public sealed record OwnedMaterial(Guid Id, MATERIAL_KIND Kind, ITEM_ORIGIN Origin, DateTimeOffset AcquiredAtUtc, DateTimeOffset? FirstUsedAtUtc, int MeaningfulUses);
public sealed record DrawingProject(Guid Id, Guid ToolId, Guid? FlowerId, TimeSpan Work, DateTimeOffset? CompletedAtUtc, bool IsColorStudy = false,
    DateTimeOffset? OfferedAtUtc = null, DateTimeOffset? DeferredAtUtc = null, DateTimeOffset? ReceivedAtUtc = null, PREFERRED_COLOR? AccentColor = null)
{
    public static readonly TimeSpan REQUIRED_WORK = TimeSpan.FromSeconds(42);
}
public sealed record GardenPlant(Guid Id, Guid SeedId, TimeSpan Care, DateTimeOffset? PlantedAtUtc, DateTimeOffset? SproutCareAtUtc, DateTimeOffset? BloomCareAtUtc, DateTimeOffset? SproutedAtUtc, DateTimeOffset? BloomedAtUtc);
public sealed record ExperienceMemory(Guid Id, MEMORY_KIND Kind, Guid ItemId, Guid? ProjectId, DateTimeOffset OccurredAtUtc, DateTimeOffset? LastRecalledAtUtc, int RecallCount);
public sealed record HobbyPractice(int Interest, int Skill, int MeaningfulSessions, int PracticeDays, DateOnly? LastPracticeDate, int SessionsToday);

public sealed record ExperienceState(OwnedMaterial[] Items, DrawingProject[] Drawings, GardenPlant[] Plants, ExperienceMemory[] Memories, HobbyPractice Drawing, HobbyPractice Gardening, int ExplorationCount, Guid? LastUsedItemId)
{
    public static readonly ExperienceState EMPTY = new([], [], [], [], new(0, 0, 0, 0, null, 0), new(0, 0, 0, 0, null, 0), 0, null);
    public Guid? FirstFlowerGoalId => Memories.FirstOrDefault(memory => memory.Kind == MEMORY_KIND.FIRST_FLOWER_SEEN)?.ProjectId;
}

public sealed record MemoryRecall(ExperienceMemory Memory, OwnedMaterial Item, bool IsCurrentItem);
