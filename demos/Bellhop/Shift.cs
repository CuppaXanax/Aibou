using System.Numerics;
using Aibou.Animation.Procedural;

namespace Bellhop;

enum Act { Title, Letter, Wake, Bill, Alarms, Hearing, Midnight, Lost, Encore }
enum Cue { Hop, Dash, Toss, Catch, Bank, Ding, Clear, Sting, Alarm, Page, Chord, Letter, Finale, Piano }

readonly record struct Orders(Vector2 Move = default, Vector2 Aim = default, bool Fire = false,
    bool Tap = false, bool Jump = false, bool Dash = false, bool Accept = false, bool Alternate = false,
    bool Pause = false, bool Restart = false);

sealed class Target(Vector2 home, int life, float timer = 0)
{
    public readonly Vector2 Home = home;
    public Vector2 Position = home;
    public int Life = life;
    public float Timer = timer, Flash;
}

readonly record struct Tick(Vector2 Origin, Vector2 Speed, float Age = 0)
{
    public Vector2 Position => Origin + Speed * Age;
}

readonly record struct Confetti(Vector3 Start, Vector3 Velocity, int Color, float Age = 0);

sealed class Shift
{
    public const float Edge = 8.55f, Rail = 4.35f;
    public const int ClockLife = 24;
    public static readonly Vector2[] Desks = [new(-5.5f, -1.9f), new(0, -3.2f), new(5.5f, -1.9f)];
    public static readonly Vector2[] Mail = [new(-7.25f, 2.6f), new(0, 3.6f), new(7.25f, 2.6f)];
    static readonly Vector2[] Steps =
    [
        new(-5.9f, 2), new(.1f, -2.2f), new(5.9f, 2),
        new(6.4f, -2.3f), new(-.2f, 2.7f), new(-6.4f, -2.3f)
    ];
    static readonly string[] Greetings =
    [
        "MADAME MIST: I slept like the dead. False advertising.",
        "PEEP: I dreamed I still had a lap to sit on.",
        "MR. BUN: A wake-up call? I'm at my own wake!"
    ];
    static readonly string[] Letters =
    [
        "DEAR PAGE,   Leave my slippers where they are.",
        "DEAR PAGE,   I hear you practice through the floor.",
        "DEAR PAGE,   Play the wrong note. I'll know it's you."
    ];

    public Act Scene { get; private set; }
    public bool Playing => Scene is Act.Wake or Act.Alarms or Act.Midnight;
    public bool Paused, Free, DoubleTime;
    public bool Locked { get; private set; }
    public int Note { get; private set; }
    public Vector2 Key => Steps[Note];
    public int Ivories { get; private set; } = -1;
    public Vector2 Trail => Returning ? Unit(Player - Pip) : Unit(toss);
    public int Heart = 5, MaxHeart = 5, Score, Chain, Best, Post, Record;
    public float Time, Age, Height, Stretch = 1, Dash, Cooldown, Grace, Shake, Pop, MessageTime;
    public float Wave = -1, Flight, Catch;
    public Vector2 Player = new(0, 1.7f), Velocity, Aim = -Vector2.UnitY, Pip, WaveCenter;
    public bool Returning, Power;
    public string Message = "", Punch = "";
    public Target[] Targets = [];
    public readonly bool[] Read = new bool[3];
    public readonly List<Tick> Ticks = [];
    public readonly List<Confetti> Bits = [];
    public Action<Cue, float>? Play;
    readonly Random random = new(418);
    float vertical, bounce, stop, combo, buffer, pulseTimer;
    Vector2 toss, dashDir;
    int volley, banks, checkpoint;
    Act retry;

    public Shift() => Pip = Player + new Vector2(.8f, 0);
    public static Vector3 At(Vector2 point, float y) => new(point.X, y, point.Y);
    static Vector2 Unit(Vector2 v) => v.LengthSquared() > .00001f ? Vector2.Normalize(v) : -Vector2.UnitY;
    void Sound(Cue cue, float pitch = 1) => Play?.Invoke(cue, pitch);
    void Say(string message, float duration = 3.5f) => (Message, MessageTime) = (message, duration);

