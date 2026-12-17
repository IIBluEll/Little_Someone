namespace LittleSomeone.Core;

public enum CHARACTER_MOOD
{
    CALM,
    PLEASED,
    DROWSY,
    CURIOUS
}

public sealed record Personality(int Sociability, int Energy, int Curiosity, int Regularity, int Focus)
{
    public static Personality FromId(Guid characterId)
    {
        byte[] bytes = characterId.ToByteArray();
        return new Personality(25 + bytes[3] % 51, 25 + bytes[4] % 51, 25 + bytes[5] % 51, 25 + bytes[6] % 51, 25 + bytes[7] % 51);
    }

    public bool IsValid()
    {
        return new[] { Sociability, Energy, Curiosity, Regularity, Focus }.All(value => value is >= 0 and <= 100);
    }
}

public sealed record RestHabit(Guid FurnitureId, ACTIVITY_KIND Activity, DateOnly LastDay, int Days);
public sealed record HobbyResult(Guid ItemId, ACTIVITY_KIND Activity, TimeSpan Work, int CompletedCount, DateTimeOffset? LastCompletedAtUtc);
public sealed record HobbyProposal(ACTIVITY_KIND Activity, DateTimeOffset ExpiresAtUtc);
public sealed record LifeMoment(string Kind, DateOnly Day, Guid? ItemId = null, ACTIVITY_KIND? Activity = null);
public sealed record PersonalLife(Personality Temperament, Personality Learned, PREFERRED_COLOR BodyColor = PREFERRED_COLOR.GREEN, bool RoundEyes = true,
    DateTimeOffset? MetAtUtc = null, CHARACTER_MOOD Mood = CHARACTER_MOOD.CALM, DateTimeOffset? MoodUntilUtc = null, RestHabit? Habit = null, HobbyProposal? Proposal = null)
{
    public HobbyResult[] Hobbies { get; init; } = [];
    public LifeMoment[] Moments { get; init; } = [];
    public DateOnly? LastLearningDay { get; init; }
    public DateOnly? PlayerBirthday { get; init; }
    public RestHabit? SleepHabit { get; init; }

    public static PersonalLife Create(Guid characterId)
    {
        Personality initial = Personality.FromId(characterId);
        return new PersonalLife(initial, initial);
    }

    public static MATERIAL_KIND? ToolFor(ACTIVITY_KIND activity) => activity switch
    {
        ACTIVITY_KIND.READ => MATERIAL_KIND.BOOK,
        ACTIVITY_KIND.MUSIC => MATERIAL_KIND.MUSIC_BOX,
        ACTIVITY_KIND.GAME => MATERIAL_KIND.HANDHELD,
        ACTIVITY_KIND.CRAFT => MATERIAL_KIND.PAPER,
        _ => null
    };

    public static string ActivityName(ACTIVITY_KIND activity) => activity switch
    {
        ACTIVITY_KIND.REST => "휴식", ACTIVITY_KIND.WALK => "산책", ACTIVITY_KIND.PLAY => "혼자 놀기", ACTIVITY_KIND.SLEEP => "낮잠",
        ACTIVITY_KIND.DRAW => "그림", ACTIVITY_KIND.GARDEN => "원예", ACTIVITY_KIND.READ => "독서", ACTIVITY_KIND.MUSIC => "음악",
        ACTIVITY_KIND.GAME => "게임", ACTIVITY_KIND.CRAFT => "만들기", _ => activity.ToString()
    };

    public static string ItemName(MATERIAL_KIND item) => item switch
    {
        MATERIAL_KIND.CRAYON => "크레파스", MATERIAL_KIND.SEED => "씨앗", MATERIAL_KIND.BOOK => "책", MATERIAL_KIND.MUSIC_BOX => "음악 상자",
        MATERIAL_KIND.HANDHELD => "작은 게임기", MATERIAL_KIND.PAPER => "색종이", _ => item.ToString()
    };

    public static TimeSpan WorkRequired(ACTIVITY_KIND activity) => TimeSpan.FromSeconds(activity switch
    {
        ACTIVITY_KIND.READ => 120,
        ACTIVITY_KIND.MUSIC => 90,
        ACTIVITY_KIND.GAME => 60,
        ACTIVITY_KIND.CRAFT => 100,
        _ => 120
    });

    public static string Season(DateOnly date) => date.Month switch
    {
        >= 3 and <= 5 => "봄", >= 6 and <= 8 => "여름", >= 9 and <= 11 => "가을", _ => "겨울"
    };

    public static string MomentName(LifeMoment moment) => moment.Kind switch
    {
        "meeting" => "첫 만남",
        "hundred-days" => "함께한 지 100일",
        "anniversary" => "함께한 기념일",
        "birthday" => "플레이어 생일",
        "new-year" => "새해",
        "winter-holiday" => "크리스마스",
        "hobby" => moment.Activity switch
        {
            ACTIVITY_KIND.READ => "책을 끝까지 읽고 책갈피를 남김",
            ACTIVITY_KIND.MUSIC => "연습한 멜로디를 남김",
            ACTIVITY_KIND.GAME => "작은 게임의 도전을 마침",
            _ => "종이 장식을 완성함"
        },
        _ => moment.Kind
    };

    internal PersonalLife Note(LifeMoment moment)
    {
        return Moments.Contains(moment) ? this : this with { Moments = [.. Moments, moment] };
    }

    internal PersonalLife RecordActivity(ACTIVITY_KIND kind, Guid? furnitureId, DateOnly day)
    {
        bool sleeping = kind == ACTIVITY_KIND.SLEEP;
        RestHabit? habit = sleeping ? SleepHabit : Habit;
        if (furnitureId is { } target && kind is (ACTIVITY_KIND.REST or ACTIVITY_KIND.SLEEP))
        {
            if (habit is null || habit.LastDay < day)
            {
                habit = new RestHabit(target, kind, day, habit?.FurnitureId == target ? Math.Min(100, habit.Days + 1) : 1);
            }
        }
        PersonalLife updated = sleeping ? this with { SleepHabit = habit } : this with { Habit = habit };
        if (LastLearningDay >= day)
        {
            return updated;
        }
        Personality learned = kind switch
        {
            ACTIVITY_KIND.REST or ACTIVITY_KIND.SLEEP => Learned with { Regularity = Math.Min(100, Learned.Regularity + 1) },
            ACTIVITY_KIND.PLAY or ACTIVITY_KIND.GAME => Learned with { Energy = Math.Min(100, Learned.Energy + 1) },
            ACTIVITY_KIND.WALK => Learned with { Curiosity = Math.Min(100, Learned.Curiosity + 1) },
            _ => Learned with { Focus = Math.Min(100, Learned.Focus + 1) }
        };
        return updated with { Learned = learned, LastLearningDay = day };
    }
}
