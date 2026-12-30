using System.Numerics;
using Cranberry.Zone.Combat;
using Cranberry.Zone.Movement;

namespace Cranberry.Zone.Bots;

public sealed partial class BotRoyale
{
    // ---- full detail -----------------------------------------------------------------------------

    private void Full(RoyaleBot bot, float dt, bool late)
    {
        Upkeep(bot);
        if (!bot.Body.IsAlive) return;
        if (!late)
        {
            if (_now >= bot.NextLook) { bot.NextLook = _now + 250 + bot.Random.Range(80); LookAround(bot); }
            if (_now >= bot.NextThink) { Think(bot); }
        }
        Do(bot, dt, late);
    }

    /// <summary>Once a second: gas, bleeding, healing. Every tick: finishing what the hands are busy with.</summary>
    private void Upkeep(RoyaleBot bot)
    {
        if (bot.Busy != 0 && _now >= bot.BusyUntil) Finish(bot);
        if (_now < bot.NextSecond) return;
        bot.NextSecond = _now + 1000;
        Suffer(bot, 1);
        if (bot.Body.IsAlive) Outfit(bot);
    }

    /// <summary>
    /// A minute or two after landing nearly everybody has what a player has by then: a rifle, a shotgun, a helmet,
    /// a spare one, tape and the small things. Whatever the houses round him did not hold he finds now, out of sight.
    /// </summary>
    private void Outfit(RoyaleBot bot)
    {
        if (bot.Outfitted || _now < bot.OutfitAt || bot.TargetVisible || bot.Busy != 0) return;
        // Nobody's helmet or rifle appears out of nothing in front of a player.
        foreach (var human in _humans) if (BotGas.Flat(human.Position, bot.Position) < 60) { bot.OutfitAt = _now + 5000; return; }
        bot.Outfitted = true;
        ref var r = ref bot.Random;
        void Give(int slot, uint item, int spare)
        {
            var arm = BotArm.Of(item);
            bot.Guns[slot] = new() { Item = item, Magazine = arm.Clip, Reserve = Math.Max(spare, _ammo.GetValueOrDefault((bot.Id, arm.Ammo))) };
            _ammo.Remove((bot.Id, arm.Ammo));
        }
        uint liked = LikesAk(bot) ? BotArm.Ak47 : BotArm.Ar15;
        if (!bot.Guns[0].Any || bot.Guns[0].Item == BotArm.Ak47 && liked == BotArm.Ar15) Give(0, liked, 60 + r.Range(61));
        if (!bot.Guns[1].Any) Give(1, BotArm.Pump, 10 + r.Range(15));
        if (bot.Guns[2].Item == 0 && r.Chance(0.55f))
        {
            uint[] some = [BotArm.Recurve, BotArm.Crossbow, BotArm.Magnum, BotArm.Magnum, BotArm.M1911, BotArm.M9, BotArm.Machete];
            Give(2, some[r.Range(some.Length)], 8 + r.Range(20));
        }
        if (!bot.HasHelmet && !r.Chance(0.05f)) Wear(bot, SomeHelmet(bot));
        if (bot.SpareHelmet == 0) bot.SpareHelmet = SomeHelmet(bot);
        bot.Helmets = Math.Max(bot.Helmets, r.Chance(0.25f) ? 0 : 1 + r.Range(2));
        if (bot.Backpack == 0) bot.Backpack = (uint)(2112 + r.Range(6));
        bot.Tape = Math.Max(bot.Tape, 1 + r.Range(2));
        bot.Composite += r.Range(4); bot.Scrap += r.Range(3);
        bot.Bandages = Math.Max(bot.Bandages, 3 + r.Range(5));
        if (r.Chance(0.6f)) bot.Kits = Math.Max(bot.Kits, 1 + r.Range(2));
        if (r.Chance(0.45f)) bot.Frags = Math.Max(bot.Frags, 1 + r.Range(2));
        if (r.Chance(0.2f)) bot.Smokes = Math.Max(bot.Smokes, 1);
        int hand = bot.BestGun(30);
        if (hand != bot.Hand) Draw(bot, hand); else _events.Add(new(BotEventKind.Swap, bot, Item: bot.Held));
        _events.Add(new(BotEventKind.Dress, bot));
    }

    /// <summary>About one in six swears by the AK; everybody else carries the AR.</summary>
    private static bool LikesAk(RoyaleBot bot) => bot.Person.Look % 100 < 16;
    private static uint SomeHelmet(RoyaleBot bot) => bot.Person.Look % 7 == 0 ? 2170u : 2168u;

