using Cranberry.Protocol;
using Cranberry.Transport;
using Cranberry.Zone.Appearance;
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
/// </summary>
public sealed partial class ZoneService
{
    /// <summary>CRANBERRY_WORN_PARTICLES=0 turns them off.</summary>
    private static readonly bool WornParticles =
        Environment.GetEnvironmentVariable("CRANBERRY_WORN_PARTICLES")?.Trim().ToLowerInvariant() is not ("0" or "false" or "off");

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
        var viewers = new List<PeerViewer>();
        _peers.CollectViewers(peer, viewers);
        foreach (PeerViewer viewer in viewers)
            if (viewer.Viewer.Sink is SessionPeerSink sink && sink.IsOpen)
                foreach (byte[] bytes in packets)
                    sink.Send(bytes);
    }
}