    void Change(Act next)
    {
        Scene = next;
        Age = MessageTime = Pop = stop = Shake = clearTime = jumpBuffer = dashBuffer = 0;
        Ivories = -1;
        Wave = -1;
        Ticks.Clear();
        Velocity = default;
        Height = vertical = Dash = Cooldown = Flight = buffer = Catch = 0;
        Power = Returning = Paused = false;
        Locked = false;
        Note = 0;
        Pip = Player + new Vector2(.8f, 0);
        combo = Chain = 0;
        switch (next)
        {
            case Act.Letter:
                Array.Clear(Read);
                Bits.Clear();
                Player = new(0, 1.7f);
                Pip = Player + new Vector2(.8f, 0);
                Stretch = 1;
                bounce = 0;
                Score = Best = Post = 0;
                Heart = MaxHeart = 5;
                Free = false;
                Grace = 0;
                Targets = Desks.Select(p => new Target(p, 2)).ToArray();
                break;
            case Act.Wake:
                Say("PIP: Toss me at each brass bell twice. I'm insured!", 6);
                break;
            case Act.Alarms:
                checkpoint = Score;
                Heart = MaxHeart = Free ? 7 : 5;
                Grace = 1.4f;
                Targets = [new(new(-5, -1), 4, 1.6f), new(new(0, -2), 4, 2.5f), new(new(5, -1), 4, 3.4f)];
                Say(Free ? "PEEP: Two hearts on the house. It's only fair." : "PIP: Ooh, overtime pay! My throws hit twice as hard.");
                break;
            case Act.Midnight:
                checkpoint = Score;
                Heart = MaxHeart;
                Grace = 1.4f;
                volley = 0;
                pulseTimer = 3.6f;
                Targets = [new(new(0, -2), ClockLife, 1.7f)];
                Say("PIP: Jump the pink ring! Dash through the sparks.", 5);
                break;
            case Act.Encore:
                Score += Heart * 250 + Post * 500;
                if (DoubleTime)
                {
                    Score *= 2;
                }

                Record = Math.Max(Record, Score);
                Burst(Player, 45);
                Sound(Cue.Finale);
                return;
            case Act.Lost:
                Sound(Cue.Sting, .6f);
                return;
        }
        Sound(next is Act.Bill or Act.Hearing ? Cue.Chord : Cue.Page);
    }

    public void Step(float dt, Orders input)
    {
        if (input.Restart)
        {
            Change(Act.Letter);
            return;
        }
        if (Playing && input.Pause)
        {
            Paused = !Paused;
        }

        if (Paused)
        {
            return;
        }

        Time += dt;
        Age += dt;
        if (!Playing && Age > .14f && (input.Accept || input.Alternate))
        {
            if (Scene == Act.Encore)
            {
                DoubleTime = input.Alternate;
                Change(Act.Letter);
            }
            else if (Scene == Act.Lost && input.Accept)
            {
                Score = checkpoint;
                Player = new(0, 2.2f);
                Change(retry);
            }
            else if (Scene == Act.Bill)
            {
                Free = !input.Alternate;
                Change(Act.Alarms);
            }
            else if (input.Accept)
            {
                Change(Scene switch
                {
                    Act.Letter => Act.Wake,
                    Act.Hearing => Act.Midnight,
                    _ => Act.Letter
                });
            }
            return;
        }
        Shake = MathF.Max(0, Shake - dt);
        Pop -= dt;
        MessageTime -= dt;
        for (int i = Bits.Count - 1; i >= 0; --i)
        {
            var b = Bits[i];
            if (b.Age > .8f)
            {
                Bits.RemoveAt(i);
            }
            else
            {
                Bits[i] = b with { Age = b.Age + dt };
            }
        }
        if (Scene == Act.Encore && (int)(Age * 4) != (int)((Age - dt) * 4))
        {
            Burst(new(random.Next(-8, 9), random.Next(-4, 0)), 9);
        }

        if (!Playing)
        {
            return;
        }

        if (input.Tap)
        {
            buffer = .2f;
        }

        if (input.Jump)
        {
            jumpBuffer = .13f;
        }

        if (input.Dash)
        {
            dashBuffer = .13f;
        }

        if (stop > 0)
        {
            stop -= dt;
            return;
        }
        // Bound displacement so even a bank shot at a slow presentation rate can't skip a bell.
        int steps = Math.Max(1, (int)MathF.Ceiling(dt * 120));
        for (int i = 0; i < steps && Playing && stop <= 0; ++i)
        {
            Advance(dt / steps, input);
        }
    }