    private void Suffer(RoyaleBot bot, float seconds)
    {
        if (bot.HealLeft > 0)
        {
            float amount = MathF.Min(bot.HealLeft, 1000 * seconds);
            bot.HealLeft -= amount;
            Mend(bot, (int)amount);
        }
        int damage = (int)(bot.Bleed * MedicalModel.BleedUnitsPerSecondPerState * seconds);
        bool gas = _gas.DamagePerSecond > 0 && _gas.Outside(bot.Position);
        if (gas) damage += (int)(_gas.DamagePerSecond * seconds);
        if (damage > 0 && bot.Body.Damage(damage, _now))
            Kill(bot, gas ? null : Find(bot.HitBy), 0, false);
    }

    private static void Mend(RoyaleBot bot, int units)
    {
        // PracticeTarget only counts down; healing is damage below zero, held at the maximum.
        int room = bot.Body.MaxHealth - bot.Body.Health;
        if (units > 0 && room > 0 && bot.Body.IsAlive) bot.Body.Damage(-Math.Min(units, room), 0);
    }

    private void LookAround(RoyaleBot bot)
    {
        float reach = _rules.SightMetres;
        var candidates = _candidates; candidates.Clear();
        foreach (var human in _humans)
            if (human.Vulnerable && human.Team != bot.Team && Vector3.Distance(human.Position, bot.Position) is var d && d < reach) candidates.Add((d, Of(human)));
        foreach (var other in Around(bot.Position, MathF.Min(reach, 170)))
            if (other.Team != bot.Team) candidates.Add((Vector3.Distance(other.Position, bot.Position), Of(other)));
        candidates.Sort(static (a, b) => a.Far.CompareTo(b.Far));
        bool visible = false;
        float best = float.MinValue; Someone pick = default;
        int rays = 0;
        foreach (var (far, who) in candidates)
        {
            if (rays >= 6) break;
            float off = MathF.Abs(Wrap(Bearing(bot.Position, who.Position) - bot.Look));
            bool known = bot.Awareness.TryGetValue(who.Id, out float aware) && aware >= 1;
            if (off > (known ? 1.75f : 1.05f) && far > 5) { Fade(bot, who.Id); continue; }
            rays++;
            Vector3 chest = who.Position + new Vector3(0, who.Height * 0.8f, 0);
            if (!Sees(bot.Eye, chest)) { Fade(bot, who.Id); continue; }
            // Near, moving, upright, shooting: noticed at once. Far, still and low: maybe not at all.
            float rate = 9f / MathF.Max(1, far * far / 330f);
            rate *= who.Velocity.Length() switch { > 5 => 1.5f, > 1 => 1.1f, _ => 0.5f };
            if (who.Crouched) rate *= 0.55f;
            if (who.Shot) rate *= 4;
            rate *= 1.3f - off * 0.55f;
            rate *= 0.6f + bot.Person.Skill * 0.8f;
            if (_now - bot.UnderFireMs < 4000 && bot.HitBy == who.Id) rate *= 4;
            if (who.Id == bot.Target) rate *= 3;
            bot.Awareness[who.Id] = aware = MathF.Min(1.5f, aware + rate * 0.28f);
            if (aware < 1) continue;
            visible = true;
            float score = -far - (who.Id == bot.Target ? -25 : 0) + (bot.HitBy == who.Id && _now - bot.UnderFireMs < 5000 ? 40 : 0);
            // Two fighting each other, a third in the open: whoever is hurt makes the better target.
            if (who.Bot is { } prey) score += (1 - prey.Body.Health / 10_000f) * 15;
            if (score > best) { best = score; pick = who; }
        }
        if (visible)
        {
            if (bot.Target != pick.Id || !bot.TargetVisible)
            {
                bool again = bot.Target == pick.Id && _now - bot.LastSeenMs < 2500;
                if (bot.Target != pick.Id) bot.SpottedMs = _now;
                // The clock of the trigger finger starts now, at the sight, and is each man's own.
                bot.ReadyToShoot = Math.Max(bot.ReadyToShoot, _now + (long)(bot.Person.Reaction * (again ? 0.35f : 1) * (1.25f - 0.25f * bot.Calm(_now)) + bot.Random.Range(180)));
                if (!again) { bot.DriftYaw = bot.Random.Bell() * 0.07f; bot.DriftPitch = bot.Random.Bell() * 0.03f; }
                bot.NextThink = Math.Min(bot.NextThink, _now + bot.Person.Reaction / 3);
                bot.Burst = 0;
                if (!again) { Say(bot, "spot", 0.22f); CallOut(bot, pick); }
            }
            bot.Target = pick.Id; bot.TargetVisible = true; bot.LastSeen = pick.Position; bot.LastSeenMs = _now;
        }
        else bot.TargetVisible = false;

        if (!visible) Listen(bot);
    }

