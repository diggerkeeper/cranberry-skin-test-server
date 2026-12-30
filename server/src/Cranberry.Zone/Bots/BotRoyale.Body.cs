using System.Numerics;
using Cranberry.Zone.Combat;
using Cranberry.Zone.Movement;

namespace Cranberry.Zone.Bots;

public sealed partial class BotRoyale
{
    // ---- doing ------------------------------------------------------------------------------------

    private void Do(RoyaleBot bot, float dt, bool late)
    {
        bool stay = bot.Busy is 2 or 3 or 4;
        bool crouch = false, sprint = false;
        float? face = null;
        Vector3? to = bot.Goal;
        Someone enemy = default;
        bool known = bot.Target != 0 && Find(bot.Target, out enemy);
        if (bot.Target != 0 && !known) { bot.Target = 0; bot.TargetVisible = false; bot.NextThink = _now; }
        float distance = known ? Vector3.Distance(enemy.Position, bot.Position) : 999;
        float gap = to is { } goal ? BotGas.Flat(goal, bot.Position) : 0;
        bool arrived = gap < (bot.Act == BotAct.Loot ? 1.1f : 1.4f);
        var gun = bot.Guns[bot.Hand];

        // An empty magazine and nobody in sight, or behind cover: reload. Nervous people forget until it clicks.
        if (bot.Busy == 0 && gun.Any && bot.Arm.Clip > 1 && !bot.TargetVisible && gun.Magazine < bot.Arm.Clip * (0.35f + bot.Person.Skill * 0.5f)
            && _now - bot.LastSeenMs > 600) Reload(bot);
        if (!bot.HasHelmet && bot.Helmets > 0 && !bot.TargetVisible && bot.Busy == 0)
        {
            bot.Helmets--; Wear(bot, bot.SpareHelmet); _events.Add(new(BotEventKind.Dress, bot));
        }

        switch (bot.Act)
        {
            case BotAct.Fight when known && bot.TargetVisible:
                (to, crouch, sprint) = Footwork(bot, enemy, distance);
                face = bot.Look;
                break;
            case BotAct.Fight or BotAct.Search:
                to = bot.Target == 0 && bot.Lure is { } noise ? noise : bot.LastSeen; sprint = gap > 30;
                if (bot.Act == BotAct.Search && arrived)
                {
                    // Nothing here. Look round once, then let it go.
                    face = bot.Look + dt * 2.2f;
                    if (_now - bot.LastSeenMs > 4000 + bot.Person.Patience * 6000) { bot.Target = 0; bot.NextThink = _now; }
                    to = null;
                }
                break;
            case BotAct.Cover:
                sprint = !arrived; crouch = arrived && bot.Person.Skill > 0.25f;
                if (arrived)
                {
                    to = null; face = Bearing(bot.Position, bot.LastSeen);
                    // Peek: up for a look and a few shots, down again; the better the player, the more irregular.
                    float beat = 1500 + bot.StyleShift * 1200 + (bot.Person.Skill > 0.6f ? bot.Random.Range(500) : 0);
                    if ((_now - bot.ActSince) % (long)(beat * 2) < beat) { crouch = false; if (bot.Person.Skill > 0.35f) to = Peek(bot); }
                }
                break;
            case BotAct.Heal:
                sprint = !arrived;
                if (arrived)
                {
                    to = null; crouch = true;
                    if (bot.Busy == 0) { Start(bot, 2, bot.Kits > 0 && (bot.Body.Health < 7000 || bot.Bandages == 0) ? 5000 : 3000); _events.Add(new(BotEventKind.Heal, bot)); }
                }
                break;
            case BotAct.Flee: sprint = true; if (arrived) { bot.Goal = null; bot.NextThink = _now; } break;
            case BotAct.Loot when bot.Wanted is { } loot:
                sprint = gap > 7;
                if (arrived && MathF.Abs(loot.At.Y - bot.Position.Y) < 2.2f)
                {
                    to = null; crouch = true;
                    if (bot.Busy == 0) { Start(bot, 3, loot.Bag ? 1800 + bot.Random.Range(1500) : 350 + bot.Random.Range(500)); _events.Add(new(BotEventKind.Pickup, bot, loot.At)); }
                }
                else if (arrived) { bot.Ignored[loot.Key] = _now + 120_000; bot.Wanted = null; bot.NextThink = _now; }
                break;
            case BotAct.Craft:
                to = null; crouch = true;
                if (bot.Busy == 0) { if (MayCraft(bot)) Start(bot, 4, 5000); else bot.NextThink = _now; }
                break;
            case BotAct.Throw:
                to = null; face = Bearing(bot.Position, bot.LastSeen);
                if (MathF.Abs(Wrap(face.Value - bot.Look)) < 0.15f) Throw(bot);
                break;
            case BotAct.Camp:
                if (arrived) { to = null; crouch = bot.StyleShift < 0.8f; face = bot.Look + MathF.Sin(_now / 2600f + bot.StyleShift * 9) * dt * 0.7f; }
                break;
            case BotAct.Drive:
                sprint = gap > 7;
                if (gap < 3.4f) { if (bot.Car is { } car && Board(bot, car)) { bot.Car = null; return; } bot.Car = null; bot.NextThink = _now; }
                break;
            case BotAct.Gas: sprint = true; if (arrived) { bot.Goal = null; bot.NextThink = _now; } break;
            case BotAct.Follow when gap < 14 && GetIn(bot): return;
            case BotAct.Follow: sprint = gap > 9; if (gap < 3) to = null; break;
            default: sprint = gap > 25 && bot.Person.Patience < 0.75f; if (arrived) { bot.Goal = null; bot.NextThink = Math.Min(bot.NextThink, _now + 400); } break;
        }

        if (_now < bot.ShockUntil && !bot.TargetVisible && !stay) (to, face, sprint, crouch) = Startled(bot, to, face, sprint, crouch);
        if (stay) to = null;
        // Who runs for it looks where he runs, not over his shoulder.
        bool faces = bot.TargetVisible && known && (bot.Act is BotAct.Fight or BotAct.Search or BotAct.Camp or BotAct.Follow or BotAct.Throw || bot.Act == BotAct.Cover && arrived);
        if (faces) TakeAim(bot, enemy, distance, dt);
        else
        {
            // Without a target people keep turning their heads, some of them all the way round.
            if (_now > bot.NextGlance) { bot.NextGlance = _now + 900 + bot.Random.Range(2600); bot.Glance = bot.Random.Bell() * (0.75f + bot.Person.Skill * 0.6f); }
            float look = face ?? bot.Heading + bot.Glance;
            // The glance of a sprinter stays near the way he runs.
            if (face is null && bot.Sprinting) look = bot.Heading + Math.Clamp(bot.Glance, -0.4f, 0.4f);
            bool startled = _now - bot.UnderFireMs < 1500 && bot.UnderFireMs != 0;
            bot.Look = bot.Mouse.Step(bot.Look, look, dt, startled ? 3.4f + bot.Person.Skill : 2.1f + bot.Person.Skill * 0.9f, startled ? 16 : 8, 3.5f);
            bot.Pitch *= 0.8f;
        }
        Move(bot, to, crouch, sprint, dt, late);
        // Sights up while there is somebody to shoot at, and a little longer; down again for a sprint or a reload.
        bool gunned = bot.Held != 0 && bot.Arm.Kind > ArmKind.Melee;
        if (gunned && faces && !bot.RunLeg && bot.Busy == 0 && _now > bot.ReadyToShoot - 450) bot.SightsUntil = _now + 400;
        uint stance = bot.Sprinting ? 0u : gunned && bot.Busy == 0 && bot.JumpMs <= 0 && _now < bot.SightsUntil && bot.Speed <= AimSpeed + 0.7f ? 2u : 1u;
        if (stance != bot.Stance) { bot.Stance = stance; _events.Add(new(BotEventKind.Stance, bot)); }
        if (faces) Trigger(bot, enemy, distance);
        if (bot.Pulled && _now >= bot.PulledUntil) Release(bot);
    }

