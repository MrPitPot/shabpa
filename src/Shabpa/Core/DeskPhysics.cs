namespace Shabpa.Core;

/// <summary>Boofi as a thing that can be thrown: gravity, bouncing off the screen edges and the floor, and coming to rest.
/// Pure maths (no window), so it is testable.</summary>
public sealed class DeskBody
{
    public const double Gravity = 2400, WallBounce = 0.6, FloorBounce = 0.45, Ceiling = 0.4, MaxSpeed = 3200;

    public double X, Y, VX, VY;
    /// <summary>Where the top-left of the owl may be.</summary>
    public double MinX, MinY, MaxX, Floor;
    public bool Resting { get; private set; }
    /// <summary>The hardest hit since the last <see cref="TakeImpact"/>, in px/s.</summary>
    private double _impact, _carry;

    public void Throw(double vx, double vy)
    {
        var speed = Math.Sqrt(vx * vx + vy * vy);
        if (speed > MaxSpeed) { vx *= MaxSpeed / speed; vy *= MaxSpeed / speed; }
        VX = vx; VY = vy; Resting = false; _impact = _carry = 0;
    }

    internal void Land(Pt point)
    {
        X = point.X;
        Y = point.Y;
        VX = VY = _carry = 0;
        Resting = true;
    }

    internal void Advance(double seconds, Action bounds)
    {
        const double tick = 1.0 / 120;
        _carry += Math.Clamp(seconds, 0, .15);
        while (_carry + 1e-10 >= tick && !Resting)
        {
            bounds();
            Step(tick);
            _carry -= tick;
        }
    }

    public void Step(double dt)
    {
        if (Resting) return;
        dt = Math.Clamp(dt, 0, 0.034);
        VY += Gravity * dt;
        var speed = Math.Sqrt(VX * VX + VY * VY);
        if (speed > MaxSpeed) { VX *= MaxSpeed / speed; VY *= MaxSpeed / speed; }
        X += VX * dt;
        Y += VY * dt;
        if (X < MinX) { X = MinX; _impact = Math.Max(_impact, Math.Abs(VX)); VX = Math.Abs(VX) * WallBounce; }
        else if (X > MaxX) { X = MaxX; _impact = Math.Max(_impact, Math.Abs(VX)); VX = -Math.Abs(VX) * WallBounce; }
        if (Y < MinY) { Y = MinY; _impact = Math.Max(_impact, Math.Abs(VY)); VY = Math.Abs(VY) * Ceiling; }
        if (Y >= Floor)
        {
            Y = Floor;
            if (VY > 260) { _impact = Math.Max(_impact, VY); VY = -VY * FloorBounce; }
            else VY = 0;
            VX *= Math.Exp(-5 * dt * 3);                    // rolling friction on the floor
            if (Math.Abs(VX) < 14 && Math.Abs(VY) < 1) { VX = 0; Resting = true; }
        }
    }

    public double TakeImpact() { var i = _impact; _impact = 0; return i; }

    /// <summary>Velocity from the last few pointer samples (seconds, x, y), over about a tenth of a second.</summary>
    public static (double vx, double vy) Velocity(IReadOnlyList<(double t, double x, double y)> samples)
    {
        if (samples.Count < 2) return (0, 0);
        var last = samples[^1];
        var first = samples[0];
        foreach (var s in samples) if (last.t - s.t <= 0.12) { first = s; break; }
        var dt = last.t - first.t;
        return dt < 0.005 ? (0, 0) : ((last.x - first.x) / dt, (last.y - first.y) / dt);
    }
}

/// <summary>Counts how often Boofi was thrown lately and how cross that makes him.</summary>
public sealed class AngerMeter
{
    public static readonly TimeSpan Memory = TimeSpan.FromSeconds(45);
    public static readonly TimeSpan Sulk = TimeSpan.FromSeconds(12);
    private readonly List<DateTime> _throws = [];

    public DateTime SulkUntil { get; private set; }

    /// <summary>Notes a throw; returns how many there were in the last 45 seconds (1 = the first).</summary>
    public int Threw(DateTime now)
    {
        _throws.RemoveAll(t => now - t > Memory);
        _throws.Add(now);
        if (_throws.Count >= 3) SulkUntil = now + Sulk;
        return _throws.Count;
    }

    public bool Sulking(DateTime now) => now < SulkUntil;

    /// <summary>True once, when a sulk has just run out.</summary>
    public bool Forgave(DateTime now)
    {
        if (SulkUntil == default || now < SulkUntil) return false;
        SulkUntil = default;
        _throws.Clear();
        return true;
    }

    public static string Line(int n, bool en, Random rng)
    {
        string[] pick = n switch
        {
            <= 1 => en ? ["Whoa!", "Weeee!", "Ouch… hey!"] : ["وای!", "ووووی!", "آخ! هی!"],
            2 => en ? ["Easy! I'm not a ball.", "Ow! Gently please 😵"] : ["یواش‌تر! من توپ نیستم", "آخ! آروم‌تر لطفاً 😵"],
            3 => en ? ["Stop it! I'm getting angry 😠", "That's enough throwing!"] : ["بسه دیگه! دارم عصبانی می‌شم 😠", "همین‌قدر پرت کردن بسه!"],
            4 => en ? ["I said STOP. One more and I'm done with you!", "Do that again and I'm not talking to you."] : ["گفتم بس کن! یه بار دیگه و قهرم", "یه بار دیگه پرتم کنی باهات حرف نمی‌زنم"],
            _ => en ? ["That's it. I'm sulking. 😤", "Hmph. Not talking to you."] : ["تمام! قهر کردم 😤", "هیچی نمی‌گم. برو اون‌ور."],
        };
        return pick[rng.Next(pick.Length)];
    }

    public static string Grumble(bool en, Random rng)
    {
        string[] pick = en ? ["…", "Not talking to you.", "Hmph.", "Go away."] : ["…", "باهات حرف نمی‌زنم.", "هوف.", "برو اون‌ور."];
        return pick[rng.Next(pick.Length)];
    }

    public static string Forgive(bool en) => en ? "Okay, I forgive you. But be nice! 🦉" : "باشه، بخشیدمت. ولی مهربون باش! 🦉";
}