    /// <summary>"There, by the red house": his squad looks the same way a moment later, and roughly right.</summary>
    private void CallOut(RoyaleBot bot, in Someone who)
    {
        foreach (var mate in _bots)
        {
            if (mate == bot || mate.Team != bot.Team || !mate.Body.IsAlive || mate.Falling || mate.Target != 0) continue;
            float error = Vector3.Distance(who.Position, mate.Position) * 0.12f;
            mate.Target = who.Id; mate.LastSeenMs = _now - 1000;
            mate.LastSeen = who.Position + new Vector3(mate.Random.Bell() * error, 0, mate.Random.Bell() * error);
            mate.NextThink = Math.Min(mate.NextThink, _now + 500 + mate.Random.Range(700));
        }
    }

    private readonly List<(float Far, Someone Who)> _candidates = [];

    private static void Fade(RoyaleBot bot, ulong id)
    {
        if (!bot.Awareness.TryGetValue(id, out float aware)) return;
        if (aware < 0.12f) bot.Awareness.Remove(id); else bot.Awareness[id] = aware - 0.06f;
    }

    private void Listen(RoyaleBot bot)
    {
        // The nearest noise counts, not the first one: a car that comes past, steps behind him.
        float old = bot.Target != 0 ? Vector3.Distance(bot.LastSeen, bot.Position) : 9999, nearest = float.MaxValue; int pick = -1;
        for (int i = 0; i < _noises.Count; i++)
        {
            var noise = _noises[i];
            if (noise.Team == bot.Team || noise.Source == bot.Id) continue;
            float d = Vector3.Distance(noise.At, bot.Position);
            if (d <= noise.Radius && d < nearest) { nearest = d; pick = i; }
        }
        if (pick < 0) return;
        {
            var (at, _, source, _, shot) = _noises[pick];
            float far = nearest;
            // A direction, not a position. Distant fights interest only those who live off them.
            if (shot && far > 90 && bot.Person.Style is not (BotStyle.Rusher or BotStyle.ThirdParty) && !bot.Random.Chance(0.08f)) return;
            // He stays with the one he is after, unless somebody else is suddenly much closer.
            if (bot.Target != 0 && bot.Target != source && _now - bot.LastSeenMs < 3000 && !(far < 50 && far < old * 0.6f)) return;
            float error = far * (shot ? 0.14f : 0.22f);
            bot.Target = source; bot.LastSeenMs = _now - 1500;
            bot.LastSeen = at + new Vector3(bot.Random.Bell() * error, 0, bot.Random.Bell() * error);
            if (far < 45) { bot.Awareness[source] = MathF.Max(bot.Awareness.GetValueOrDefault(source), 0.4f); bot.NextThink = Math.Min(bot.NextThink, _now + 350); }
        }
    }

    // ---- choosing --------------------------------------------------------------------------------