    /// <summary>Which way to step: not into a wall or off an edge, and when it hurts rather behind something.</summary>
    private void PickSide(RoyaleBot bot, in Someone enemy, float distance)
    {
        Vector3 here = bot.Position with { Y = bot.FloorY };
        float ahead = Bearing(here, enemy.Position);
        bool Free(float side, out Vector3 end)
        {
            float way = ahead + 1.3f * side;
            return _map.CanWalk(here, here + new Vector3(MathF.Sin(way), 0, MathF.Cos(way)) * 2.2f, out end);
        }
        bool same = Free(bot.Side, out var one), other = Free(-bot.Side, out var two);
        if (!same && other) { bot.Side = -bot.Side; return; }
        if (!same || !other) return;
        // Both free. Somebody who knows the game uses the corner he has beside him.
        float hurt = 1 - bot.Body.Health / 10_000f;
        if (distance < 8 || !bot.Random.Chance(bot.Person.Skill * 0.5f + hurt * 0.5f)) return;
        Vector3 eye = enemy.Position + new Vector3(0, enemy.Height * 0.9f, 0), chest = new(0, 1.2f, 0);
        bool hidden = !_map.CanSee(eye, one + chest);
        if (!hidden && !_map.CanSee(eye, two + chest)) { bot.Side = -bot.Side; hidden = true; }
        if (hidden) { bot.RunLeg = true; bot.LegUntil = _now + 450 + bot.Random.Range(500); }
    }

    /// <summary>Hit, and the shooter not in sight yet.</summary>
    private (Vector3? To, float? Face, bool Sprint, bool Crouch) Startled(RoyaleBot bot, Vector3? to, float? face, bool sprint, bool crouch)
    {
        float there = Bearing(bot.Position, bot.LastSeen);
        if (bot.Shock is BotShock.Cover or BotShock.Panic)
        {
            // A beginner stands there for a moment before he runs.
            if (bot.Shock == BotShock.Panic && bot.ShockUntil - _now > 3200 && bot.Person.Skill < 0.4f) return (null, face, false, false);
            return (to, face, true, false);
        }
        if (_now > bot.ShockTurn)
        {
            bool dodge = bot.Shock == BotShock.Dodge;
            bot.ShockTurn = _now + (dodge ? 420 + bot.Random.Range(520) : 500 + bot.Random.Range(700));
            // Across the line of fire, now to one side and now to the other, not in even steps.
            bot.Side = bot.Side > 0 ? -1 : 1;
            if (bot.Random.Chance(0.25f)) bot.Side = -bot.Side;
            bot.ShockYaw = there + bot.Side * bot.Random.Between(1.1f, dodge ? 2.3f : 1.8f);
            if (dodge && bot.JumpMs <= 0 && bot.Random.Chance(0.12f + bot.Person.Skill * 0.25f)) bot.JumpMs = 700;
        }
        Vector3 step = Ground(bot.Position + new Vector3(MathF.Sin(bot.ShockYaw), 0, MathF.Cos(bot.ShockYaw)) * 5, bot.Position.Y);
        // Turning on the shooter he keeps moving sideways and looks where it came from.
        return bot.Shock == BotShock.Dodge ? (step, null, true, false) : (step, there, false, false);
    }

    /// <summary>Close in, keep off, circle, stop, crouch: a new leg every half to one and a half seconds.</summary>
    private (Vector3? To, bool Crouch, bool Sprint) Footwork(RoyaleBot bot, in Someone enemy, float distance)
    {
        var arm = bot.Arm;
        float want = arm.Kind switch { ArmKind.Shotgun => 4, ArmKind.Melee or ArmKind.None => 0.8f, ArmKind.Sniper => 90, ArmKind.Rifle => 32, _ => 20 };
        if (bot.Guns[1].Usable && distance < 22 && bot.Person.Boldness > 0.55f) want = 5;
        if (_now > bot.LegUntil)
        {
            bot.Side = bot.Random.Chance(0.62f) ? -bot.Side : bot.Side;
            float moves = bot.Person.Moves;
            // Low ranks stand still to shoot, high ranks hardly ever do.
            bool stand = bot.Random.Chance(0.62f - moves * 0.55f) && distance > 7;
            bot.LegUntil = _now + (long)(stand ? 700 + bot.Random.Range(900) : 350 + bot.Random.Range(700) + (1 - moves) * 500);
            if (stand) bot.Side = MathF.Sign(bot.Side) * 0.01f; else if (MathF.Abs(bot.Side) < 0.5f) bot.Side = bot.Random.Chance(0.5f) ? 1 : -1;
            // Between two strings he changes place at a run; nobody shoots while he does.
            bot.RunLeg = !stand && distance > 9 && bot.Random.Chance(0.22f + moves * 0.2f + (_now - bot.UnderFireMs < 1500 && bot.UnderFireMs != 0 ? 0.25f : 0));
            if (bot.RunLeg) bot.LegUntil = _now + 600 + bot.Random.Range(800);
            bot.StuckCount = 0;
            if (!stand) PickSide(bot, enemy, distance);
            if (moves > 0.7f && bot.Random.Chance(0.1f) && bot.JumpMs <= 0) bot.JumpMs = 700;
        }
        bool still = MathF.Abs(bot.Side) < 0.5f;
        bool crouch = still && distance > 18 && bot.Person.Skill > 0.3f && ((int)(bot.LegUntil / 97) & 1) == 0;
        if (still && MathF.Abs(distance - want) < want * 0.7f + 6) return (null, crouch, false);
        float ahead = Bearing(bot.Position, enemy.Position);
        // Never more than ninety degrees off the aim, so the body does not have to run backwards.
        float turn = distance > want * 1.5f + 4 ? 0.55f : distance < want * 0.5f ? 1.55f : 1.3f;
        float way = ahead + turn * (bot.Side >= 0 ? 1 : -1);
        if (arm.Kind is ArmKind.Melee or ArmKind.None) way = ahead;
        return (bot.Position + new Vector3(MathF.Sin(way), 0, MathF.Cos(way)) * 5, false, arm.Kind is ArmKind.Melee or ArmKind.None && distance > 4);
    }

