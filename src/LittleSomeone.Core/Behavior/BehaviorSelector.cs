namespace LittleSomeone.Core;

public readonly record struct BehaviorContext(DAILY_CONDITION Condition, ACTIVITY_KIND? LastActivity, bool CushionAvailable, bool WalkPossible, bool BedAvailable, bool BallAvailable, bool IsNight, bool DrawingAvailable, bool GardenAvailable, int DrawingInterest, int GardenInterest, bool FlowerGoalPending,
    IReadOnlySet<MATERIAL_KIND>? Materials = null, PersonalLife? Life = null, bool Focused = false, Func<LIFE_FACT, bool>? Facts = null, bool EverydayTiming = false);

public sealed record ActivityCandidate(ActivityDefinition Definition, int ConditionBonus, int ContextBonus, int RepeatPenalty, int DurationSeconds, string? ExclusionReason)
{
    public int Score => ExclusionReason is null ? Math.Max(0, Definition.BaseWeight + ConditionBonus + ContextBonus - RepeatPenalty) : 0;
}

public static class BehaviorSelector
{
    public static ActivityCandidate[] Evaluate(IReadOnlyList<ActivityDefinition> definitions, BehaviorContext context, LifeContent? content = null)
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
                var kind when PersonalLife.ToolFor(kind) is { } tool && context.Materials?.Contains(tool) != true => $"{PersonalLife.ItemName(tool)}이(가) 없습니다.",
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
            if (context.Life is { } life)
            {
                Personality native = life.Temperament;
                Personality learned = life.Learned;
                int tendency = definition.Kind switch
                {
                    ACTIVITY_KIND.REST or ACTIVITY_KIND.SLEEP => (native.Regularity * 2 + learned.Regularity * 3 - 250) / 12,
                    ACTIVITY_KIND.PLAY or ACTIVITY_KIND.GAME => (native.Energy * 2 + learned.Energy * 3 - 250) / 12,
                    ACTIVITY_KIND.WALK => (native.Curiosity * 2 + learned.Curiosity * 3 - 250) / 12,
                    _ => (native.Focus * 2 + learned.Focus * 3 - 250) / 12
                };
                contextBonus += tendency;
                RestHabit? habit = definition.Kind == ACTIVITY_KIND.SLEEP ? life.SleepHabit : life.Habit;
                contextBonus += habit is { Days: >= 2 } && habit.Activity == definition.Kind ? 8 : 0;
                contextBonus += life.Proposal?.Activity == definition.Kind ? 25 : 0;
                contextBonus += life.Mood == CHARACTER_MOOD.DROWSY && definition.Kind == ACTIVITY_KIND.SLEEP ? 8 : 0;
                contextBonus += life.Mood == CHARACTER_MOOD.CURIOUS && definition.Kind == ACTIVITY_KIND.WALK ? 6 : 0;
                contextBonus += Math.Min(12, life.Hobbies.Where(entry => entry.Activity == definition.Kind).Sum(entry => Math.Min(4, entry.CompletedCount)) * 3);
            }
            if (context.Focused)
            {
                contextBonus += definition.Kind is ACTIVITY_KIND.REST or ACTIVITY_KIND.READ or ACTIVITY_KIND.SLEEP ? 15 : definition.Kind is ACTIVITY_KIND.PLAY or ACTIVITY_KIND.WALK or ACTIVITY_KIND.MUSIC ? -12 : 0;
            }
            if (content is not null && context.Facts is { } facts)
            {
                foreach (ActivityRule rule in content.ActivityRules.Where(rule => rule.Activity == definition.Kind))
                {
                    if (rule.When.Matches(facts))
                    {
                        contextBonus += rule.Bonus;
                    }
                    else if (rule.Required)
                    {
                        string separator = rule.When.Any ? " 또는 " : " 그리고 ";
                        exclusionReason ??= "필수 조건 · " + string.Join(separator, rule.When.Conditions.Select(condition => $"{condition.Fact}={condition.Expected}"));
                    }
                }
            }
            int repeatPenalty = context.LastActivity == definition.Kind ? Math.Max(0, definition.BaseWeight + bonus + contextBonus) * 3 / 4 : 0;
            int seconds = context.EverydayTiming ? definition.EverydaySeconds ?? definition.DurationSeconds : definition.DurationSeconds;
            candidates[index] = new ActivityCandidate(definition, bonus, contextBonus, repeatPenalty, Math.Min(86400, seconds + durationBonus), exclusionReason);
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
