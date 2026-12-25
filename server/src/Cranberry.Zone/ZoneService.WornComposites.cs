using Cranberry.Protocol;
using Cranberry.Transport;
using Cranberry.Zone.Appearance;
using Cranberry.Zone.Combat;
using Cranberry.Zone.Inventory;
using Cranberry.Zone.Vehicles;
using Cranberry.Zone.World;

namespace Cranberry.Zone;

/// <summary>
/// The particles of worn skins: the mist around a frost unicorn, a burning pumpkin, a mask's smoke.
/// The client's ClientItemDefinitions names them (COMPOSITE_EFFECT_ID), but it shows an effect on a
/// person only when the server puts it there, the way fire and bleeding are put there. This follows
/// what is worn: whenever the dress goes out, effects that are new are added and ones that are gone
/// removed, for the wearer and for everybody who sees them.
/// <para>
/// The effects hang on bones (a demon mask's glow on L_eye and R_eye). The client puts the body together anew after
/// every dress packet and needs a moment for it; an effect that was started before, or that hung on the old body, stands
/// beside the head and does not move with it, or is not seen at all. So they are put on again once the body stands.
/// </para>
/// </summary>
public sealed partial class ZoneService
{
    /// <summary>CRANBERRY_WORN_PARTICLES=0 turns them off.</summary>
    private static readonly bool WornParticles =
        Environment.GetEnvironmentVariable("CRANBERRY_WORN_PARTICLES")?.Trim().ToLowerInvariant() is not ("0" or "false" or "off");

    /// <summary>When the body stands after a dress packet: on a quick client, and on one that still loads the map.</summary>
    private static readonly int[] BodyReadyMs = [900, 4000];

    /// <summary>Hang the effects of one body on it again, on one client.</summary>
    private void HangComposites(SoeConnection link, ulong guid, Func<IReadOnlyCollection<uint>> effects)
    {
        foreach (uint effect in effects())
            SendTunnel(link, new RemoveEffectTagCompositeEffect(guid, effect).WriteTo);
        Later(link, 80, () =>
        {
            foreach (uint effect in effects())
                SendTunnel(link, new AddEffectTagCompositeEffect(guid, effect).WriteTo);
        });
    }

    /// <summary>The body of this person was just dressed: once it stands, its effects are hung on it, wherever it is seen.</summary>
    private void SettleWornComposites(SoeConnection connection, GatewaySessionState state)
    {
        int turn = ++state.WornCompositesTurn;
        foreach (int ms in BodyReadyMs)
            Later(connection, ms, () =>
            {
                if (state.WornCompositesTurn != turn || state.WornComposites.Count == 0
                    || state.Match is not (MatchStep.Menu or MatchStep.Lobby or MatchStep.InMatch)) return;
                HangComposites(connection, state.Guid, () => state.WornComposites);
                if (state.Match == MatchStep.Menu || state.Peer is not { } peer) return;
                var viewers = new List<PeerViewer>();
                _peers.CollectViewers(peer, viewers);
                foreach (PeerViewer viewer in viewers)
                    if (viewer.Viewer.Sink is SessionPeerSink sink && sink.IsOpen)
                        HangComposites(sink.Connection, state.Guid, () => state.WornComposites);
            });
    }

    /// <summary>Another person has come into view of this client, wearing effects.</summary>
    private void SettlePeerComposites(SoeConnection viewer, GatewaySessionState subject)
    {
        foreach (int ms in BodyReadyMs)
            Later(viewer, ms, () =>
            {
                if (subject.Match is MatchStep.Lobby or MatchStep.InMatch)
                    HangComposites(viewer, subject.Guid, () => subject.WornComposites);
            });
    }

    /// <summary>A dummy or mannequin wears what a player wears: with the same effects. Null: its own kit, without.</summary>
    private void DressTargetComposites(SoeConnection connection, PracticeTarget target, GatewaySessionState? like)
    {
        uint[] wanted = like is null || !WornParticles ? [] : [.. like.WornComposites];
        foreach (uint gone in target.Composites.Except(wanted))
            SendTunnel(connection, new RemoveEffectTagCompositeEffect(target.WorldGuid, gone).WriteTo);
        target.Composites = wanted;
        if (wanted.Length == 0) return;
        foreach (int ms in BodyReadyMs)
            Later(connection, ms, () =>
            {
                if (target.IsAlive && ReferenceEquals(target.Composites, wanted))
                    HangComposites(connection, target.WorldGuid, () => target.IsAlive ? target.Composites : []);
            });
    }

    private static HashSet<uint> CompositesWorn(GatewaySessionState state)
    {
        var found = new HashSet<uint>();
        void Take(uint reward)
        {
            uint effect = CranberrySkinMods.CompositeFor(reward);
            if (effect != 0) found.Add(effect);
        }

        PlayerInventory? inventory = state.Match == MatchStep.Menu ? null : state.Inventory;
        if (inventory is not null)
            foreach (KeyValuePair<uint, InventoryItemInstance> equipped in inventory.EquipmentSlots)
                if (equipped.Key != BodySlots.RightHand)
                    Take(equipped.Value.DisplayDefinitionId);
        foreach (AugustSkinCatalogEntry entry in state.Wardrobe.WornSnapshot())
            if (inventory is null ? entry.EquipmentSlotId != state.MenuShown.Slot
                    : !inventory.ManagedEquipmentSlots.Contains(entry.EquipmentSlotId))
                Take(entry.RewardItemId);
        if (inventory is null) Take(state.MenuShown.Reward);
        return found;
    }

    /// <summary>Bring the effects on this person in line with what they wear.</summary>
    private void SyncWornComposites(SoeConnection connection, GatewaySessionState state)
    {
        if (!WornParticles || !CranberrySkinMods.AnyComposites
            || state.Match is not (MatchStep.Menu or MatchStep.Lobby or MatchStep.InMatch)) return;
        bool menu = state.Match == MatchStep.Menu;
        if (state.WornCompositesInMenu != menu)             // back in the menu: another actor
        {
            state.WornComposites = [];
            state.WornCompositesInMenu = menu;
        }

        HashSet<uint> wanted = CompositesWorn(state);
        if (wanted.Count != 0) SettleWornComposites(connection, state);
        if (wanted.SetEquals(state.WornComposites)) return;
        var packets = new List<byte[]>();
        void Send(Action<PacketWriter> write, int length)
        {
            SendTunnel(connection, write);
            using var packet = new PacketWriter(length);
            write(packet);
            packets.Add(packet.Written.ToArray());
        }

        foreach (uint gone in state.WornComposites.Except(wanted))
            Send(new RemoveEffectTagCompositeEffect(state.Guid, gone).WriteTo, RemoveEffectTagCompositeEffect.Length);
        foreach (uint added in wanted.Except(state.WornComposites))
            Send(new AddEffectTagCompositeEffect(state.Guid, added).WriteTo, AddEffectTagCompositeEffect.Length);

        state.WornComposites = wanted;
        _log.Info($"{connection} worn particles: {(wanted.Count == 0 ? "none" : string.Join(',', wanted))}");
        if (menu || state.Peer is not { } peer) return;
        foreach (PracticeTarget mannequin in state.Combat.Targets.All.Where(t => t.IsMannequin && t.IsAlive).ToArray())
            DressTargetComposites(connection, mannequin, state);
        var viewers = new List<PeerViewer>();
        _peers.CollectViewers(peer, viewers);
        foreach (PeerViewer viewer in viewers)
            if (viewer.Viewer.Sink is SessionPeerSink sink && sink.IsOpen)
                foreach (byte[] bytes in packets)
                    sink.Send(bytes);
    }
}