    private Vector3? Peek(RoyaleBot bot)
    {
        float side = Bearing(bot.Position, bot.LastSeen) + MathF.PI / 2 * MathF.Sign(bot.Side);
        return bot.Position + new Vector3(MathF.Sin(side), 0, MathF.Cos(side)) * 1.2f;
    }

    // ---- aiming and shooting ------------------------------------------------------------------------

    /// <summary>The sights chase the target with a lag, wander, and climb with every shot.</summary>
    private void TakeAim(RoyaleBot bot, in Someone enemy, float distance, float dt)
    {
        float skill = bot.Person.Skill, calm = bot.Calm(_now);
        // He aims at where the target was a moment ago, corrected by as much lead as he can judge.
        float lag = 0.24f - 0.16f * skill;
        Vector3 seen = enemy.Position - enemy.Velocity * lag * (1 - skill * 0.55f);
        float up = bot.Arm.Kind == ArmKind.Shotgun && distance < 9 ? enemy.Height - 0.2f
            : AimsAtTheHead(bot) && distance < 60 ? enemy.Height - 0.28f : enemy.Height * 0.68f;
        Vector3 aim = seen + new Vector3(0, up, 0);
        float yaw = Bearing(bot.Position, aim), pitch = MathF.Atan2(aim.Y - bot.Eye.Y, MathF.Max(0.5f, BotGas.Flat(aim, bot.Position)));
        // A slow wander around the point of aim; it settles while the target stays in view.
        float settled = Math.Clamp((_now - bot.SpottedMs) / 1600f, 0, 1);
        float sigma = (0.030f - 0.0245f * skill) * (1.7f - 0.7f * settled) * (1.6f - 0.6f * calm) * (bot.Speed > 0.6f ? 1.45f - bot.Person.Moves * 0.3f : 1)
            * (bot.Crouched ? 0.8f : 1);
        bot.DriftYaw += (-bot.DriftYaw * 1.9f + bot.Random.Bell() * sigma * 2.0f / MathF.Sqrt(dt)) * dt;
        bot.DriftPitch += (-bot.DriftPitch * 1.9f + bot.Random.Bell() * sigma * 1.3f / MathF.Sqrt(dt)) * dt;
        bot.Kick = MathF.Max(0, bot.Kick - (2.2f + 5.5f * bot.Person.Recoil) * dt);
        // A hand on a mouse: 150 to 280 degrees a second at the most, and it has to get going first.
        bot.AimYaw = bot.Mouse.Step(bot.Look, yaw, dt, 2.6f + 2.3f * skill, 12 + 20 * skill, 3.5f + 5 * skill);
        bot.AimPitch += (pitch - bot.AimPitch) * (0.4f + 0.4f * skill);
        bot.Look = bot.AimYaw; bot.Pitch = bot.AimPitch;
    }

    /// <summary>Everybody goes for the head now and then, the better he is the more often; decided anew every second or two.</summary>
    private bool AimsAtTheHead(RoyaleBot bot)
    {
        if (_now >= bot.HeadUntil)
        {
            bot.HeadUntil = _now + 900 + bot.Random.Range(1100);
            bot.HeadNow = bot.Random.Chance(Math.Clamp(bot.Person.Skill * 1.25f - 0.12f, 0.03f, 0.95f));
        }
        return bot.HeadNow;
    }

    /// <summary>The walk behind the sights: the run times 0.35, the rifles' own aimed movement modifier.</summary>
    private const float AimSpeed = RunSpeed * 0.35f;

    private void Release(RoyaleBot bot)
    {
        if (!bot.Pulled) return;
        bot.Pulled = false;
        _events.Add(new(BotEventKind.Release, bot, bot.LastSeen));
    }

