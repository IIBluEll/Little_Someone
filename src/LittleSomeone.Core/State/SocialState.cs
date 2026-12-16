namespace LittleSomeone.Core;

public enum PREFERRED_COLOR
{
    RED,
    BLUE,
    GREEN,
    YELLOW,
    PURPLE
}

public sealed record PlayerMemory(string? CharacterName, string? PlayerAddress, PREFERRED_COLOR? FavoriteColor);
public sealed record DialogueUse(string LineId, DateTimeOffset ShownAtUtc);

public sealed record SocialState(PlayerMemory Player, DialogueUse[] ShownLines)
{
    public static readonly SocialState EMPTY = new(new PlayerMemory(null, null, null), []);
}

public sealed record DialogueLine(string Id, string Text, bool AsksForColor = false);
public sealed record DiaryEntry(DateOnly Day, string Text);