    private void Think(RoyaleBot bot)
    {
        var p = bot.Person;
        bool fighting = bot.TargetVisible;
        bot.NextThink = _now + (fighting ? 250 : 550) + bot.Random.Range(250);
        float health = bot.Body.Health / 10_000f, calm = bot.Calm(_now);
        long unseen = bot.Target == 0 ? long.MaxValue : _now - bot.LastSeenMs;
        bool alarmed = _now - bot.UnderFireMs < 4000 && bot.UnderFireMs != 0;
        if (unseen > (long)(7000 + p.Patience * 14_000) && bot.Target != 0) { bot.Target = 0; unseen = long.MaxValue; }
        float distance = bot.Target == 0 ? 999 : Vector3.Distance(bot.LastSeen, bot.Position);

        // The ring comes first when it has to: leave in time, plus a margin that depends on the man.
        float toRing = BotGas.Flat(bot.Position, _gas.NextCentre) - _gas.NextRadius * 0.92f;
        bool outsideNow = _gas.Outside(bot.Position);
        float need = toRing / 5.2f;
        float gas = outsideNow ? 170 : toRing <= 0 ? 0
            : need + 20 + 40 * (p.Style == BotStyle.EdgeWalker ? 1.6f : 1 - p.Greed * 0.7f) > _gas.SecondsLeft ? 120 : p.Style == BotStyle.EdgeWalker ? 38 : 6;

        Span<float> score = stackalloc float[14];
        score.Clear();
        score[(int)BotAct.Gas] = gas;
        score[(int)BotAct.Roam] = 12;
        bool armed = bot.Armed;
        if (fighting)
        {
            float edge = bot.GearScore + health - 1.1f;
            score[(int)BotAct.Fight] = (armed ? 78 : distance < 7 ? 46 : 8) + p.Boldness * 38 + edge * 14;
            score[(int)BotAct.Flee] = (armed ? 8 : 62) + (1 - p.Boldness) * 48 + (1 - health) * 45 - (distance < 12 && armed ? 40 : 0);
            score[(int)BotAct.Cover] = alarmed ? 45 + p.Skill * 45 + (1 - health) * 45 : 20 + p.Skill * 25;
            // The other one is about to drop: finish it.
            if (Find(bot.Target, out var enemy) && enemy.Bot is { } weak && weak.Body.Health < 4000) score[(int)BotAct.Fight] += 25;
        }
        else if (unseen < 25_000)
        {
            float hunt = p.Style switch { BotStyle.Rusher => 40, BotStyle.ThirdParty or BotStyle.Flanker => 30, BotStyle.Hider or BotStyle.Ambusher => -25, _ => 8 };
            score[(int)BotAct.Search] = armed ? 26 + p.Boldness * 30 + hunt - distance * 0.12f - (1 - health) * 40 : 0;
            if (alarmed) score[(int)BotAct.Cover] = 55 + (1 - health) * 40;
            if (!armed && distance < 40) score[(int)BotAct.Flee] = 58;
            if ((bot.Frags > 0) && distance is > 9 and < 38 && unseen is > 1800 and < 15_000 && _now > bot.NextGrenade)
                score[(int)BotAct.Throw] = 45 + p.Skill * 40;
        }
        bool safe = !fighting && unseen > 2500;
        bool curable = bot.Kits + bot.Bandages > 0 && bot.HealLeft <= 0;
        if (curable && (health < 0.75f || bot.Bleed > 0) && !fighting)
            score[(int)BotAct.Heal] = 48 + (1 - health) * 70 + (bot.Bleed > 0 ? 25 : 0) - (alarmed ? 25 : 0);
        if (safe && !bot.HasArmour && MayCraft(bot)) score[(int)BotAct.Craft] = 66;

        if (safe && Driver(bot) && (armed || gas > 60) && !_smokes.Any(s => BotGas.Flat(s.At, bot.Position) < 5))
        {
            if (bot.Car is null && WantsCar(bot, out var car)) { bot.Car = car; bot.CarUntil = _now + 25_000; }
            if (bot.Car is not null) { if (_now > bot.CarUntil) bot.Car = null; else score[(int)BotAct.Drive] = 96; }
        }
        float wanted = 0;
        if (!fighting && (unseen > 5000 || !armed)) wanted = ChooseLoot(bot);
        score[(int)BotAct.Loot] = wanted;
        if (fighting && !armed) { score[(int)BotAct.Loot] = wanted = ChooseLoot(bot, 14, gunsOnly: true) * 1.4f; }
        if (p.Style is BotStyle.Hider or BotStyle.Ambusher && safe && bot.GearScore > 1.2f && toRing <= 0) score[(int)BotAct.Camp] = 52 + p.Patience * 20;
        if (Leader(bot) is { } leader && !fighting)
        {
            float gap = BotGas.Flat(leader, bot.Position);
            if (gap > 22) score[(int)BotAct.Follow] = MathF.Min(115, 45 + gap);
            else if (_humans.Any(h => h.Team == bot.Team && h.InVehicle && h.Velocity.Length() < 4 && BotGas.Flat(h.Position, bot.Position) < 22)) score[(int)BotAct.Follow] = 105;
        }

        if (!fighting && !alarmed && safe && gas < 60 && health > 0.6f && Leader(bot) is null && Drawn(bot))
        {
            // On the way to the noise: closer and closer, then he looks for whoever is left.
            if (bot.Target == 0) { bot.LastSeen = bot.Lure!.Value; bot.LastSeenMs = _now - 5000; }
            score[(int)BotAct.Search] = MathF.Max(score[(int)BotAct.Search], 74);
        }
        else if (fighting || alarmed) bot.Lure = null;

        if (_now < bot.ShockUntil)
        {
            foreach (var plan in (ReadOnlySpan<BotAct>)[BotAct.Loot, BotAct.Roam, BotAct.Drive, BotAct.Follow, BotAct.Craft, BotAct.Camp, BotAct.Heal]) score[(int)plan] = 0;
            if (!outsideNow) score[(int)BotAct.Gas] *= 0.25f;
            var then = bot.Shock switch { BotShock.Cover => BotAct.Cover, BotShock.Panic => BotAct.Flee, _ => fighting && armed ? BotAct.Fight : BotAct.Search };
            score[(int)then] = MathF.Max(score[(int)then], 60) + 60;
        }

        // Changing one's mind costs something, so nobody dithers between two equal ideas.
        if (bot.Act != BotAct.Idle) score[(int)bot.Act] += 9;
        var act = BotAct.Roam; float top = float.MinValue;
        for (int i = 1; i < score.Length; i++)
        {
            float value = score[i] <= 0 ? score[i] : score[i] + bot.Random.Bell() * (1 - calm) * 14;
            if (value > top) { top = value; act = (BotAct)i; }
        }
        if (act != bot.Act) { bot.Act = act; bot.ActSince = _now; bot.Goal = null; bot.Path = null; bot.Detour = null; bot.Detours = 0; if (act != BotAct.Loot) bot.Wanted = null; }
        Aim(bot, act, distance);
    }