    private void Trigger(RoyaleBot bot, in Someone enemy, float distance)
    {
        if (bot.Busy == 1 && bot.Arm.ShellByShell && distance < 10 && bot.Guns[bot.Hand].Magazine > 0) Interrupt(bot);
        int hand = bot.BestGun(distance);
        if (hand != bot.Hand && bot.Busy == 0 && _now > bot.NextShot - 200) { Draw(bot, hand); return; }
        if (bot.Busy != 0 || _now < bot.ReadyToShoot || _now < bot.NextShot || _now - _landedAt < 0) return;
        // Nobody fires on the run: standing, crouching or at the slow walk behind the sights, on the ground.
        if (bot.JumpMs > 0 || bot.RunLeg || bot.Speed > AimSpeed + 0.15f) return;
        var arm = bot.Arm;
        ref BotGun gun = ref bot.Guns[bot.Hand];
        if (arm.Clip > 0 && gun.Magazine <= 0)
        {
            // Click. A quick swap is what good players do; the others reload in the open.
            int other = -1;
            for (int i = 0; i < 3; i++) if (i != bot.Hand && bot.Guns[i].Magazine > 0 && distance < BotArm.Of(bot.Guns[i].Item).Range * 1.3f) other = i;
            if (other >= 0 && bot.Person.Skill > 0.3f) Draw(bot, other); else Reload(bot);
            return;
        }
        if (distance > arm.Range * (0.75f + bot.Person.Skill * 0.5f)) return;
        if (MathF.Abs(Wrap(Bearing(bot.Position, enemy.Position) - bot.Look)) > 0.35f) return;
        // Watching the muzzle: patient people wait for it to come down, panicking ones do not.
        float calm = bot.Calm(_now);
        if (bot.Kick > (0.5f + (1 - calm) * 3.5f + (distance < 15 ? 2 : 0)) * (1.3f - bot.Person.Recoil * 0.5f)) return;
        if (enemy.Real && !Permit(enemy.Id, bot.Id)) return;
        if (!Sees(bot.Eye, enemy.Position + new Vector3(0, enemy.Height * 0.75f, 0))) return;
        // The AK is tapped like the AR. Only close by do some people hold it down, mostly when they panic.
        if (bot.Burst == 0) bot.Spray = arm.Item == BotArm.Ak47 && bot.Random.Chance(SprayChance(bot.Person, calm, distance));
        bool auto = bot.Spray && arm.Item == BotArm.Ak47 && distance < 30;
        if (!bot.Pulled || !auto)
        {
            Release(bot);
            bot.Pulled = true;
            _events.Add(new(BotEventKind.Trigger, bot, enemy.Position + new Vector3(0, enemy.Height * 0.7f, 0), enemy.Id, arm.Item));
            if (bot.NextShot < _now - 100) bot.NextShot = _now;
        }
        if (auto)
        {
            // The trigger stays down for the string and the rifle keeps its own rhythm, also between two ticks:
            // the screens play the automatic fire themselves from the pull to the release.
            int most = 4 + bot.Random.Range(4) + (int)((1 - calm) * 6);
            if (bot.Burst == 0) bot.String = most;
            while (bot.NextShot <= _now + 40 && gun.Magazine > 0 && bot.Burst < bot.String)
            { Shoot(bot, enemy, distance, arm, ref gun); bot.Burst++; bot.NextShot += arm.RefireMs; }
            bot.PulledUntil = bot.NextShot - arm.RefireMs / 3;
            if (bot.Burst < bot.String && gun.Magazine > 0) { bot.PulledUntil = bot.NextShot + 120; return; }
            bot.Burst = 0; bot.NextShot += 320 + bot.Random.Range(520) + (long)(distance * 4);
            return;
        }
        Shoot(bot, enemy, distance, arm, ref gun);
        bot.PulledUntil = _now + 90;
        float pace = arm.Kind == ArmKind.Rifle ? 1.25f + (1 - bot.Person.Skill) * 0.9f + distance / 90 : 1.08f;
        bot.NextShot = _now + (long)(arm.RefireMs * pace) + bot.Random.Range(60);
        // Rifles are tapped in short strings with a breath in between.
        if (arm.Kind == ArmKind.Rifle && ++bot.Burst >= (distance > 45 ? 1 + bot.Random.Range(3) : 3 + bot.Random.Range(3) + (int)((1 - calm) * 9) + (distance < 15 ? 5 : 0)))
        { bot.Burst = 0; bot.NextShot += 260 + bot.Random.Range(480) + (long)(MathF.Max(0, distance - 45) * 5); }
    }

    private static float SprayChance(BotPerson person, float calm, float distance)
        => distance > 25 ? 0 : (0.12f + 0.3f * (1 - calm) * (1 - person.Skill * 0.6f)) * (distance < 12 ? 1.6f : 0.7f);

    private readonly long _landedAt = 0;

    /// <summary>At most a couple of bots really shoot at the same player at once. The rest move, reload or wait.</summary>
    private bool Permit(ulong player, ulong bot)
    {
        if (!_permits.TryGetValue(player, out var list)) _permits.Add(player, list = []);
        list.RemoveAll(p => p.Until < _now);
        int mine = list.FindIndex(p => p.Bot == bot);
        if (mine >= 0)
        {
            list[mine] = list[mine] with { Until = _now + 1600 };
            // Nobody hogs him: after some seconds the next one may have a go.
            if (_now - list[mine].Since > 5000 && list.Count >= _rules.MaxAttackersPerPlayer && _waiting.GetValueOrDefault(player) > _now - 700
                && _swapped.GetValueOrDefault(player) < _now - 1500)       // one hand-over at a time
            { _swapped[player] = _now; list.RemoveAt(mine); _resting[bot] = _now + 2500; _waiting.Remove(player); return false; }
            return true;
        }
        if (_resting.TryGetValue(bot, out long rests) && rests > _now) return false;
        if (list.Count >= _rules.MaxAttackersPerPlayer) { _waiting[player] = _now; return false; }
        list.Add((bot, _now + 1600, _now));
        return true;
    }

    private readonly Dictionary<ulong, long> _waiting = [], _resting = [], _swapped = [];

    private void Shoot(RoyaleBot bot, in Someone enemy, float distance, BotArm arm, ref BotGun gun)
    {
        if (arm.Clip > 0) gun.Magazine--;
        float yaw = bot.AimYaw + bot.DriftYaw, pitch = bot.AimPitch + bot.DriftPitch + bot.Kick * MathF.PI / 180;
        int head = 0, body = 0;
        Vector3 eye = bot.Eye;
        int pellets = arm.Kind == ArmKind.Shotgun ? RetailBalance.RetailShotgunPellets : 1;
        float cone = arm.Kind switch { ArmKind.Shotgun => 0.052f, ArmKind.Rifle => 0.0035f, ArmKind.Sniper => 0.0008f, _ => 0.007f };
        if (bot.Speed > 0.6f && pellets == 1) cone += 0.007f;
        if (bot.Airborne) cone += 0.05f;
        // Held down, the rifle walks off: after a few rounds it is luck.
        if (bot.Spray && arm.Item == BotArm.Ak47) cone += 0.03f * MathF.Min(bot.Burst, 8);
        for (int n = 0; n < pellets; n++)
        {
            // The pattern of the pump gun: one in the middle, eight half way out, eight at the edge.
            float r = pellets == 1 ? bot.Random.Unit() : n == 0 ? 0 : n <= 8 ? 0.5f : 1, a = pellets == 1 ? bot.Random.Unit() * MathF.Tau : n * MathF.PI / 4 + (n > 8 ? 0.39f : 0);
            switch (Touches(eye, yaw + MathF.Sin(a) * r * cone, pitch + MathF.Cos(a) * r * cone, enemy))
            { case 1: body++; break; case 2: head++; break; }
        }
        if (arm.Kind is ArmKind.Melee or ArmKind.None) { head = 0; body = distance < arm.Range + 0.4f ? 1 : 0; }
        float flat = BotGas.Flat(enemy.Position, bot.Position);
        Vector3 aim = eye + new Vector3(MathF.Sin(yaw), MathF.Tan(Math.Clamp(pitch, -1.2f, 1.2f)), MathF.Cos(yaw)) * MathF.Max(1, flat);
        bot.Kick += arm.Kick * (1.25f - 0.55f * bot.Person.Recoil);
        bot.DriftYaw += bot.Random.Bell() * arm.Kick * 0.004f;
        if (arm.Kind != ArmKind.Melee && arm.Kind != ArmKind.None) _shotThisTick.Add(bot);
        _events.Add(new(BotEventKind.Shot, bot, aim, enemy.Id, arm.Item, head, body, distance));
        if (head + body == 0) { if (enemy.Bot is { } missed) { missed.UnderFireMs = _now; if (missed.HitBy == 0) { missed.HitBy = bot.Id; missed.HitFrom = bot.Position; } } return; }
        if (enemy.Bot is { } victim) Strike(bot, victim, arm.Item, head, body, distance);
        else _events.Add(new(BotEventKind.HitHuman, bot, aim, enemy.Id, arm.Item, head, body, distance));
    }

