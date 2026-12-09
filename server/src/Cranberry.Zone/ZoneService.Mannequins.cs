using System.Numerics;
using Cranberry.Transport;
using Cranberry.Zone.Combat;
using Cranberry.Zone.DevConsole;
using Cranberry.Zone.Weapons;
using Cranberry.Zone.World;

namespace Cranberry.Zone;

/// <summary>
/// /model: four mannequins in a row in front of the player - front, left, right and back view - for
/// looking at a skin from every side. Each is a practice-target body (the proven d5 + 94 01 + promote
/// path the dummies use) with the player's own body model, wearing exactly the dress other players see
/// on him (<see cref="PeerSession.Dress"/>: clothes, inventory helmet and armour, backpack, the gun in
/// hand, skins included) and nothing of the practice kit. The gun in his hand is registered on each one
/// with the same <c>82 15</c> pair a peer's enter burst uses, and his <c>0f 20 WeaponStance</c> (H) is
/// replayed under each mannequin's guid. Dress, gun and stance changes follow by themselves
/// (<see cref="SyncMannequins"/>, <see cref="MannequinStance"/>); /model refresh copies everything again.
/// </summary>
public sealed partial class ZoneService
{
    private static readonly (string View, float Turn)[] MannequinViews =
    [
        ("Front", MathF.PI),            // faces the player
        ("Left", -MathF.PI / 2),        // its left side towards the player
        ("Right", MathF.PI / 2),        // its right side towards the player
        ("Back", 0f),                   // faces away
    ];

    private const float MannequinSpacing = 1.4f;

    private ConsoleReply ConsoleModel(SoeConnection connection, GatewaySessionState state, string verb, float distance)
    {
        var standing = state.Combat.Targets.All.Where(t => t.IsMannequin).ToArray();
        if (verb == "clear" || verb == "spawn")
        {
            foreach (var target in standing)
            {
                SendTunnel(connection, w => new RemovePlayer(target.WorldGuid).WriteTo(w));
                state.FullNpcSent.Remove(target.WorldGuid);
                state.Combat.Targets.Remove(target);
            }
            if (verb == "clear")
                return standing.Length == 0 ? ConsoleReply.Failed("no mannequins standing") : ConsoleReply.Did("mannequins removed");
        }
        if (verb == "refresh")
        {
            if (standing.Length == 0) return ConsoleReply.Failed("no mannequins standing; /model puts four in front of you");
            int pieces = SyncMannequins(connection, state, rearm: true);
            return ConsoleReply.Did($"{standing.Length} mannequins copied you again ({pieces} pieces"
                + (state.Peer?.HeldWeaponDefinitionId is > 0 ? $", gun {state.Peer.HeldWeaponDefinitionId}" : ", empty hands")
                + (state.Peer?.WeaponStance is uint s ? $", stance {s}" : "") + ")");
        }

        if (state.DeathSent || state.VictorySent || state.Score.Settled || state.ChuteGuid != 0 || state.MountRequested
            || state.Movement.Player?.Position is not Vector3 origin)
            return ConsoleReply.Failed("enter a match and land before placing mannequins");
        if (state.Peer is not PeerSession peer || peer.Dress.Count == 0)
            return ConsoleReply.Failed("your outfit is not known yet; move or open your inventory once, then try again");

        float heading = state.Movement.Player.Orientation ?? 0f;
        float sin = MathF.Sin(heading), cos = MathF.Cos(heading);
        state.Score.PracticeSession = true;
        int health = _options.Combat.PracticeTargetHealth;
        for (int i = 0; i < MannequinViews.Length; i++)
        {
            // a row across the player's view, centred on his line of sight, left to right
            float side = (i - (MannequinViews.Length - 1) / 2f) * MannequinSpacing;
            float x = origin.X + sin * distance + cos * side;
            float z = origin.Z + cos * distance - sin * side;
            float y = origin.Y;
            try { if (BotGround(x, z) is float ground && float.IsFinite(ground)) y = ground; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }

            var (view, turn) = MannequinViews[i];
            var target = state.Combat.Targets.SpawnOne(new Vector3(x, y, z), heading + turn, health);
            target.View = view;
            target.Facing = WrapAngle(heading + turn);
            target.Name = view;
            target.ModelId = peer.ModelId != 0 ? peer.ModelId : _options.ModelIdFor(state.Gender);
            target.Outfit = peer.Dress;
            SendTunnel(connection, w => PracticeTargetKit.WriteSpawn(w, target));
            SendTunnel(connection, w => PracticeTargetKit.WriteDress(w, target));
            SendTunnel(connection, w => w.WriteRaw(PracticeTargetKit.FullCharacter(target)));
            ArmMannequin(connection, peer, target);
            FaceMannequin(connection, target);
            state.FullNpcSent.Add(target.WorldGuid);
            _log.Info($"{connection} model: {view} mannequin {target.WorldGuid} at {target.Position}");
        }
        state.Combat.TargetsArmed = true;
        return ConsoleReply.Did($"4 mannequins {distance:0.#} m in front of you: front, left, right, back; wearing your {peer.Dress.Count} pieces"
            + (peer.HeldWeaponDefinitionId != 0 ? " and holding your gun" : "") + ". /model refresh, /model clear");
    }