    /// <summary>Turns the choice into a place to go.</summary>
    private void Aim(RoyaleBot bot, BotAct act, float distance)
    {
        switch (act)
        {
            case BotAct.Loot when bot.Wanted is { } loot: bot.Goal = loot.At; break;
            case BotAct.Gas:
                if (bot.Goal is not { } ring || BotGas.Flat(ring, _gas.NextCentre) > _gas.NextRadius * 0.95f) bot.Goal = InRing(bot, 0.55f, 0.9f);
                break;
            case BotAct.Roam:
                if (bot.Goal is not { } far || BotGas.Flat(far, bot.Position) < 6) bot.Goal = Somewhere(bot);
                break;
            case BotAct.Search: bot.Goal = bot.Target == 0 && bot.Lure is { } noise ? noise : bot.LastSeen; break;
            case BotAct.Cover or BotAct.Flee or BotAct.Heal:
                if (bot.Goal is null || _now - bot.ActSince > 5000 && act != BotAct.Heal && bot.TargetVisible)
                {
                    bot.Goal = Hide(bot, act == BotAct.Flee ? 28 : 13) ?? (act == BotAct.Flee || bot.TargetVisible ? AwayFrom(bot) : bot.Position);
                    bot.ActSince = _now;
                }
                break;
            case BotAct.Camp: bot.Goal ??= Hide(bot, 12) ?? bot.Position; break;
            case BotAct.Follow when Leader(bot) is { } leader:
                float angle = bot.StyleShift * MathF.Tau;
                bot.Goal = leader + new Vector3(MathF.Sin(angle) * 6, 0, MathF.Cos(angle) * 6);
                break;
            case BotAct.Drive when bot.Car is { } car: bot.Goal = car.Position; break;
            case BotAct.Fight or BotAct.Throw or BotAct.Craft: break;
        }
    }

    /// <summary>The real player of his squad, or else its first living bot.</summary>
    private Vector3? Leader(RoyaleBot bot)
    {
        foreach (var human in _humans) if (human.Team == bot.Team && human.Vulnerable) return human.Position;
        if (!_squads) return null;
        foreach (var other in _bots) if (other.Team == bot.Team && other.Body.IsAlive && !other.Falling) return other == bot ? null : other.Position;
        return null;
    }

    private bool _squads;
    public bool Squads { set => _squads = value; }

    private Vector3 InRing(RoyaleBot bot, float low, float high)
    {
        // The near side of the next ring, not its centre: that is where people really arrive.
        float angle = Bearing(_gas.NextCentre, bot.Position) + bot.Random.Bell() * 0.45f;
        float r = _gas.NextRadius * MathF.Min(0.92f, bot.Random.Between(low, high));
        return Ground(_gas.NextCentre + new Vector3(MathF.Sin(angle) * r, 0, MathF.Cos(angle) * r), bot.Position.Y);
    }

    private Vector3 Somewhere(RoyaleBot bot)
    {
        float angle = bot.Random.Unit() * MathF.Tau, r = bot.Random.Between(40, 160);
        Vector3 at = bot.Position + new Vector3(MathF.Sin(angle) * r, 0, MathF.Cos(angle) * r);
        if (_gas.NextRadius < 1e6f && BotGas.Flat(at, _gas.NextCentre) > _gas.NextRadius) return InRing(bot, 0.3f, 0.9f);
        at.X = Math.Clamp(at.X, -4000, 4000); at.Z = Math.Clamp(at.Z, -4000, 4000);
        return Ground(at, bot.Position.Y);
    }

    private Vector3 Ground(Vector3 at, float y) => at with { Y = _map.Terrain(at.X, at.Z) ?? y };

    private Vector3 AwayFrom(RoyaleBot bot)
    {
        float back = Bearing(bot.LastSeen, bot.Position) + bot.Random.Bell() * 0.4f;
        return Ground(bot.Position + new Vector3(MathF.Sin(back) * 35, 0, MathF.Cos(back) * 35), bot.Position.Y);
    }

    /// <summary>The nearest standing place the enemy cannot see.</summary>
    private Vector3? Hide(RoyaleBot bot, float radius)
    {
        Vector3 enemy = bot.Target == 0 ? bot.HitFrom : bot.LastSeen;
        Vector3 eye = enemy + Vector3.UnitY * 1.6f;
        Vector3? best = null; float worth = float.MaxValue;
        float turn = bot.Random.Unit() * MathF.Tau;
        for (int n = 0; n < 22; n++)
        {
            float r = 1.5f + radius * MathF.Sqrt((n + 0.5f) / 22), a = turn + n * 2.4f;
            float x = bot.Position.X + MathF.Sin(a) * r, z = bot.Position.Z + MathF.Cos(a) * r;
            if (_map.Floor(x, z, bot.Position.Y) is not float y) continue;
            Vector3 at = new(x, y, z);
            if (_map.CanSee(eye, at + Vector3.UnitY * 1.1f)) continue;
            // Prefer a wall one can peek around over a long run.
            float cost = r + (_map.CanSee(eye, at + Vector3.UnitY * 1.75f) ? -4 : 0) + (BotGas.Flat(at, enemy) < 8 ? 9 : 0);
            if (cost < worth) { worth = cost; best = at; }
        }
        return best;
    }