    /// <summary>0 past him, 1 body, 2 head. Where the bullet goes decides, not a dice roll: a side step makes it miss.</summary>
    private static int Touches(Vector3 eye, float yaw, float pitch, in Someone target)
    {
        Vector2 dir = new(MathF.Sin(yaw), MathF.Cos(yaw)), to = new(target.Position.X - eye.X, target.Position.Z - eye.Z);
        float along = Vector2.Dot(dir, to);
        if (along < 0.1f) return 0;
        float aside = MathF.Abs(dir.X * to.Y - dir.Y * to.X);
        float y = eye.Y + MathF.Tan(Math.Clamp(pitch, -1.4f, 1.4f)) * along - target.Position.Y;
        float brow = y - (target.Height - 0.14f);
        if (aside * aside + brow * brow < 0.14f * 0.14f) return 2;
        return aside < 0.26f && y > 0.05f && y < target.Height - 0.25f ? 1 : 0;
    }

    private void Throw(RoyaleBot bot)
    {
        if (bot.Busy != 0) { if (bot.Busy < 5) bot.NextThink = _now; return; }
        float distance = Vector3.Distance(bot.LastSeen, bot.Position);
        if (bot.Frags <= 0 || distance is < 6 or > 42 || _now <= bot.NextGrenade) { bot.NextThink = _now; return; }
        bot.NextGrenade = _now + 9000 + bot.Random.Range(9000);
        bot.NextThink = _now + 1900;
        Start(bot, 5, 350);
        _events.Add(new(BotEventKind.Swap, bot, Item: 65));
    }

    /// <summary>The grenade leaves the hand after the same wind-up a player's has.</summary>
    private void LetGo(RoyaleBot bot)
    {
        float distance = Vector3.Distance(bot.LastSeen, bot.Position);
        if (bot.Frags <= 0) return;
        bot.Frags--;
        float miss = distance * (0.22f - 0.15f * bot.Person.Skill);
        Vector3 at = bot.LastSeen + new Vector3(bot.Random.Bell(), 0, bot.Random.Bell()) * miss;
        // It bounces off a wall in between instead of passing through it.
        if (!_map.CanSee(bot.Eye + Vector3.UnitY * 1.5f, at + Vector3.UnitY * 1.5f)) at = Vector3.Lerp(bot.Position, at, 0.75f);
        at.Y = _map.Floor(at.X, at.Z, at.Y) ?? at.Y;
        long due = _now + 2600 + (long)(distance * 18);
        _thrown.Add((at, due, bot, false));
        _events.Add(new(BotEventKind.Throw, bot, at, Item: 65, Head: 1, Distance: (due - _now) / 1000f));
    }

    // ---- walking -------------------------------------------------------------------------------------

    private void Move(RoyaleBot bot, Vector3? to, bool crouch, bool sprint, float dt, bool late)
    {
        if (bot.Ledge is { } ledge)
        {
            float done = MathF.Min(1, ledge.Done + dt / 0.75f), out1 = MathF.Min(1, done * 1.8f);
            Vector3 way = Vector3.Lerp(ledge.From, ledge.To, out1);
            way.Y = ledge.From.Y + (ledge.To.Y - ledge.From.Y) * done * done;
            bot.Ledge = done < 1 ? (ledge.From, ledge.To, done) : null;
            bot.FloorY = done < 1 ? way.Y : ledge.To.Y; bot.Speed = done < 1 ? 3 : 0;
            bot.Heading = Bearing(ledge.From, ledge.To);
            bot.Body.Move(way with { Y = bot.FloorY }, bot.Look);
            return;
        }
        bool aiming = bot.TargetVisible && bot.Act is BotAct.Fight or BotAct.Cover && !bot.RunLeg && bot.Busy != 1 && bot.Arm.Kind > ArmKind.Melee && _now > bot.ReadyToShoot - 500;
        if (crouch != bot.Crouched && bot.JumpMs <= 0) bot.Crouched = crouch;
        float shoes = Footwear.SpeedMultiplier(bot.ShoeTier);
        float top = to is null ? 0 : bot.Crouched ? CrouchSpeed : sprint ? SprintSpeed * shoes : aiming ? AimSpeed : RunSpeed * shoes;
        if (bot.Busy == 1) top = MathF.Min(top, RunSpeed);
        float wish = bot.Heading;
        if (to is { } goal)
        {
            Vector3 next = Next(bot, goal, late);
            wish = Bearing(bot.Position, next);
            float left = BotGas.Flat(next, bot.Position);
            if (left < 0.35f && next == goal) top = 0;
            else if (left < 0.7f) top = MathF.Min(top, 2.6f);
            else if (left < 1.2f) top = MathF.Min(top, RunSpeed);
        }
        bot.Heading = bot.Speed < 0.8f ? wish : Toward(bot.Heading, wish, 9 * dt);
        float off = MathF.Abs(Wrap(wish - bot.Heading));
        if (off > 0.8f) top = MathF.Min(top, WalkSpeed);
        // Sprinting goes forwards only, and running backwards is slow.
        float aside = MathF.Abs(Wrap(bot.Heading - bot.Look));
        if (aside > 0.8f) top = MathF.Min(top, RunSpeed * shoes);
        if (aside > 1.9f) top *= 0.5f;
        bot.Speed = bot.Speed < top ? MathF.Min(top, bot.Speed + 16 * dt) : MathF.Max(top, bot.Speed - 24 * dt);

        Vector3 before = bot.Position, at = before with { Y = bot.FloorY };
        if (bot.Speed > 0.05f)
        {
            Vector3 step = at + new Vector3(MathF.Sin(bot.Heading), 0, MathF.Cos(bot.Heading)) * (bot.Speed * dt);
            if (_map.CanWalk(at, step, out var reached)) at = reached;
            else if (to is not null && _map.CanHop(at, at + new Vector3(MathF.Sin(bot.Heading), 0, MathF.Cos(bot.Heading)) * MathF.Max(0.3f, bot.Speed * dt), out reached))
            { at = reached; bot.JumpMs = 700; bot.Crouched = false; bot.Speed = MathF.Max(bot.Speed, 2.5f); }
            else if (Slide(at, ref step, bot, dt, out reached)) at = reached;
            else
            {
                bot.Speed = 0; bot.Path = null;
                if (bot.Act == BotAct.Fight) { bot.Side = -bot.Side; bot.LegUntil = _now + 500; }
            }
            CheckStuck(bot, at, to);
        }
        else { bot.StuckSince = 0; }
        // Two people do not stand in one another.
        if (!late)
            foreach (var other in Around(at, 1))
            {
                if (other == bot || other.Ride is not null || MathF.Abs(other.FloorY - at.Y) > 1) continue;
                float apart = BotGas.Flat(other.Position, at);
                if (apart > 0.75f) continue;
                Vector3 away = apart < 0.02f ? new(bot.Side, 0, 0) : (at - other.Position with { Y = at.Y }) / apart;
                if (_map.CanWalk(at, at + away * MathF.Min(0.75f - apart, 1.6f * dt), out var beside)) at = beside;
            }
        // Keep a shoulder's width off the walls.
        if (_map.Clearance(at) is var off2 && off2 != default && _map.CanWalk(at, at + off2 * MathF.Min(0.12f, 1.2f * dt), out var clear)) at = clear;
        bot.FloorY = at.Y;
        if (bot.JumpMs > 0)
        {
            bot.JumpMs = MathF.Max(0, bot.JumpMs - dt * 1000);
            float t = 1 - bot.JumpMs / 700;
            at.Y += 4 * 0.9f * t * (1 - t);
        }
        bot.Velocity = dt > 0 ? new((at.X - before.X) / dt, 0, (at.Z - before.Z) / dt) : default;
        bot.Body.Move(at, bot.Look);
    }