    /// <summary>The player's gun (or empty hands) and stance on one mannequin.</summary>
    private void ArmMannequin(SoeConnection connection, PeerSession peer, PracticeTarget target)
    {
        uint transient = target.TransientId;
        ulong weaponGuid = target.WorldGuid + 0x1000_0000;
        SendTunnel(connection, w => w.WriteRaw(RemoteWeaponPackets.Reset(transient, [])));
        if (peer.HeldWeaponItemGuid != 0 && peer.HeldWeaponDefinitionId != 0)
        {
            var weapon = PeerBurst.WeaponFor(peer.HeldWeaponDefinitionId);
            SendTunnel(connection, w => w.WriteRaw(RemoteWeaponPackets.AddWeapon(transient, weaponGuid, weapon)));
            if (weapon.FireGroups.Count > 0 && weapon.FireGroups[0].Modes.Count > 0)
                SendTunnel(connection, w => w.WriteRaw(RemoteWeaponPackets.SwitchFireMode(transient, weaponGuid, 0, 0)));
        }
        if (peer.WeaponStance is uint stance)
            SendTunnel(connection, w => new WeaponStance(target.WorldGuid, stance).WriteTo(w));
    }

    /// <summary>After the player's own dress changed: re-dress every mannequin, and re-arm on a gun change.</summary>
    private int SyncMannequins(SoeConnection connection, GatewaySessionState state, bool rearm)
    {
        if (state.Peer is not PeerSession peer) return 0;
        var mannequins = state.Combat.Targets.All.Where(t => t.IsMannequin && t.IsAlive).ToArray();
        foreach (var target in mannequins)
        {
            target.Outfit = peer.Dress;
            SendTunnel(connection, w => PracticeTargetKit.WriteDress(w, target));
            if (rearm) { ArmMannequin(connection, peer, target); FaceMannequin(connection, target); }
        }
        return peer.Dress.Count;
    }

    /// <summary>
    /// The facing a PC body shows comes from its movement record, not from the spawn's rotation
    /// (every mannequin stood the same way without this): one standing record with its own heading.
    /// </summary>
    private void FaceMannequin(SoeConnection connection, PracticeTarget target)
    {
        byte[] record = BotMovement.Record(target.Position, target.Facing, 0f, Environment.TickCount64);
        SendTunnel(connection, w => w.WriteRaw(PeerSpawnWriter.PlayerUpdatePosition(target.TransientId, record)));
    }

    private static float WrapAngle(float angle) => MathF.IEEERemainder(angle, MathF.Tau);

    /// <summary>The player's own stance report (H, aiming), replayed under each mannequin's guid.</summary>
    private void MannequinStance(SoeConnection connection, GatewaySessionState state, uint stance)
    {
        foreach (var target in state.Combat.Targets.All.Where(t => t.IsMannequin && t.IsAlive).ToArray())
            SendTunnel(connection, w => new WeaponStance(target.WorldGuid, stance).WriteTo(w));
    }
}
