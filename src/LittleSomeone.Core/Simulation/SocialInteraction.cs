namespace LittleSomeone.Core;

internal static class SocialInteraction
{
    internal const int NAME_LIMIT = 24;
    private static readonly TimeSpan REPEAT_INTERVAL = TimeSpan.FromMinutes(2);

    internal static DrawingProject? FindFlowerDrawing(ExperienceState experience)
    {
        return experience.Drawings.FirstOrDefault(project => project.FlowerId.HasValue && project.CompletedAtUtc.HasValue);
    }

    internal static ExperienceState Offer(ExperienceState experience, Guid projectId, bool reopen, DateTimeOffset utcNow)
    {
        DrawingProject? drawing = FindFlowerDrawing(experience);
        if (drawing is null || drawing.Id != projectId || drawing.ReceivedAtUtc.HasValue || (drawing.DeferredAtUtc.HasValue && !reopen))
        {
            return experience;
        }
        if (drawing.OfferedAtUtc.HasValue)
        {
            return drawing.DeferredAtUtc.HasValue ? ReplaceDrawing(experience, drawing with { DeferredAtUtc = null }) : experience;
        }
        return RecordDrawingEvent(experience, drawing with { OfferedAtUtc = utcNow }, MEMORY_KIND.DRAWING_OFFERED, utcNow);
    }

    internal static ExperienceState Respond(ExperienceState experience, Guid projectId, bool accept, DateTimeOffset utcNow)
    {
        DrawingProject? drawing = FindFlowerDrawing(experience);
        if (drawing is not { OfferedAtUtc: not null, DeferredAtUtc: null, ReceivedAtUtc: null } || drawing.Id != projectId)
        {
            return experience;
        }
        return accept
            ? RecordDrawingEvent(experience, drawing with { ReceivedAtUtc = utcNow }, MEMORY_KIND.DRAWING_RECEIVED, utcNow)
            : RecordDrawingEvent(experience, drawing with { DeferredAtUtc = utcNow }, MEMORY_KIND.DRAWING_DEFERRED, utcNow);
    }

    internal static (SocialState State, DialogueLine? Line) Talk(GameState state, Guid? currentItemId, DateTimeOffset utcNow)
    {
        ExperienceMemory? firstGift = state.Experience.Memories.FirstOrDefault(memory => memory.Kind == MEMORY_KIND.FIRST_GIFT);
        OwnedMaterial? current = state.Experience.Items.FirstOrDefault(item => item.Id == currentItemId);
        List<DialogueLine> candidates = [];
        if (current is { Kind: MATERIAL_KIND.CRAYON, Origin: ITEM_ORIGIN.GIFT } && firstGift?.ItemId == current.Id)
        {
            candidates.Add(new DialogueLine("first-crayon", "네가 처음 준 크레파스로 그리고 있어."));
        }
        if (state.Social.Player.FavoriteColor is null)
        {
            candidates.Add(new DialogueLine("ask-color", "넌 어떤 색을 좋아해?", true));
        }
        if (FindFlowerDrawing(state.Experience) is { OfferedAtUtc: not null, DeferredAtUtc: null, ReceivedAtUtc: null })
        {
            candidates.Add(new DialogueLine("offer-flower", "처음 본 꽃을 그렸어. 이 그림, 너한테 주고 싶어."));
        }
        if (state.Activity is { Kind: ACTIVITY_KIND.GARDEN, Stage: ACTIVITY_STAGE.ACTIVE })
        {
            candidates.Add(new DialogueLine("garden", "화분을 살펴보고 있었어. 조금씩 달라지는 게 재미있어."));
        }
        string greeting = state.Social.Player.PlayerAddress is { } address ? $"{address}, 안녕!" : "안녕! 잠깐 이야기할까?";
        candidates.Add(new DialogueLine("greeting", greeting));
        DialogueLine? line = candidates.FirstOrDefault(candidate => !state.Social.ShownLines.Any(use => use.LineId == candidate.Id && utcNow - use.ShownAtUtc < REPEAT_INTERVAL));
        if (line is null)
        {
            return (state.Social, null);
        }
        DialogueUse[] history = [.. state.Social.ShownLines.Where(use => use.LineId != line.Id), new(line.Id, utcNow)];
        return (state.Social with { ShownLines = history }, line);
    }

    internal static string? NormalizeName(string? name)
    {
        string? trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }
        if (trimmed.Length > NAME_LIMIT || trimmed.Any(char.IsControl))
        {
            throw new ArgumentException($"이름과 호칭은 한 줄에 {NAME_LIMIT}자까지 입력할 수 있습니다.");
        }
        return trimmed;
    }

    internal static DiaryEntry[] GetDiary(ExperienceState experience, Func<DateTimeOffset, DateOnly> getLocalDate)
    {
        return experience.Memories.OrderBy(memory => memory.OccurredAtUtc)
            .Select(memory => (Day: getLocalDate(memory.OccurredAtUtc), Line: DiaryLine(experience, memory)))
            .Where(entry => entry.Line is not null)
            .GroupBy(entry => entry.Day)
            .OrderByDescending(group => group.Key)
            .Select(group => new DiaryEntry(group.Key, string.Join(" ", group.Select(entry => entry.Line).Distinct())))
            .ToArray();
    }

    private static string? DiaryLine(ExperienceState experience, ExperienceMemory memory)
    {
        return memory.Kind switch
        {
            MEMORY_KIND.FIRST_GIFT => "처음으로 선물을 받았어.",
            MEMORY_KIND.FIRST_SPROUT_SEEN => "화분에서 처음으로 싹을 봤어.",
            MEMORY_KIND.FIRST_FLOWER_SEEN => "기다리던 꽃을 처음 봤어. 그림으로 남기고 싶어.",
            MEMORY_KIND.DRAWING_COMPLETED when experience.Drawings.Any(drawing => drawing.Id == memory.ProjectId && drawing.FlowerId.HasValue) => "처음 본 꽃을 그린 그림을 마쳤어.",
            MEMORY_KIND.DRAWING_COMPLETED => "그림을 한 장 완성했어.",
            MEMORY_KIND.DRAWING_RECEIVED => "완성한 꽃 그림을 건넸어.",
            _ => null
        };
    }

    private static ExperienceState RecordDrawingEvent(ExperienceState experience, DrawingProject drawing, MEMORY_KIND kind, DateTimeOffset utcNow)
    {
        ExperienceState updated = ReplaceDrawing(experience, drawing);
        return updated with { Memories = [.. updated.Memories, new ExperienceMemory(Guid.NewGuid(), kind, drawing.ToolId, drawing.Id, utcNow, null, 0)] };
    }

    private static ExperienceState ReplaceDrawing(ExperienceState experience, DrawingProject drawing)
    {
        return experience with { Drawings = experience.Drawings.Select(project => project.Id == drawing.Id ? drawing : project).ToArray() };
    }
}