    /// <summary>Along the wall instead of into it.</summary>
    private bool Slide(Vector3 at, ref Vector3 step, RoyaleBot bot, float dt, out Vector3 reached)
    {
        // The side he tried last first, or he would tremble in front of a corner.
        foreach (float turn in (ReadOnlySpan<float>)[0.5f, -0.5f, 1.05f, -1.05f, 1.5f, -1.5f])
        {
            float way = bot.Heading + turn * bot.SlideSide;
            step = at + new Vector3(MathF.Sin(way), 0, MathF.Cos(way)) * (bot.Speed * dt * 0.8f);
            if (_map.CanWalk(at, step, out reached)) { if (turn < 0) bot.SlideSide = -bot.SlideSide; return true; }
        }
        reached = at;
        return false;
    }

    /// <summary>Wedged somewhere the map does not explain, and nobody near enough to see it: he stands a few steps on.</summary>
    private bool Freed(RoyaleBot bot, Vector3 at)
    {
        foreach (var human in _humans) if (BotGas.Flat(human.Position, at) < 90) return false;
        for (int n = 0; n < 40; n++)
        {
            float a = bot.Random.Unit() * MathF.Tau, r = 3 + n * 0.6f;
            float x = at.X + MathF.Sin(a) * r, z = at.Z + MathF.Cos(a) * r;
            if (_map.Floor(x, z, at.Y + 1.5f) is not float y || MathF.Abs(y - at.Y) > 3) continue;
            Vector3 there = new(x, y, z), way = new Vector3(MathF.Sin(a), 0, MathF.Cos(a)) * 4;
            // Room to walk on from there, on both sides.
            if (!_map.CanWalk(there, there + way, out _) || !_map.CanWalk(there, there + new Vector3(way.Z, 0, -way.X) * 0.4f, out _)) continue;
            bot.FloorY = y; bot.Path = null; bot.StuckSince = 0;
            bot.Body.Move(there, bot.Look);
            return true;
        }
        return false;
    }

    private void CheckStuck(RoyaleBot bot, Vector3 at, Vector3? to)
    {
        if (bot.StuckSince == 0 || Vector3.Distance(at, bot.StuckAt) > 1.6f) { bot.StuckSince = _now; bot.StuckAt = at; return; }
        if (to is null || _now - bot.StuckSince < 1500 || bot.Act == BotAct.Fight) return;
        bot.StuckSince = _now;
        bot.Path = null;
        Unstick++;
        Stuck?.Invoke(bot, to.Value);
        if (++bot.Cornered >= 3 && LeapDown(bot, at)) { bot.Cornered = 0; bot.StuckCount = 0; return; }
        if (bot.Cornered >= 6 && Freed(bot, at)) { bot.Cornered = 0; bot.StuckCount = 0; return; }
        if (++bot.StuckCount < 2) return;
        // Twice the same corner: this goal is not worth it.
        bot.StuckCount = 0;
        if (bot.Wanted is { } loot) bot.Ignored[loot.Key] = _now + 180_000;
        bot.Wanted = null; bot.Goal = null; bot.NextThink = _now;
        if (bot.Act is BotAct.Gas or BotAct.Roam) bot.Goal = Ground(at + new Vector3(bot.Random.Bell() * 14, 0, bot.Random.Bell() * 14), at.Y);
    }

    /// <summary>Up on a roof or a container with no way back: people simply jump down.</summary>
    private bool LeapDown(RoyaleBot bot, Vector3 at)
    {
        float turn = bot.Random.Unit() * MathF.Tau;
        for (float r = 1.5f; r <= 6; r += 0.75f)
            for (int n = 0; n < 12; n++)
            {
                float a = turn + n * MathF.Tau / 12, x = at.X + MathF.Sin(a) * r, z = at.Z + MathF.Cos(a) * r;
                if (_map.Terrain(x, z) is not float ground || ground > at.Y - 0.6f || at.Y - ground > 9) continue;
                if (_map.Floor(x, z, ground) is not float y || MathF.Abs(y - ground) > 0.6f) continue;
                // Over the edge, not through the roof or a wall.
                Vector3 to = new(x, y, z), edge = new(x, at.Y, z);
                if (!_map.CanSee(at + Vector3.UnitY, edge + Vector3.UnitY) || !_map.CanSee(edge + Vector3.UnitY, to + Vector3.UnitY * 0.3f)) continue;
                bot.Ledge = (at, to, 0); bot.Path = null; bot.Crouched = false; bot.JumpMs = 0;
                return true;
            }
        return false;
    }

    /// <summary>How often somebody had to be talked out of a corner; a health figure for the tests.</summary>
    public int Unstick { get; private set; }
    internal Action<RoyaleBot, Vector3>? Stuck;

