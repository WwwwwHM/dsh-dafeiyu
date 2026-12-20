using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StardewValley;
using StardewValley.TerrainFeatures;

namespace Dafeiyu.Stardew.Core;

/// <summary>格子级寻路（A*，四方向，能绕开障碍与水面）。</summary>
internal static class TilePath
{
    private static readonly Point[] Dirs4 =
    {
        new(0, -1), new(1, 0), new(0, 1), new(-1, 0)
    };

    // 寻路时忽略农夫与动物/NPC（它们会动），其余碰撞（建筑、水面、树、石头、家具）都算。
    private const CollisionMask PathMask = CollisionMask.All & ~CollisionMask.Farmers & ~CollisionMask.Characters;

    public static bool IsWalkable(GameLocation loc, Point tile, HashSet<Point>? extraBlocked = null)
    {
        if (!loc.isTileOnMap(tile.X, tile.Y)) return false;
        if (extraBlocked != null && extraBlocked.Contains(tile)) return false;
        try
        {
            return !loc.IsTileBlockedBy(new Vector2(tile.X, tile.Y), PathMask, CollisionMask.All);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>四方向邻居（可按顺序取用）。</summary>
    public static IEnumerable<Point> Neighbors4(Point p)
    {
        foreach (var d in Dirs4)
            yield return new Point(p.X + d.X, p.Y + d.Y);
    }

    public static int DirTo(Point from, Point to)
    {
        if (to.X > from.X) return 1;
        if (to.X < from.X) return 3;
        if (to.Y > from.Y) return 2;
        if (to.Y < from.Y) return 0;
        return -1;
    }

    /// <summary>A* 寻路，返回含起点和终点的格子序列；找不到返回 null。</summary>
    public static List<Point>? FindPath(GameLocation loc, Point start, Point goal, HashSet<Point>? extraBlocked = null, int maxExpand = 4500)
    {
        if (start == goal) return new List<Point> { start };
        if (!loc.isTileOnMap(goal.X, goal.Y)) return null;

        var open = new PriorityQueue<Point, int>();
        var came = new Dictionary<Point, Point>();
        var gScore = new Dictionary<Point, int> { [start] = 0 };
        var closed = new HashSet<Point>();
        open.Enqueue(start, Heuristic(start, goal));
        int expanded = 0;

        while (open.Count > 0)
        {
            var cur = open.Dequeue();
            if (cur == goal)
            {
                var path = new List<Point> { cur };
                while (came.TryGetValue(cur, out var prev))
                {
                    path.Add(prev);
                    cur = prev;
                }
                path.Reverse();
                return path;
            }
            if (!closed.Add(cur)) continue;
            if (++expanded > maxExpand) break;

            int curG = gScore[cur];
            foreach (var nb in Neighbors4(cur))
            {
                if (closed.Contains(nb)) continue;
                bool isGoal = nb == goal;
                if (!isGoal && !IsWalkable(loc, nb, extraBlocked)) continue;
                if (isGoal && !IsWalkable(loc, nb, null))
                {
                    // 目标格本身不可走（比如要点的是障碍物）：不寻路到它。
                    continue;
                }
                if (extraBlocked != null && isGoal && extraBlocked.Contains(nb)) continue;

                // 不允许穿斜角——只走四方向，不需要额外检查。
                int tentative = curG + 1;
                if (!gScore.TryGetValue(nb, out var known) || tentative < known)
                {
                    gScore[nb] = tentative;
                    came[nb] = cur;
                    open.Enqueue(nb, tentative + Heuristic(nb, goal));
                }
            }
        }
        return null;
    }

    private static int Heuristic(Point a, Point b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    /// <summary>从某格出发，找站在哪一格可以「够到」目标格（相邻四格，必要时允许站在目标格上）。</summary>
    public static List<Point> StandCandidates(Point target, Point from, bool allowOnTarget = false, HashSet<Point>? extraBlocked = null, GameLocation? loc = null)
    {
        var list = new List<Point>();
        if (allowOnTarget && IsWalkable(loc ?? Game1.currentLocation, target, extraBlocked)) list.Add(target);
        foreach (var nb in Neighbors4(target))
        {
            if (extraBlocked != null && extraBlocked.Contains(nb)) continue;
            if (loc != null && !IsWalkable(loc, nb, extraBlocked)) continue;
            list.Add(nb);
        }
        // 按离当前位置的曼哈顿距离排序，优先走近的
        list.Sort((a, b) => (Math.Abs(a.X - from.X) + Math.Abs(a.Y - from.Y)).CompareTo(Math.Abs(b.X - from.X) + Math.Abs(b.Y - from.Y)));
        return list;
    }
}

/// <summary>
/// 沿格子路线走：每刻决定按住哪些方向键（虚拟键盘），速度、碰撞、跑/走全部由游戏处理。
/// 始终朝下一格的中心走，到达后再看再下一格；终点会站到格子中央。
/// </summary>
internal sealed class Walker
{
    public enum Result { Walking, Arrived, Lost, Stuck }

    private const int StuckTicks = 40;

    private List<Point> _path = new();
    private int _waypoint; // 正在走向 _path[_waypoint]
    private Vector2 _lastPosition;
    private int _stillTicks;
    private bool _run;

    public Point BlockedTile { get; private set; }
    public Point Goal => _path.Count > 0 ? _path[^1] : default;

    /// <param name="run">是否按住跑步键赶路（速度更快，消耗一样）。</param>
    public void Begin(List<Point> route, Farmer player, bool run = true)
    {
        _path = route;
        _waypoint = route.Count > 1 ? 1 : 0;
        _stillTicks = 0;
        _run = run && VirtualInput.Run != Keys.None;
        _lastPosition = player.Position;
    }

    public void Stop() => VirtualInput.Clear();

    /// <summary>每刻调用一次；repath 用于被挤离路线时从当前格重新寻路。</summary>
    public Result Step(Farmer player, Func<Point, Point, List<Point>?> repath)
    {
        if (_path.Count == 0) return Result.Lost;
        if (!player.CanMove || player.UsingTool)
        {
            VirtualInput.Clear();
            return Result.Walking;
        }
        var tile = player.TilePoint;
        // 已经踩到 Waypoint → 推进到下一格
        while (_waypoint < _path.Count - 1 && tile == _path[_waypoint])
            _waypoint++;

        // 是否还在路线上？不在就从当前格重新寻路。
        bool onRoute = tile == _path[_waypoint] || (_waypoint > 0 && tile == _path[_waypoint - 1]) || _path.IndexOf(tile, _waypoint) >= 0;
        if (!onRoute)
        {
            var again = repath(tile, _path[^1]);
            if (again == null || again.Count == 0)
            {
                VirtualInput.Clear();
                return Result.Lost;
            }
            _path = again;
            _waypoint = again.Count > 1 ? 1 : 0;
        }

        var target = _path[_waypoint];
        var center = new Vector2(target.X * 64 + 32, target.Y * 64 + 32);
        var feet = player.StandingPixel;
        float dx = center.X - feet.X, dy = center.Y - feet.Y;
        float tol = Math.Max(4f, player.getMovementSpeed() * 0.62f);

        bool isLast = _waypoint >= _path.Count - 1;
        var keys = new List<Keys>(3);
        if (_run) keys.Add(VirtualInput.Run);
        if (Math.Abs(dx) > tol) keys.Add(dx > 0 ? VirtualInput.Right : VirtualInput.Left);
        if (Math.Abs(dy) > tol) keys.Add(dy > 0 ? VirtualInput.Down : VirtualInput.Up);

        if (keys.Count == (_run ? 1 : 0))
        {
            if (isLast)
            {
                VirtualInput.Clear();
                return Result.Arrived;
            }
            // 到了中途格中心，立刻朝下一格继续
            _waypoint++;
            _lastPosition = player.Position;
            _stillTicks = 0;
            return Step(player, repath);
        }
        VirtualInput.Set(keys);

        // 卡住检测：按着方向键却没动（被动物/人挡住，或前方临时有障碍）。
        if (Vector2.DistanceSquared(player.Position, _lastPosition) < 0.25f)
        {
            if (++_stillTicks >= StuckTicks)
            {
                _stillTicks = 0;
                BlockedTile = target;
                VirtualInput.Clear();
                return Result.Stuck;
            }
        }
        else
        {
            _stillTicks = 0;
            _lastPosition = player.Position;
        }
        return Result.Walking;
    }
}