    float jumpBuffer, dashBuffer;
    public float WaveTime => Scene == Act.Midnight && !Locked ? pulseTimer : 10;

    void Advance(float dt, Orders input)
    {
        combo -= dt;
        if (combo <= 0)
        {
            Chain = 0;
        }

        Cooldown -= dt;
        Grace -= dt;
        Dash -= dt;
        Catch -= dt;
        if (jumpBuffer > 0 && Height == 0)
        {
            jumpBuffer = 0;
            vertical = 8.5f;
            bounce += 7;
            Sound(Cue.Hop);
        }
        if (dashBuffer > 0 && Cooldown <= 0)
        {
            dashBuffer = 0;
            Dash = .16f;
            Cooldown = .72f;
            dashDir = input.Move.LengthSquared() > .02f ? Unit(input.Move) : Aim;
            Burst(Player, 8);
            Sound(Cue.Dash);
        }
        jumpBuffer -= dt;
        dashBuffer -= dt;
        if (Dash > 0)
        {
            Velocity = dashDir * 18;
        }
        else
        {
            Velocity = Vector2.Lerp(Velocity, input.Move * 7.4f, 1 - MathF.Exp(-23 * dt));
        }

        Player = Vector2.Clamp(Player + Velocity * dt, new(-Edge, -Rail), new(Edge, Rail));
        vertical -= 23 * dt;
        Height += vertical * dt;
        if (Height <= 0)
        {
            if (vertical < -3)
            {
                bounce -= 9;
                Burst(Player, 4);
                if (Locked && Vector2.DistanceSquared(Player, Key) <= 1.6f)
                {
                    Impact(Key, "ON KEY!", Cue.Ding, (Note % 3) switch { 0 => 1f, 1 => 1.26f, _ => 1.5f });
                    Locked = ++Note % 3 != 0;
                    if (!Locked)
                    {
                        Heart = Math.Min(MaxHeart, Heart + 1);
                        pulseTimer = 2.6f;
                        Ticks.Clear();
                        Say("PIP: He's lost the beat! Give him a ring!", 2);
                    }
                }
            }
            Height = vertical = 0;
        }
        ProceduralSpringDamper.Step(ref Stretch, ref bounce, 1, 22, .43f, dt);
        int ivory = Player.Y > 4 && Height == 0 ? (int)MathF.Round(Player.X) + 9 : -1;
        if (ivory >= 0 && ivory != Ivories)
        {
            ReadOnlySpan<int> intervals = [0, 2, 3, 5, 7, 8, 10];
            Sound(Cue.Piano, MathF.Pow(2, ivory / 7 - 1 + intervals[ivory % 7] / 12f));
            Burst(new(ivory - 9, 4.56f), 4);
        }
        Ivories = ivory;
        for (int i = 0; i < Mail.Length; ++i)
        {
            if (Scene == Act.Wake && Targets[i].Life > 0)
            {
                continue;
            }

            if (!Read[i] && Height > .92f && Vector2.DistanceSquared(Mail[i], Player) < .85f)
            {
                Read[i] = true;
                ++Post;
                Heart = Math.Min(MaxHeart, Heart + 1);
                Say(Letters[i], 4);
                Impact(Player, "AIR MAIL!", Cue.Letter, 1 + .12f * Post);
            }
        }
        MoveTargets(dt);
        Aim = Assisted(input.Aim);
        Serve(dt, input.Fire);
        if (!Playing)
        {
            return;
        }

        if (Targets.All(t => t.Life == 0))
        {
            clearTime += dt;
            if (clearTime > (Scene == Act.Wake ? 1.8f : .85f))
            {
                clearTime = 0;
                Change(Scene switch { Act.Wake => Act.Bill, Act.Alarms => Act.Hearing, _ => Act.Encore });
            }
            return;
        }
        Hazards(dt);
    }