    /// <summary>The next point to walk to: straight ahead when that is free, otherwise along a path of up to forty metres.</summary>
    private Vector3 Next(RoyaleBot bot, Vector3 goal, bool late)
    {
        Vector3 here = bot.Position with { Y = bot.FloorY };
        if (bot.Detour is { } round)
        {
            if (_now > bot.DetourUntil || BotGas.Flat(round, here) < 5) { bot.Detour = null; bot.Path = null; }
            else goal = round;
        }
        if (bot.Path is { } path)
        {
            if (Vector3.Distance(bot.PathGoal, goal) > 3) { bot.Path = null; }
            else
            {
                while (bot.PathAt < path.Count && BotGas.Flat(path[bot.PathAt], here) < 0.3f) bot.PathAt++;
                if (bot.PathAt < path.Count) return path[bot.PathAt];
                bot.Path = null;
                if (BotGas.Flat(here, goal) < 1.5f) return goal;
            }
        }
        float far = BotGas.Flat(goal, here);
        Vector3 ahead = far <= 12 ? goal : here + (goal - here) * (12 / far);
        bool level = far > 12 || MathF.Abs(goal.Y - here.Y) < 1.2f;
        if (level && (_map.CanWalk(here, ahead, out _) || _map.CanHop(here, ahead, out _))) return far <= 12 ? goal : ahead;
        if (_pathsLeft <= 0 || late) return ahead;
        _pathsLeft--;
        Vector3 aim = far <= 40 ? goal : Ground(here + (goal - here) * (38 / far), here.Y);
        var found = _map.Path(here, aim, bot.Lost > 0 ? 9000 : 3500);
        bot.PathAt = 0; bot.PathGoal = goal;
        bool closer = found is { Count: > 0 } && BotGas.Flat(found[^1], aim) < BotGas.Flat(here, aim) - 1.5f;
        if (closer) { bot.Path = found; bot.Lost = 0; return found![0]; }
        if (bot.Lost++ == 0) return ahead;       // once more, with a longer search
        // Walled off. A thing on the floor is not worth it; a place is reached by going round.
        bot.Lost = 0;
        if (bot.Wanted is { } loot && bot.Act == BotAct.Loot) { bot.Ignored[loot.Key] = _now + 240_000; bot.Wanted = null; bot.Goal = null; bot.NextThink = _now; return ahead; }
        _pathsLeft--;
        bot.Detour = null;
        if (_map.Escape(here, goal) is { Count: > 0 } exit && BotGas.Flat(exit[^1], here) > 4)
        {
            bot.Path = exit;
            // Somewhere to go is easily replaced by somewhere else; the ring is not: follow the wall for a while,
            // the other way round the next time.
            if (bot.Act == BotAct.Roam) { bot.Goal = exit[^1]; bot.PathGoal = exit[^1]; }
            else
            {
                bot.Side = MathF.Abs(bot.Side) < 0.5f ? 1 : -bot.Side;
                float way = Bearing(here, goal) + bot.Side * 1.5f;
                float r = 30 + 25 * Math.Min(4, bot.Detours++);
                bot.Detour = bot.PathGoal = Ground(exit[^1] + new Vector3(MathF.Sin(way) * r, 0, MathF.Cos(way) * r), here.Y);
                bot.DetourUntil = _now + 12_000 + (long)(r * 250);
            }
            return exit[0];
        }
        return ahead;
    }

    // ---- far away -------------------------------------------------------------------------------------

    /// <summary>Nobody watches: move in straight lines, search by the clock, settle fights by the numbers.</summary>
    private void Distant(RoyaleBot bot, float dt)
    {
        if (bot.Busy != 0) { if (_now >= bot.BusyUntil) Finish(bot); }
        Suffer(bot, dt);
        if (!bot.Body.IsAlive) return;
        Outfit(bot);
        Arrive(bot);
        if (bot.HealLeft <= 0 && bot.Body.Health < 7000 && bot.Busy == 0)
        {
            if (bot.Kits > 0) { bot.Kits--; bot.HealLeft = 6000; bot.Bleed = 0; }
            else if (bot.Bandages > 0) { bot.Bandages--; bot.HealLeft = 1000; bot.Bleed = 0; }
        }
        if (!bot.HasHelmet && bot.Helmets > 0) { bot.Helmets--; Wear(bot, bot.SpareHelmet); }
        if (!bot.HasArmour && MayCraft(bot))
        { bot.Tape--; bot.Composite -= 4; bot.Scrap -= 2; bot.Body.BodyArmourItemId = 2204; bot.Body.Armour.Wearing(2204); }
        for (int i = 0; i < 3; i++)
        {
            ref BotGun gun = ref bot.Guns[i];
            int add = gun.Any ? Math.Min(BotArm.Of(gun.Item).Clip - gun.Magazine, gun.Reserve) : 0;
            if (add > 0) { gun.Magazine += add; gun.Reserve -= add; }
        }

        float left = dt;
        float toRing = BotGas.Flat(bot.Position, _gas.NextCentre) - _gas.NextRadius * 0.92f;
        bool leave = _gas.Outside(bot.Position) || toRing > 0 && toRing / 5 + 25 + bot.StyleShift * 40 > _gas.SecondsLeft;
        if (Driver(bot) && bot.Armed && WantsCar(bot, out var car) && Board(bot, car)) return;
        // Landing fights: while too many are left people look for each other.
        if (!leave && bot.Outfitted && bot.Body.Health > 4500 && Crowded > 2 + bot.StyleShift * 14 && Nearest(bot, 900) is { } prey)
        {
            bot.Rest = 0; bot.Goal = prey.Position; bot.Act = BotAct.Search;
            Walk(bot, prey.Position, MathF.Min(5.6f * left, MathF.Max(0, BotGas.Flat(prey.Position, bot.Position) - 8)));
        }
        else if (!leave && Drawn(bot)) { bot.Rest = 0; bot.Act = BotAct.Search; bot.Goal = bot.Lure; Walk(bot, bot.Lure!.Value, 5.2f * left); }
        // From the second ring on people want wheels and go and get a car.
        else if (_gas.Phase is >= 2 and < 7 && bot.Outfitted && Driver(bot) && _now >= bot.NextDrive - 4000 && Wheels(bot) is { } wheels)
        { bot.Act = BotAct.Drive; bot.Goal = wheels.Position; Walk(bot, wheels.Position, 5.6f * left); }
        else if (bot.Rest > 0) bot.Rest -= dt;
        else if (!leave && ChooseLoot(bot, 45) > 0 && bot.Wanted is { } loot)
        {
            float need = BotGas.Flat(loot.At, bot.Position) / 4.5f;
            if (need <= left * 1.6f)
            {
                Walk(bot, loot.At, 999); bot.Wanted = null; PickUp(bot, loot); bot.Act = BotAct.Loot;
                // Opening doors, looking into rooms, reading the list: good players take a second, others many.
                bot.Rest = 1.5f + (loot.Bag ? 4 : 0) + bot.Random.Unit() * (11 - 8 * bot.Person.Skill);
            }
            else { Walk(bot, loot.At, 4.5f * left); bot.Act = BotAct.Loot; }
        }
        else
        {
            var act = leave ? BotAct.Gas : BotAct.Roam;
            if (bot.Act != act || bot.Goal is not { } goal || BotGas.Flat(goal, bot.Position) < 5) { bot.Goal = leave ? InRing(bot, 0.4f, 0.9f) : Somewhere(bot); bot.Act = act; }
            bool rest = !leave && _gas.Phase < 7 && bot.Person.Style is BotStyle.Hider or BotStyle.Ambusher or BotStyle.EdgeWalker && bot.GearScore > 1.2f;
            // Whoever has a car drives it, also over open country the simulation knows no road through; the car comes after him.
            bool wheeled = leave && bot.OwnCar != 0 && _gas.Phase >= 2 && Driver(bot);
            if (!rest) Walk(bot, bot.Goal.Value, (wheeled ? 11 : leave ? 5.6f : 3.4f) * left);
        }
        Quarrel(bot, dt);
    }

