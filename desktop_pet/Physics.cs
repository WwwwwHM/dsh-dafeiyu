using System.Drawing;

namespace Dafeiyu.Pet;

// 从 dsh-pet 的 shared/physics/* 移植的拖拽抛掷手感（常量与公式一一对应）。

internal readonly record struct DragSample(double T, double X, double Y);

internal enum ContactEdge { Left, Right, Ceiling, Floor }

internal readonly record struct ThrowHit(ContactEdge Edge, double Speed);

internal readonly record struct ThrowBounds(double MinX, double MinY, double MaxX, double MaxY);

internal struct ThrowState
{
    public double X, Y, Vx, Vy;
    public ThrowState(double x, double y, double vx, double vy) { X = x; Y = y; Vx = vx; Vy = vy; }
}

internal sealed class ThrowResult
{
    public double X, Y, Vx, Vy;
    public bool Bounced;
    public bool AtRest;
    public ThrowHit? Hit;
    public List<ContactEdge> Contacts = new();
}

internal static class Phys
{
    // 弹簧跟手
    public const double SpringK = 200;
    public const double SpringC = 30;
    public const double TrailKeepMs = 200;
    public const double ReleaseWindowMs = 150;
    public const double ReleaseStaleMs = 150;
    public const double MinSpanMs = 20;
    public const double SegMinDtMs = 8;
    public const double DeadZoneSpeed = 500;
    public const double MaxThrowSpeed = 3600;
    public const double PeakWeight = 0.5;
    public const double AccelRef = 8000;
    public const double AccelGainMax = 0.6;
    public const double ThrowSpeedAnchor = 1200;
    public const double SlingshotRefRatio = 0.6;

    // 抛掷物理
    public const double Gravity = 1400;
    public const double Restitution = 0.78;
    public const double GroundFriction = 2.5;
    public const bool CeilingBounce = true;
    public const double ThrowPower = 1.0;
    public const double RestNormal = 40;
    public const double RestTangent = 15;
    public const double RestNormalEps = 1;
    public const double MaxStepDt = 0.05;
    public const double SubstepPx = 8;
    public const int SubstepMax = 64;

    // Q 弹挤压
    public const double SqSquash = 0.55;
    public const double SqDurationMs = 220;
    public const double SqSoftSpeed = 300;
    public const double SqHardSpeed = 1500;
    public const double SqMaxSquash = 0.55;

    // 倾斜
    public const double TiltRecoverHz = 18;

    // 撞击动画
    public const double ImpactAnimMinSpeed = 1200;

    // 点击积分
    public const double ScoreMinSpeed = 400;

    // 交互阈值
    public const double DragThreshold = 5;
    public const double SlingshotDoubleMs = 200;

    public static ThrowBounds BoundsFor(Rectangle area, double bodyW, double bodyH, double sideAllow)
    {
        double minX = area.Left - sideAllow;
        double maxX = area.Right - bodyW + sideAllow;
        double minY = area.Top;
        double maxY = area.Bottom - bodyH;
        if (maxX < minX) { double mid = (minX + maxX) / 2; minX = maxX = mid; }
        if (maxY < minY) maxY = minY;
        return new ThrowBounds(minX, minY, maxX, maxY);
    }

    private static (double nx, double ny) Normal(ContactEdge edge) => edge switch
    {
        ContactEdge.Left => (1, 0),
        ContactEdge.Right => (-1, 0),
        ContactEdge.Ceiling => (0, 1),
        _ => (0, -1),
    };

    private static (double vx, double vy, double normal, double tangent) ResolveContact(double vx, double vy, ContactEdge edge, double dt)
    {
        var (nx, ny) = Normal(edge);
        double tx = -ny, ty = nx;
        double vn = vx * nx + vy * ny;
        double vt = vx * tx + vy * ty;
        double normalSpeed = Math.Abs(vn) < RestNormal ? 0 : Math.Abs(vn) * Restitution;
        double tangentSpeed = vt * Math.Max(0, 1 - GroundFriction * dt);
        return (normalSpeed * nx + tangentSpeed * tx, normalSpeed * ny + tangentSpeed * ty, normalSpeed, tangentSpeed);
    }

    private static bool IsRestingOnContacts(List<ContactEdge> edges, double vx, double vy)
    {
        if (edges.Count == 0) return false;
        foreach (var edge in edges)
        {
            var (nx, ny) = Normal(edge);
            double normal = Math.Abs(vx * nx + vy * ny);
            double tangent = Math.Abs(vx * -ny + vy * nx);
            if (!(normal < RestNormalEps && tangent < RestTangent)) return false;
        }
        return true;
    }