    float clearTime;
    Vector2 Assisted(Vector2 aim)
    {
        bool auto = aim.LengthSquared() < .01f;
        var direction = Unit(aim);
        float best = auto ? float.MaxValue : .16f;
        var chosen = direction;
        foreach (Target t in Targets)
        {
            if (t.Life == 0)
            {
                continue;
            }

            Vector2 delta = t.Position - Player;
            float rank = auto ? delta.Length() : Vector2.Distance(direction, Unit(delta));
            if (rank >= best)
            {
                continue;
            }

            best = rank;
            chosen = Unit(delta);
        }
        return chosen;
    }

    void Serve(float dt, bool fire)
    {
        buffer -= dt;
        if (Flight == 0)
        {
            Pip = Player + new Vector2(.77f, .08f);
            if (buffer <= 0 && !fire)
            {
                return;
            }

            Power = buffer > 0 && Catch > 0;
            Pip = Player;
            toss = Aim * (Power ? 25 : 20);
            banks = 0;
            Flight = .001f;
            buffer = 0;
            bounce -= 4;
            Sound(Cue.Toss, Power ? 1.35f : 1);
        }
        Flight += dt;
        if (Flight >= 1.05f || (Flight > .16f && buffer > 0 && !Returning))
        {
            if (!Returning)
            {
                buffer = 0;
            }

            Returning = true;
        }
        if (Returning)
        {
            var delta = Player - Pip;
            if (delta.Length() < .48f)
            {
                Flight = 0;
                Returning = Power = false;
                Catch = .25f;
                Sound(Cue.Catch);
                return;
            }
            Pip += Unit(delta) * 24 * dt;
            return;
        }

        Pip += toss * dt;
        if (MathF.Abs(Pip.X) > Edge + .3f || MathF.Abs(Pip.Y) > Rail + .3f)
        {
            if (MathF.Abs(Pip.X) > Edge + .3f)
            {
                toss.X *= -1;
            }

            if (MathF.Abs(Pip.Y) > Rail + .3f)
            {
                toss.Y *= -1;
            }

            Pip = Vector2.Clamp(Pip, new(-Edge - .3f, -Rail - .3f), new(Edge + .3f, Rail + .3f));
            ++banks;
            Burst(Pip, 7);
            Sound(Cue.Bank, 1 + banks * .1f);
        }
        for (int i = 0; i < Targets.Length; ++i)
        {
            var target = Targets[i];
            if (target.Life == 0 || target.Flash > 0 ||
                Vector2.Distance(Pip, target.Position) > (Scene == Act.Midnight ? 1.55f : .99f))
            {
                continue;
            }

            if (Locked)
            {
                Returning = true;
                Burst(Pip, 4);
                Sound(Cue.Bank, .71f);
                break;
            }
            int damage = (Power ? 2 : 1) + (Scene != Act.Wake && !Free ? 1 : 0) + Math.Min(2, banks);
            int floor = Scene == Act.Midnight ? (2 - Note / 3) * (ClockLife / 3) : 0;
            target.Life = Math.Max(floor, target.Life - damage);
            if (floor > 0 && target.Life == floor)
            {
                Locked = true;
                Wave = -1;
                Ticks.Clear();
                target.Timer = 1.8f;
                Say("PIP: Time lock! Land a jump on each glowing piano key.", 6);
            }
            target.Flash = Scene == Act.Midnight ? .52f : .28f;
            Returning = true;
            string punch = banks > 0 ? "BANK!" : Power ? "PERFECT!" : target.Life == 0 ? "DING!" : "BONG!";
            if (target.Life == 0 && Scene == Act.Wake)
            {
                Say(Greetings[i]);
            }

            Impact(target.Position, punch, target.Life == 0 ? Cue.Clear : Cue.Ding, 1 + .12f * (Chain % 5));
            break;
        }
    }

