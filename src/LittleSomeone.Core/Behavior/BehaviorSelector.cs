namespace LittleSomeone.Core;

public readonly record struct BehaviorContext(DAILY_CONDITION Condition, ACTIVITY_KIND? LastActivity, bool CushionAvailable, bool WalkPossible, bool BedAvailable, bool BallAvailable, bool IsNight, bool DrawingAvailable, bool GardenAvailable, int DrawingInterest, int GardenInterest, bool FlowerGoalPending);

public sealed record ActivityCandidate(ActivityDefinition Definition, int ConditionBonus, int ContextBonus, int RepeatPenalty, int DurationSeconds, string? ExclusionReason)
{
    public int Score => ExclusionReason is null ? Definition.BaseWeight + ConditionBonus + ContextBonus - RepeatPenalty : 0;
}

public static class BehaviorSelector
{
    public static ActivityCandidate[] Evaluate(IReadOnlyList<ActivityDefinition> definitions, BehaviorContext context)
    {
        ActivityCandidate[] candidates = new ActivityCandidate[definitions.Count];
        for (int index = 0; index < definitions.Count; index++)
        {
            ActivityDefinition definition = definitions[index];
            string? exclusionReason = definition.Kind switch
            {
                _ when definition.BaseWeight == 0 => "기본 가중치가 0입니다.",
                ACTIVITY_KIND.WALK when !context.WalkPossible => "가까운 곳에 걸을 공간이 없습니다.",
                ACTIVITY_KIND.DRAW when !context.DrawingAvailable => "그리기에 쓸 크레파스가 없습니다.",
                ACTIVITY_KIND.GARDEN when !context.GardenAvailable => "사용할 화분이나 씨앗이 없습니다.",
                _ => null
            };
            int bonus = (definition.Kind, context.Condition) switch
            {
                (ACTIVITY_KIND.REST, DAILY_CONDITION.DROWSY) => 25,
                (ACTIVITY_KIND.REST, DAILY_CONDITION.RELAXED) => 15,
                (ACTIVITY_KIND.WALK, DAILY_CONDITION.CURIOUS) => 20,
                (ACTIVITY_KIND.PLAY, DAILY_CONDITION.MOTIVATED) => 20,
                (ACTIVITY_KIND.SLEEP, DAILY_CONDITION.DROWSY) => 24,
                (ACTIVITY_KIND.DRAW, DAILY_CONDITION.MOTIVATED) => 10,
                (ACTIVITY_KIND.GARDEN, DAILY_CONDITION.CURIOUS) => 10,
                _ => 0
            };
            int contextBonus = definition.Kind switch
            {
                ACTIVITY_KIND.REST when context.CushionAvailable => 8,
                ACTIVITY_KIND.PLAY when context.BallAvailable => 8,
                ACTIVITY_KIND.SLEEP => (context.BedAvailable ? 8 : 0) + (context.IsNight ? 12 : 0),
                ACTIVITY_KIND.DRAW => context.DrawingInterest + (context.FlowerGoalPending ? 15 : 0),
                ACTIVITY_KIND.GARDEN => context.GardenInterest,
                _ => 0
            };
            int durationBonus = (definition.Kind, context.Condition) switch
            {
                (ACTIVITY_KIND.WALK, DAILY_CONDITION.CURIOUS) => 2,
                (ACTIVITY_KIND.PLAY, DAILY_CONDITION.MOTIVATED) => 2,
                (ACTIVITY_KIND.SLEEP, DAILY_CONDITION.DROWSY) => 15,
                _ => 0
            };
            int repeatPenalty = context.LastActivity == definition.Kind ? (definition.BaseWeight + bonus + contextBonus) * 3 / 4 : 0;
            candidates[index] = new ActivityCandidate(definition, bonus, contextBonus, repeatPenalty, Math.Min(86400, definition.DurationSeconds + durationBonus), exclusionReason);
        }
        return candidates;
    }

    public static ActivityCandidate? Select(ActivityCandidate[] candidates, Random random)
    {
        int total = candidates.Sum(candidate => candidate.Score);
        if (total == 0)
        {
            return null;
        }
        int roll = random.Next(total);
        foreach (ActivityCandidate candidate in candidates)
        {
            roll -= candidate.Score;
            if (roll < 0)
            {
                return candidate;
            }
        }
        return null;
    }
}