    public static ThrowResult ThrowStep(ThrowState s, double dtRaw, ThrowBounds b)
    {
        double dt = Math.Min(Math.Max(dtRaw, 0), MaxStepDt);
        double x = s.X, y = s.Y, vx = s.Vx, vy = s.Vy;
        vy += Gravity * dt;
        x += vx * dt;
        y += vy * dt;
        bool bounced = false;
        ThrowHit? hit = null;
        var contacts = new List<ContactEdge>();
        void Record(ContactEdge edge, double speed)
        {
            contacts.Add(edge);
            if (hit == null || speed > hit.Value.Speed) hit = new ThrowHit(edge, speed);
        }
        if (x < b.MinX)
        {
            Record(ContactEdge.Left, Math.Abs(vx));
            x = b.MinX;
            var o = ResolveContact(vx, vy, ContactEdge.Left, dt);
            vx = o.vx; vy = o.vy; bounced = true;
        }
        else if (x > b.MaxX)
        {
            Record(ContactEdge.Right, Math.Abs(vx));
            x = b.MaxX;
            var o = ResolveContact(vx, vy, ContactEdge.Right, dt);
            vx = o.vx; vy = o.vy; bounced = true;
        }
        if (y < b.MinY)
        {
            if (CeilingBounce)
            {
                Record(ContactEdge.Ceiling, Math.Abs(vy));
                y = b.MinY;
                var o = ResolveContact(vx, vy, ContactEdge.Ceiling, dt);
                vx = o.vx; vy = o.vy; bounced = true;
            }
        }
        else if (y >= b.MaxY)
        {
            Record(ContactEdge.Floor, Math.Abs(vy));
            y = b.MaxY;
            var o = ResolveContact(vx, vy, ContactEdge.Floor, dt);
            vx = o.vx; vy = o.vy; bounced = true;
        }
        return new ThrowResult
        {
            X = x, Y = y, Vx = vx, Vy = vy,
            Bounced = bounced,
            AtRest = IsRestingOnContacts(contacts, vx, vy),
            Hit = hit,
            Contacts = contacts,
        };
    }

    private static int ThrowSubsteps(double vx, double vy, double dt)
    {
        double travel = Math.Sqrt(vx * vx + vy * vy) * Math.Min(Math.Max(dt, 0), MaxStepDt);
        if (!(travel > SubstepPx)) return 1;
        return Math.Min(SubstepMax, (int)Math.Ceiling(travel / SubstepPx));
    }

    public static ThrowResult ThrowFrame(ThrowState s, double dtRaw, ThrowBounds b)
    {
        int substeps = ThrowSubsteps(s.Vx, s.Vy, dtRaw);
        if (substeps <= 1)
        {
            return ToStructResult(ThrowStep(s, dtRaw, b));
        }
        double subDt = Math.Min(Math.Max(dtRaw, 0), MaxStepDt) / substeps;
        ThrowState cur = s;
        var res = ThrowStep(cur, subDt, b);
        var outRes = ToStructResult(res);
        bool bounced = outRes.Bounced;
        ThrowHit? hit = outRes.Hit;
        var contacts = new List<ContactEdge>(outRes.Contacts);
        cur = new ThrowState(outRes.X, outRes.Y, outRes.Vx, outRes.Vy);
        for (int i = 1; i < substeps && !outRes.AtRest; i++)
        {
            res = ThrowStep(cur, subDt, b);
            cur = new ThrowState(res.X, res.Y, res.Vx, res.Vy);
            if (res.Bounced) bounced = true;
            if (res.Hit != null && (hit == null || res.Hit.Value.Speed > hit.Value.Speed)) hit = res.Hit;
            foreach (var edge in res.Contacts)
                if (!contacts.Contains(edge)) contacts.Add(edge);
            outRes = new ThrowResult
            {
                X = res.X, Y = res.Y, Vx = res.Vx, Vy = res.Vy,
                Bounced = bounced, AtRest = res.AtRest, Hit = hit, Contacts = contacts,
            };
        }
        outRes.X = cur.X; outRes.Y = cur.Y; outRes.Vx = cur.Vx; outRes.Vy = cur.Vy;
        outRes.Bounced = bounced; outRes.Hit = hit; outRes.Contacts = contacts;
        return outRes;
    }

    private static ThrowResult ToStructResult(ThrowResult r) => new()
    {
        X = r.X, Y = r.Y, Vx = r.Vx, Vy = r.Vy,
        Bounced = r.Bounced, AtRest = r.AtRest, Hit = r.Hit, Contacts = r.Contacts,
    };

    public static void TrimTrail(List<DragSample> trail, double nowMs)
    {
        double cutoff = nowMs - TrailKeepMs;
        int i = 0;
        while (i < trail.Count && trail[i].T < cutoff) i++;
        if (i > 0) trail.RemoveRange(0, i);
    }