    // ---- wanting things ----------------------------------------------------------------------------

    private float ChooseLoot(RoyaleBot bot, float radius = 0, bool gunsOnly = false)
    {
        if (radius == 0) radius = bot.Armed ? 28 + bot.Person.Greed * 22 : 60;
        if (bot.Wanted is { } held && !gunsOnly && _now - bot.ActSince < 20_000 && Want(bot, held) is > 0 and var still)
            return Pull(bot, held, still);
        _found.Clear();
        _loot.Near(bot.Position, radius, _found);
        float best = 0; BotLoot? pick = null;
        foreach (var loot in _found)
        {
            if (bot.Ignored.TryGetValue(loot.Key, out long until) && until > _now) continue;
            float want = Want(bot, loot);
            if (want <= 0 || gunsOnly && BotArm.Of(loot.Item).Kind <= ArmKind.Melee) continue;
            float pull = Pull(bot, loot, want);
            if (pull > best) { best = pull; pick = loot; }
        }
        bot.Wanted = pick;
        return best;
    }

    private float Pull(RoyaleBot bot, in BotLoot loot, float want) =>
        18 + want * (0.55f + bot.Person.Greed * 0.35f) - Vector3.Distance(loot.At, bot.Position) * 0.55f - MathF.Abs(loot.At.Y - bot.Position.Y) * 1.5f
        - (_gas.NextRadius < 1e6f && BotGas.Flat(loot.At, _gas.NextCentre) > _gas.NextRadius && _gas.SecondsLeft < 60 ? 40 : 0);

    public static int MaxHelmets(RoyaleBot bot) =>
        bot.Person.Skill < 0.22f ? (bot.StyleShift < 0.5f ? 0 : 1) : bot.MilitaryPack ? 2 + (bot.StyleShift < 0.5f ? 1 : 0) : 1 + (bot.StyleShift < 0.4f ? 1 : 0);

    /// <summary>What one thing is worth to this bot now, 0..110.</summary>
    public float Want(RoyaleBot bot, in BotLoot loot)
    {
        if (loot.Bag) return 62;
        uint item = BotArm.Canonical(loot.Item);
        var arm = BotArm.Of(item);
        bool ak = LikesAk(bot);
        if (arm.Kind == ArmKind.Sniper) return bot.Id == Sniper && bot.Guns[0].Item != item ? 110 : 0;
        if (arm.Kind == ArmKind.Rifle)
        {
            if (!bot.Guns[0].Any) return item == BotArm.Ar15 || ak ? 100 : 60;      // an AK only until he finds his AR
            if (BotArm.Of(bot.Guns[0].Item).Kind != ArmKind.Rifle) return 0;
            uint liked = ak ? BotArm.Ak47 : BotArm.Ar15;
            return item == liked && bot.Guns[0].Item != liked ? 66 : 0;
        }
        if (arm.Kind == ArmKind.Shotgun) return bot.Guns[1].Any ? 0 : 92;
        if (arm.Kind is ArmKind.Pistol or ArmKind.Bow or ArmKind.Melee)
            // With a rifle in hand the third place is for fun: a bow, a magnum.
            return arm.Worth <= BotArm.Of(bot.Guns[2].Item).Worth ? 0 : !bot.Guns[0].Any ? arm.Worth + 22 : arm.Kind != ArmKind.Melee && !bot.Guns[2].Any ? 24 : 0;
        if (bot.Guns.Any(g => g.Any && BotArm.Of(g.Item).Ammo == item))
        {
            int reserve = bot.Guns.Where(g => BotArm.Of(g.Item).Ammo == item).Sum(g => g.Reserve);
            int plenty = item == AmmoTypes.ShotgunShellItemDefinitionId ? 24 : 120;
            return reserve >= plenty ? 0 : 58 - 45f * reserve / plenty;
        }
        if (ArmourModel.IsHelmet(item)) return !bot.HasHelmet ? (bot.Person.Skill < 0.2f && bot.StyleShift > 0.7f ? 12 : 88) : bot.Helmets < MaxHelmets(bot) ? 34 : bot.Scrap < 2 && !bot.HasArmour ? 22 : 0;
        if (ArmourModel.TierOf(item) == ArmourTier.Laminated) return bot.HasArmour ? 0 : 80;
        if (IsPack(item, out bool military)) return bot.Backpack == 0 ? 56 : military && !bot.MilitaryPack ? 48 : bot.Composite < 4 && !bot.HasArmour ? 20 : 0;
        var tier = Footwear.TierFor(item);
        if (tier != FootwearTier.Barefoot) return ShoeWorth(bot, tier) > ShoeWorth(bot, bot.ShoeTier) ? 30 : bot.Composite < 4 && !bot.HasArmour ? 18 : 0;
        return item switch
        {
            2424 => bot.Kits < 3 ? 46 - bot.Kits * 8 : 0,
            2423 => bot.Bandages < 8 ? 24 : 0,
            134 => bot.Tape < 2 ? 26 : 0,
            65 => bot.Frags < 3 ? 24 : 0,
            2236 => bot.Smokes < 1 ? 14 : 0,
            _ => 0,
        };
    }

