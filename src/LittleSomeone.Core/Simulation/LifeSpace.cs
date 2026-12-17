namespace LittleSomeone.Core;

public readonly record struct LifeSpace(WorldBounds Area, WorldBounds? BedArea, WorldBounds[]? Regions = null, WorldBounds[]? Blocked = null, WorldPoint? Perch = null)
{
    public bool Allows(WorldPoint point)
    {
        return Area.Contains(point) && (Regions is null || Regions.Any(region => region.Contains(point))) && (Blocked is null || !Blocked.Any(region => region.Contains(point)));
    }

    public WorldPoint? FindAllowedPoint(WorldPoint point)
    {
        if (Allows(point))
        {
            return point;
        }
        List<WorldPoint> candidates = [];
        foreach (WorldBounds bounds in Regions ?? [Area])
        {
            candidates.Add(bounds.Clamp(point));
            double[] xPositions = [point.X, bounds.Left, bounds.Right, .. (Blocked ?? []).SelectMany(obstacle => new[] { obstacle.Left - 1, obstacle.Right + 1 })];
            double[] yPositions = [point.Y, bounds.Top, bounds.Bottom, .. (Blocked ?? []).SelectMany(obstacle => new[] { obstacle.Top - 1, obstacle.Bottom + 1 })];
            foreach (double x in xPositions)
            {
                foreach (double y in yPositions)
                {
                    candidates.Add(bounds.Clamp(new WorldPoint(x, y)));
                }
            }
        }
        return candidates.Where(Allows).OrderBy(point.DistanceTo).Select(candidate => (WorldPoint?)candidate).FirstOrDefault();
    }

    public WorldPoint[]? FindWaypoints(WorldPoint start, WorldPoint goal, bool usingBed)
    {
        if (!Allows(goal))
        {
            return null;
        }
        if (usingBed || BedArea is not { } obstacle)
        {
            return SegmentAllowed(start, goal) ? [] : null;
        }
        if (obstacle.Contains(goal))
        {
            return null;
        }
        if (obstacle.Contains(start) || !Crosses(start, goal, obstacle))
        {
            return SegmentAllowed(start, goal) ? [] : null;
        }

        WorldPoint[] corners =
        [
            new(obstacle.Left - 2, obstacle.Top - 2), new(obstacle.Right + 2, obstacle.Top - 2),
            new(obstacle.Right + 2, obstacle.Bottom + 2), new(obstacle.Left - 2, obstacle.Bottom + 2)
        ];
        WorldPoint[]? shortest = null;
        double best = double.PositiveInfinity;
        foreach (WorldPoint first in corners)
        {
            if (!Allows(first) || !SegmentAllowed(start, first) || Crosses(start, first, obstacle))
            {
                continue;
            }
            foreach (WorldPoint last in corners)
            {
                if (!Allows(last) || !SegmentAllowed(first, last) || !SegmentAllowed(last, goal) || Crosses(first, last, obstacle) || Crosses(last, goal, obstacle))
                {
                    continue;
                }
                double distance = start.DistanceTo(first) + first.DistanceTo(last) + last.DistanceTo(goal);
                if (distance < best)
                {
                    best = distance;
                    shortest = first == last ? [first] : [first, last];
                }
            }
        }
        return shortest;
    }

    private bool SegmentAllowed(WorldPoint start, WorldPoint end)
    {
        if (Blocked is not null && Blocked.Any(bounds => Crosses(start, end, bounds)))
        {
            return false;
        }
        if (Regions is null)
        {
            return true;
        }
        List<(double Entry, double Exit)> intervals = [];
        foreach (WorldBounds region in Regions)
        {
            double entry = 0;
            double exit = 1;
            if (ClipAxis(start.X, end.X, region.Left, region.Right, ref entry, ref exit) && ClipAxis(start.Y, end.Y, region.Top, region.Bottom, ref entry, ref exit))
            {
                intervals.Add((entry, exit));
            }
        }
        double reachable = 0;
        foreach ((double entry, double exit) in intervals.OrderBy(interval => interval.Entry))
        {
            if (entry > reachable)
            {
                break;
            }
            reachable = Math.Max(reachable, exit);
        }
        return reachable >= 1;
    }

    internal static double RouteDistance(WorldPoint start, WorldPoint goal, WorldPoint[] waypoints)
    {
        double distance = 0;
        foreach (WorldPoint waypoint in waypoints)
        {
            distance += start.DistanceTo(waypoint);
            start = waypoint;
        }
        return distance + start.DistanceTo(goal);
    }

    internal static WorldPoint PositionOnRoute(WorldPoint start, WorldPoint goal, WorldPoint[] waypoints, double fraction)
    {
        double distance = RouteDistance(start, goal, waypoints) * fraction;
        for (int index = 0; index <= waypoints.Length; index++)
        {
            WorldPoint next = index < waypoints.Length ? waypoints[index] : goal;
            double length = start.DistanceTo(next);
            if (length > 0 && distance < length)
            {
                double progress = distance / length;
                return new WorldPoint(start.X + (next.X - start.X) * progress, start.Y + (next.Y - start.Y) * progress);
            }
            distance -= length;
            start = next;
        }
        return goal;
    }

    private static bool Crosses(WorldPoint start, WorldPoint end, WorldBounds obstacle)
    {
        double entry = 0;
        double exit = 1;
        return ClipAxis(start.X, end.X, obstacle.Left, obstacle.Right, ref entry, ref exit) && ClipAxis(start.Y, end.Y, obstacle.Top, obstacle.Bottom, ref entry, ref exit);
    }

    private static bool ClipAxis(double start, double end, double min, double max, ref double entry, ref double exit)
    {
        double delta = end - start;
        if (delta == 0)
        {
            return start >= min && start <= max;
        }
        double near = (min - start) / delta;
        double far = (max - start) / delta;
        entry = Math.Max(entry, Math.Min(near, far));
        exit = Math.Min(exit, Math.Max(near, far));
        return entry <= exit;
    }
}