    void MoveTargets(float dt)
    {
        for (int i = 0; i < Targets.Length; ++i)
        {
            var t = Targets[i];
            t.Flash -= dt;
            if (t.Life == 0 || Scene == Act.Wake)
            {
                continue;
            }

            bool boss = Scene == Act.Midnight;
            bool fast = boss && t.Life <= ClockLife / 2;
            float phase = Age * (boss ? .68f : 1.25f) * (DoubleTime ? 1.2f : 1) + i * 2.1f;
            t.Position = Locked ? new(0, -3.2f) :
                t.Home + new Vector2(MathF.Sin(phase) * (boss ? 5.1f : 1.6f), MathF.Sin(phase * 1.7f) * 1.6f);
            t.Timer -= dt;
            if (t.Timer <= 0)
            {
                t.Timer = (Locked ? 1.6f : boss ? fast ? 1.3f : 1.75f : 3.1f) * (DoubleTime ? .7f : 1);
                float baseAngle = MathF.Atan2(Player.Y - t.Position.Y, Player.X - t.Position.X);
                int count = boss && !Locked ? fast ? 12 : 8 : 1;
                for (int j = 0; j < count; ++j)
                {
                    float a = baseAngle + MathF.Tau * j / count + (boss ? .14f * (volley % 3) : 0);
                    Ticks.Add(new(t.Position, new Vector2(MathF.Cos(a), MathF.Sin(a)) * (fast ? 5.7f : 4.6f) * (DoubleTime ? 1.18f : 1)));
                }
                ++volley;
                Sound(Cue.Alarm, fast ? 1.2f : .96f);
            }
            if (boss && !Locked)
            {
                pulseTimer -= dt;
                if (pulseTimer <= 0)
                {
                    WaveCenter = t.Position;
                    Wave = 0;
                    pulseTimer = (fast ? 3.5f : 4.8f) * (DoubleTime ? .8f : 1);
                    Sound(Cue.Sting, .8f);
                }
            }
        }
    }

    void Hazards(float dt)
    {
        if (Wave >= 0)
        {
            Wave += dt * 6;
            if (Wave > 19)
            {
                Wave = -1;
            }
            else if (MathF.Abs(Vector2.Distance(Player, WaveCenter) - Wave) < .37f)
            {
                Hurt();
            }
        }
        for (int i = Ticks.Count - 1; i >= 0 && Playing; --i)
        {
            var tick = Ticks[i] with { Age = Ticks[i].Age + dt };
            Ticks[i] = tick;
            var p = tick.Position;
            if (MathF.Abs(p.X) > Edge + .6f || MathF.Abs(p.Y) > Rail + .6f)
            {
                Ticks.RemoveAt(i);
            }
            else if (Flight > 0 && Vector2.DistanceSquared(p, Pip) < .44f ||
                     Dash > 0 && Vector2.DistanceSquared(p, Player) < 1.4f)
            {
                Ticks.RemoveAt(i);
                Score += 75;
                Burst(p, 6);
                Sound(Cue.Bank, 1.5f);
            }
            else if (Height < .68f && Vector2.DistanceSquared(p, Player) < .48f)
            {
                Ticks.RemoveAt(i);
                Hurt();
            }
        }
    }

    void Hurt()
    {
        if (Grace > 0 || Height > .68f || Dash > 0)
        {
            return;
        }

        Chain = 0;
        Shake = .28f;
        Grace = 1.35f;
        stop = .085f;
        Burst(Player, 12);
        Sound(Cue.Sting);
        if (--Heart == 0)
        {
            retry = Scene;
            Change(Act.Lost);
        }
    }

    void Impact(Vector2 spot, string text, Cue cue, float pitch)
    {
        stop = .065f;
        Shake = .15f;
        Punch = text;
        Pop = .55f;
        combo = 2.65f;
        Best = Math.Max(++Chain, Best);
        Score += 100 * Math.Min(Chain, 10) + (Power ? 150 : 0);
        Burst(spot, 22);
        Sound(cue, pitch);
    }

    void Burst(Vector2 spot, int count)
    {
        for (int i = 0; i < count; i++)
        {
            float a = random.NextSingle() * MathF.Tau, r = 1 + random.NextSingle() * 4;
            Bits.Add(new(At(spot, .4f), new(MathF.Sin(a) * r, 2 + random.NextSingle() * 6, MathF.Cos(a) * r), i % 4));
        }
    }
}