    public static bool IsPack(uint item, out bool military)
    {
        military = item is >= 2119 and <= 2124;
        return military || item is >= 2111 and <= 2118;
    }

    private static int ShoeWorth(RoyaleBot bot, FootwearTier tier) => tier switch
    {
        FootwearTier.Fast => 3,
        FootwearTier.Sturdy => bot.Person.Shoes == "boots" ? 4 : 2,
        FootwearTier.Stealth => bot.Person.Shoes == "quiet" ? 4 : 1,
        _ => 0,
    };

    private void PickUp(RoyaleBot bot, in BotLoot loot)
    {
        var got = _loot.Take(loot, item => WantsFromBag(bot, item));
        if (loot.Bag) bot.Ignored[loot.Key] = _now + 600_000;
        if (got.Count == 0) { bot.Ignored[loot.Key] = _now + 60_000; return; }
        bool dress = false;
        foreach (var (item, count) in got) dress |= Stow(bot, item, count);
        if (dress) _events.Add(new(BotEventKind.Dress, bot));
        if (bot.Ignored.Count > 60) bot.Ignored.Clear();
    }

    private bool WantsFromBag(RoyaleBot bot, uint item) => Want(bot, new(item, item, 1, bot.Position)) > 0
        || item is 3500 && bot.Composite < 4 || item is 3499 && bot.Scrap < 2;

    /// <summary>Puts a found thing where it belongs. True when it changes how he looks.</summary>
    public bool Stow(RoyaleBot bot, uint item, uint count)
    {
        item = BotArm.Canonical(item);
        var arm = BotArm.Of(item);
        if (arm.Kind != ArmKind.None)
        {
            int slot = arm.Kind == ArmKind.Shotgun ? 1 : arm.Kind is ArmKind.Rifle or ArmKind.Sniper ? 0 : 2;
            if (arm.Kind == ArmKind.Sniper && bot.Id != Sniper) return false;
            if (bot.Guns[slot].Item == item || bot.Guns[slot].Any && BotArm.Of(bot.Guns[slot].Item).Worth >= arm.Worth && Want(bot, new(item, item, 1, default)) <= 0) return false;
            bot.Guns[slot] = new() { Item = item, Magazine = arm.Clip, Reserve = _ammo.GetValueOrDefault((bot.Id, arm.Ammo)) };
            _ammo.Remove((bot.Id, arm.Ammo));
            Draw(bot, bot.BestGun(30));
            return true;
        }
        for (int i = 0; i < 3; i++)
            if (bot.Guns[i].Any && BotArm.Of(bot.Guns[i].Item).Ammo == item && item != 0) { bot.Guns[i].Reserve += (int)count; return false; }
        if (ArmourModel.IsHelmet(item))
        {
            if (!bot.HasHelmet) { Wear(bot, item); return true; }
            if (bot.Helmets < MaxHelmets(bot)) { bot.Helmets++; bot.SpareHelmet = item; } else bot.Scrap += 2;
            return false;
        }
        if (ArmourModel.TierOf(item) != ArmourTier.None)
        {
            if (bot.HasArmour) return false;
            bot.Body.BodyArmourItemId = item; bot.Body.Armour.Wearing(item);
            return true;
        }
        if (IsPack(item, out bool military))
        {
            if (bot.Backpack == 0 || military && !bot.MilitaryPack)
            {
                if (bot.Backpack != 0) bot.Composite += 2;       // the old one is cut up
                bot.Backpack = item; bot.MilitaryPack = military;
                return true;
            }
            bot.Composite += 2;
            return false;
        }
        var tier = Footwear.TierFor(item);
        if (tier != FootwearTier.Barefoot)
        {
            if (ShoeWorth(bot, tier) <= ShoeWorth(bot, bot.ShoeTier)) { bot.Composite += 2; return false; }
            if (bot.ShoeTier != FootwearTier.Barefoot) bot.Composite += 2;
            bot.Shoes = item;
            return true;
        }
        switch (item)
        {
            case 2424: bot.Kits += (int)count; break;
            case 2423: bot.Bandages += (int)count; break;
            case 134: bot.Tape += (int)count; break;
            case 3500: bot.Composite += (int)count; break;
            case 3499: bot.Scrap += (int)count; break;
            case 65: bot.Frags += (int)count; break;
            case 2236: bot.Smokes += (int)count; break;
            // Ammunition for a gun he has not found yet stays in the pack.
            default: if (count > 1 || item is 1429 or 2325 or 1511) { var key = (bot.Id, item); _ammo[key] = _ammo.GetValueOrDefault(key) + (int)count; } break;
        }
        return false;
    }

