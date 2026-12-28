using System.Numerics;
using Cranberry.Transport;
using Cranberry.Zone.Combat;
using Cranberry.Zone.DevConsole;
using Cranberry.Zone.Emotes;
using Cranberry.Zone.Movement;
using Cranberry.Zone.World;

namespace Cranberry.Zone;

public sealed partial class ZoneService
{
    internal static readonly string[] DemoActions = ["move", "crouch", "jump", "aim", "swap", "reload", "heal", "emote"];

    private void StopDemo(SoeConnection connection, GatewaySessionState state)
    {
        if (state.Demonstrator is not { } body) return;
        state.Demonstrator = null;
        if (connection.State == ConnectionState.Open)
            SendTunnel(connection, new RemovePlayer(body.WorldGuid).WriteTo);
    }

    private ConsoleReply Demo(SoeConnection connection, GatewaySessionState state, string mode)
    {
        if (mode == "stop")
        {
            StopDemo(connection, state);
            return ConsoleReply.Did("demo stopped");
        }
        if (mode != "all" && !DemoActions.Contains(mode))
            return ConsoleReply.Failed("No verified packet for this action. Available: " + string.Join(", ", DemoActions));
        if (Post is null || state.Match != MatchStep.InMatch || state.DeathSent || state.VictorySent
            || state.ChuteGuid != 0 || state.MountRequested || state.Movement.Player?.Position is not Vector3 p)
            return ConsoleReply.Failed("land in a match first");
        StopDemo(connection, state);
        float angle = state.Movement.Player.Orientation ?? 0;
        var right = new Vector3(MathF.Cos(angle), 0, -MathF.Sin(angle));
        var home = p + 6 * new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle));
        home.Y = SpawnHeight(p, home.X, home.Z);
        // Presentation only. Never register with Targets, BotWorld, scores or loot.
        var body = new PracticeTarget(_nextBotGuid++, _nextBotTransient++, home, new(0,0,0,1), RetailBalance.FullHealthUnits)
            { Name = "Action demo" };
        PracticeTargetKit.Equip(body);
        state.Demonstrator = body;
        SendPracticeTargetSpawn(connection, new PracticeTargetSpawn(body, w => PracticeTargetKit.WriteSpawn(w, body),
            w => PracticeTargetKit.WriteDress(w, body), "action demo"));
        int generation = state.WorldGeneration, index = 0, frame = 0;
        ulong id = body.WorldGuid;
        ulong weapon = id + 0x1000_0000; // FireCombatBot equipment row
        uint animation = state.Emotes.Slots.FirstOrDefault().AnimationId;
        void Raw(byte[] packet) => SendTunnel(connection, w => w.WriteRaw(packet));
        void Tick()
        {
            if (state.Demonstrator != body) return;
            if (connection.State != ConnectionState.Open || state.WorldGeneration != generation ||
                state.Match != MatchStep.InMatch || state.DeathSent || state.VictorySent || state.LogoutPrepared)
            {
                StopDemo(connection, state);
                return;
            }
            string action = mode == "all" ? DemoActions[index] : mode;
            if (frame == 0) SendTunnel(connection, new ConsolePrint("demo: " + action).WriteTo);
            bool start = frame == 0;
            if (start || frame == 20)
            {
                switch (action)
                {
                    case "aim": // CombatBot.Tick
                        SendTunnel(connection, new Weapons.WeaponStance(id, start ? 2u : 1u).WriteTo);
                        break;
                    case "swap": // PracticeTargetKit.Dress rifle slot
                        if (start) SendTunnel(connection, new SetCharacterEquipment(id,
                            Attachments: PracticeTargetKit.Dress(body).Where(a => a.SlotId != 7).ToArray()).WriteTo);
                        else SendTunnel(connection, w => PracticeTargetKit.WriteDress(w, body));
                        break;
                    case "reload":
                        Raw(start ? RemoteWeaponPackets.Reload(body.TransientId, weapon)
                            : RemoteWeaponPackets.ReloadLoopEnd(body.TransientId, weapon, false));
                        break;
                    case "heal": // HealingHud.AddHealingHud field bandage tag only
                        if (start) SendTunnel(connection, new MedicalEffectTag(id, id, 120583, 8886).WriteTo);
                        else SendTunnel(connection, new RemoveMedicalEffect(id, id).WriteTo);
                        break;
                    case "emote" when animation != 0:
                        Raw(start ? EmotePackets.Start(id, animation) : EmotePackets.Stop(id, animation));
                        break;
                }
            }
            if (action is "move" or "jump" or "crouch" || start)
            {
                Vector3 at = home;
                float speed = 0, yaw = angle + MathF.PI;
                uint? pose = null;
                if (action == "move" && frame >= 10)
                {
                    // CombatBot speed tiers. Return to the origin after each pass.
                    int step = (frame - 10) % 10;
                    speed = frame < 20 ? 1.3f : frame < 30 ? 4.3f : 6.03f;
                    at += right * (Math.Min(step, 10 - step) * speed / 10);
                    yaw = angle + (step < 5 ? 1 : -1) * MathF.PI / 2;
                    pose = frame >= 30 ? 0x10405u : 0x10401u; // BotMovement.Record
                }
                if (action == "crouch" && frame < 20)
                    pose = 0x0441u | MovementPostureBits.Mask(MovementPostureBits.Crouching);
                if (action == "jump" && frame < 10)
                {
                    at.Y += frame * (10 - frame) * 0.04f;
                    pose = MovementPostureBits.Mask(MovementPostureBits.Present) |
                        MovementPostureBits.Mask(MovementPostureBits.Airborne);
                }
                Raw(PeerSpawnWriter.PlayerUpdatePosition(body.TransientId,
                    BotMovement.Record(at, yaw, speed, Environment.TickCount64, pose)));
            }
            if (++frame == 40)
            {
                frame = 0;
                index = (index + 1) % DemoActions.Length;
            }
            if (!Later(connection, 100, Tick)) StopDemo(connection, state);
        }
        Tick();
        return ConsoleReply.Did("demo: " + mode);
    }
}