    /// <summary>由拖拽轨迹估算松手初速；返回 null = 温柔放下。</summary>
    public static (double vx, double vy)? EstimateReleaseVelocity(List<DragSample> trail, double nowMs)
    {
        if (trail.Count == 0) return null;
        var last = trail[^1];
        if (nowMs - last.T > ReleaseStaleMs) return null;
        var win = trail.Where(s => nowMs - s.T <= ReleaseWindowMs).ToList();
        if (win.Count < 2) return null;
        double t0 = win[0].T, x0 = win[0].X, y0 = win[0].Y;
        double t1 = win[^1].T, x1 = win[^1].X, y1 = win[^1].Y;
        double spanMs = t1 - t0;
        if (spanMs < MinSpanMs) return null;
        double baseVx = (x1 - x0) / spanMs * 1000;
        double baseVy = (y1 - y0) / spanMs * 1000;
        double baseSpeed = Math.Sqrt(baseVx * baseVx + baseVy * baseVy);
        if (baseSpeed < 1e-6) return null;
        var segSpeeds = new List<(double speed, double tEnd)>();
        double px = x0, py = y0, pt = t0;
        for (int i = 1; i < win.Count; i++)
        {
            var s = win[i];
            double dt = s.T - pt;
            if (dt >= SegMinDtMs)
            {
                segSpeeds.Add((Math.Sqrt((s.X - px) * (s.X - px) + (s.Y - py) * (s.Y - py)) / dt * 1000, s.T));
                px = s.X; py = s.Y; pt = s.T;
            }
        }
        double peakSpeed = segSpeeds.Count > 0 ? segSpeeds.Max(v => v.speed) : baseSpeed;
        double accel = 0;
        if (segSpeeds.Count >= 2)
        {
            var lastSeg = segSpeeds[^1];
            var firstSeg = segSpeeds[0];
            accel = (lastSeg.speed - firstSeg.speed) / Math.Max((lastSeg.tEnd - firstSeg.tEnd) / 1000, MinSpanMs / 1000);
        }
        double speedBeforeClamp = ((1 - PeakWeight) * baseSpeed + PeakWeight * peakSpeed) *
                                   (1 + Math.Min(Math.Max(accel, 0) / AccelRef, 1) * AccelGainMax);
        double speed = SoftClampSpeed(speedBeforeClamp) * ThrowPower;
        if (speed < DeadZoneSpeed) return null;
        return ((baseVx / baseSpeed) * speed, (baseVy / baseSpeed) * speed);
    }

    public static double SlingshotPower(double dist, double size)
    {
        double refDist = size > 0 ? size * SlingshotRefRatio : 0;
        if (!(refDist > 0) || !(dist > 0) || double.IsNaN(dist) || double.IsInfinity(dist)) return 0;
        return dist / refDist;
    }

    public static double PullAngle(double pullX, double pullY) => Math.Atan2(pullY, -pullX) * 180 / Math.PI;

    public static (double vx, double vy) SlingshotVelocity(double angleDeg, double power, double throwPower = ThrowPower)
    {
        double speed = ThrowSpeedAnchor * Math.Max(0, power) * Math.Max(0, throwPower);
        if (speed == 0) return (0, 0);
        double rad = angleDeg * Math.PI / 180;
        return (Math.Cos(rad) * speed, -Math.Sin(rad) * speed);
    }

    public static double SpringStep(double v, double x, double target, double dt, double power = ThrowPower)
        => v + ((target - x) * SpringK - v * SpringC) * power * dt;

    public static double SoftClampSpeed(double speed)
    {
        if (speed <= 0) return 0;
        return MaxThrowSpeed * (1 - Math.Exp(-speed / MaxThrowSpeed));
    }

    public static double LandingSquash(double impactSpeed)
    {
        double t = Math.Min(Math.Max((Math.Abs(impactSpeed) - SqSoftSpeed) / (SqHardSpeed - SqSoftSpeed), 0), 1);
        return Math.Min(0.8, 1 - t * (1 - SqMaxSquash));
    }

    public static double SquashScale(double u, double squash = SqSquash)
    {
        if (u < 0.45)
        {
            double p = u / 0.45;
            return 1 - (1 - squash) * p * p;
        }
        {
            double p = (u - 0.45) / 0.55;
            const double c1 = 1.70158;
            const double c3 = c1 + 1;
            double f = 1 + c3 * Math.Pow(p - 1, 3) + c1 * Math.Pow(p - 1, 2);
            return Math.Min(1.12, squash + (1 - squash) * Math.Max(f, 0));
        }
    }

    public static double FlightTiltDeg(double vx, double vy)
    {
        if (vx == 0 && vy == 0) return 0;
        double deg = Math.Atan2(vy, vx) * 180 / Math.PI + 90;
        while (deg > 180) deg -= 360;
        while (deg <= -180) deg += 360;
        return deg;
    }

    public static double EaseTiltDeg(double current, double target, double dt)
    {
        double alpha = 1 - Math.Exp(-TiltRecoverHz * Math.Max(0, dt));
        double next = current + (target - current) * alpha;
        return Math.Abs(next - target) < 0.05 ? target : next;
    }

    public static int ClickScore(double speed, double size)
    {
        if (speed <= 0 || size <= 0) return 0;
        return Math.Max(1, (int)Math.Round((speed / 100.0) * (462.0 / size)));
    }

    public static bool ImpactAnimReady(IReadOnlyList<string> pool, bool enabled, string current, double speed)
    {
        if (!enabled || pool.Count == 0) return false;
        if (!(speed >= ImpactAnimMinSpeed)) return false;
        foreach (var name in pool)
            if (string.Equals(name, current, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }
}
