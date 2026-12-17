using LittleSomeone.Core;

namespace LittleSomeone.Desktop;

internal sealed record DesktopPreferences(bool DesktopLayer = false, bool Observe = false, bool Focus = false, bool HideFurniture = false,
    bool HideAll = false, bool AutoHide = true, string[]? DisabledMonitors = null, WorldBounds[]? Restricted = null, FURNITURE_KIND[]? Pinned = null, bool Mute = false, bool EverydayTiming = false, bool DisplayWorkOnDesk = false)
{
    internal bool IsValid()
    {
        return (DisabledMonitors is null || DisabledMonitors.All(name => !string.IsNullOrWhiteSpace(name))) &&
            (Pinned is null || Pinned.All(kind => Enum.IsDefined(kind))) &&
            (Restricted is null || Restricted.Length <= 32 && Restricted.All(area => area.Left is >= int.MinValue and <= int.MaxValue &&
                area.Top is >= int.MinValue and <= int.MaxValue && area.Right is >= int.MinValue and <= int.MaxValue &&
                area.Bottom is >= int.MinValue and <= int.MaxValue && area.Left < area.Right && area.Top < area.Bottom));
    }
}