    /// <summary>Most people make their armour around the second and third ring, a few as soon as they can.</summary>
    private bool MayCraft(RoyaleBot bot) => bot is { Tape: >= 1, Composite: >= 4, Scrap: >= 2 }
        && (_gas.Phase == 0 && _gas.DamagePerSecond == 0 && _gas.Radius > 1e6f || _gas.Phase >= (bot.StyleShift < 0.2f ? 1 : bot.StyleShift < 0.8f ? 2 : 3));

    private void Walk(RoyaleBot bot, Vector3 to, float metres)
    {
        float far = BotGas.Flat(to, bot.Position);
        if (far < 0.01f) return;
        Vector3 at = far <= metres ? to : Ground(bot.Position + (to - bot.Position) * (metres / far), bot.Position.Y);
        bot.Heading = bot.Look = Bearing(bot.Position, to);
        bot.Speed = 0; bot.Velocity = default; bot.FloorY = at.Y;
        bot.Body.Move(at, bot.Heading);
    }

    /// <summary>Two distant bots who can see each other sort it out by gear, skill and a bit of luck.</summary>
    private void Quarrel(RoyaleBot bot, float dt)
    {
        float crowded = Crowded, eager = crowded > 0 ? 1 + MathF.Min(crowded / 4, 9) : crowded < -2 ? 0.25f : 1;
        foreach (var other in Around(bot.Position, bot.Armed ? crowded > 6 ? 130 : 95 : 12))
        {
            if (other == bot || other.Awake || other.Team == bot.Team) continue;
            float far = Vector3.Distance(other.Position, bot.Position);
            float urge = (0.07f + 0.16f * bot.Person.Boldness + (_gas.Phase > 6 ? 0.3f : 0)) * dt * (far < 30 ? 2.2f : far < 60 ? 1 : 0.5f) * eager;
            // They come round the corner to each other when there is a crowd.
            if (!bot.Random.Chance(urge) || !_map.CanSee(bot.Eye, other.Eye) && !(crowded > 6 && far < 45)) continue;
            float mine = Power(bot, far), theirs = Power(other, far) * (other.Armed ? 0.85f : 1);   // the first shot counts
            // Between two of a kind it is open; somebody twice as good wins four times out of five.
            mine = MathF.Pow(mine, 1.9f); theirs = MathF.Pow(theirs, 1.9f);
            bool won = bot.Random.Chance(mine / (mine + theirs));
            var (winner, loser) = won ? (bot, other) : (other, bot);
            // Not every exchange ends in a death: people break off, hurt.
            float decided = crowded > 3 ? 0.85f : far < 25 ? 0.72f : 0.42f;
            uint gun = winner.Guns[winner.BestGun(far)].Item;
            winner.Body.Damage(Math.Min(winner.Body.Health - 1, (int)(winner.Random.Unit() * 5200 * (1 - winner.Person.Skill * 0.4f))), _now);
            if (winner.Random.Chance(0.4f)) winner.Body.Armour.HelmetIntact = false;
            if (loser.Random.Chance(decided) && loser.Body.Damage(loser.Body.Health, _now)) Kill(loser, winner, gun, winner.Random.Chance(0.45f));
            else
            {
                loser.Body.Damage(Math.Min(loser.Body.Health - 1, 2500 + (int)(loser.Random.Unit() * 4000)), _now);
                loser.Body.Armour.HelmetIntact = false;
                Vector3 away = loser.Position + Vector3.Normalize(loser.Position - winner.Position + new Vector3(0.01f, 0, 0)) * 60;
                Walk(loser, Ground(away, loser.Position.Y), 60);
            }
            WearSpare(winner); WearSpare(loser);
            _events.Add(new(BotEventKind.Dress, winner));
            _noises.Add((bot.Position, 260, winner.Id, winner.Team, true));
            return;
        }
    }

    private long _landed;
    private float _halfway;
    private int _field;

    /// <summary>
    /// How many more are alive than there would be in a real match by now. Most people drop where others drop: when the
    /// first gas starts to move, about six minutes in, some 55 to 85 of 150 are left, another number every match.
    /// </summary>
    private float Crowded
    {
        get
        {
            float seconds = (_now - _landed) / 1000f - 30;
            if (_landed == 0 || seconds < 0 || _field < 40) return 0;
            const float first = 310;
            float want = seconds < first ? 1 - (1 - _halfway) * MathF.Pow(seconds / first, 0.8f)
                : _halfway * MathF.Exp(-(seconds - first) / 560);
            return Alive - _field * want;
        }
    }

    private RoyaleBot? Nearest(RoyaleBot bot, float within)
    {
        RoyaleBot? best = null; float near = within * within;
        foreach (var other in _bots)
            if (other != bot && other.Team != bot.Team && other.Body.IsAlive && !other.Falling && !other.Awake && other.Ride is null
                && Vector3.DistanceSquared(other.Position, bot.Position) is var d && d < near) { near = d; best = other; }
        return best;
    }

    private static float Power(RoyaleBot bot, float far)
    {
        int best = bot.BestGun(far);
        float gun = bot.Guns[best].Usable ? BotArm.Of(bot.Guns[best].Item).Worth / 100f : 0.12f;
        return (0.18f + bot.Person.Skill) * (0.25f + gun) * (1 + (bot.HasHelmet ? 0.45f : 0) + (bot.HasArmour ? 0.35f : 0)) * (0.35f + bot.Body.Health / 10_000f);
    }
}