    private readonly Dictionary<(ulong Bot, uint Ammo), int> _ammo = [];

    private static void Wear(RoyaleBot bot, uint helmet)
    {
        bot.Body.HelmetItemId = helmet;
        bot.Body.Armour.WearingHelmet(helmet);
        bot.Body.Armour.HelmetIntact = true;
    }

    // ---- hands -----------------------------------------------------------------------------------

    private void Draw(RoyaleBot bot, int hand)
    {
        if (bot.Hand == hand) return;
        Release(bot);
        if (bot.Busy == 1 || bot.Throwing) Interrupt(bot);
        bot.Hand = hand;
        bot.ReadyToShoot = Math.Max(bot.ReadyToShoot, _now + 550);
        _events.Add(new(BotEventKind.Swap, bot, Item: bot.Held));
    }

    private void Start(RoyaleBot bot, int what, int ms)
    {
        Release(bot);
        bot.Busy = what; bot.BusyUntil = _now + ms;
    }

    private void Interrupt(RoyaleBot bot)
    {
        if (bot.Busy == 1) _events.Add(new(BotEventKind.ReloadEnd, bot));
        if (bot.Busy == 2) _events.Add(new(BotEventKind.HealEnd, bot));
        bool grenade = bot.Throwing;
        bot.Busy = 0;
        if (grenade) _events.Add(new(BotEventKind.Swap, bot, Item: bot.Held));
    }

    private void Finish(RoyaleBot bot)
    {
        int what = bot.Busy; bot.Busy = 0;
        switch (what)
        {
            case 1:
                ref BotGun gun = ref bot.Guns[bot.Hand];
                var arm = BotArm.Of(gun.Item);
                int add = Math.Min(arm.ShellByShell ? 1 : arm.Clip - gun.Magazine, gun.Reserve);
                gun.Magazine += Math.Max(0, add); gun.Reserve -= Math.Max(0, add);
                if (arm.ShellByShell && gun.Magazine < arm.Clip && gun.Reserve > 0 && !(bot.TargetVisible && gun.Magazine >= 2)) { Start(bot, 1, arm.ReloadMs); return; }
                _events.Add(new(BotEventKind.ReloadEnd, bot));
                break;
            case 2:
                if (bot.Kits > 0 && (bot.Body.Health < 7000 || bot.Bandages == 0)) { bot.Kits--; bot.HealLeft = 6000; }
                else if (bot.Bandages > 0) { bot.Bandages--; Mend(bot, 300); bot.HealLeft = MathF.Max(bot.HealLeft, 1000); }
                bot.Bleed = 0;
                _events.Add(new(BotEventKind.HealEnd, bot));
                break;
            case 3 when bot.Wanted is { } loot: bot.Wanted = null; PickUp(bot, loot); bot.NextThink = Math.Min(bot.NextThink, _now + 150); break;
            case 4:
                bot.Tape--; bot.Composite -= 4; bot.Scrap -= 2;
                bot.Body.BodyArmourItemId = 2204; bot.Body.Armour.Wearing(2204);
                _events.Add(new(BotEventKind.Dress, bot));
                break;
            case 5: Start(bot, 6, Generated.Rulings.Throwables.ThrowWindupMs); _events.Add(new(BotEventKind.Throw, bot, bot.LastSeen, Item: 65)); break;
            case 6: Start(bot, 7, 750); LetGo(bot); break;
            case 7:
                bot.ReadyToShoot = Math.Max(bot.ReadyToShoot, _now + 550);
                _events.Add(new(BotEventKind.Swap, bot, Item: bot.Held));
                break;
        }
    }

    private void Reload(RoyaleBot bot)
    {
        ref BotGun gun = ref bot.Guns[bot.Hand];
        var arm = BotArm.Of(gun.Item);
        if (bot.Busy != 0 || !gun.Any || arm.Clip == 0 || gun.Reserve <= 0 || gun.Magazine >= arm.Clip) return;
        Start(bot, 1, arm.ReloadMs);
        _events.Add(new(BotEventKind.Reload, bot, Item: gun.Item));
    }
}
