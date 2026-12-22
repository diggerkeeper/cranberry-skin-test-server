using Cranberry.Transport;
using Cranberry.Zone.Emotes;
using Cranberry.Zone.World;

namespace Cranberry.Zone;

public sealed partial class ZoneService
{
    private void HandleEmote(SoeConnection connection, GatewaySessionState state, byte[] payload)
    {
        if (!EmotePackets.TryParseRequest(payload, out EmoteRequest request))
        {
            _log.Warn($"{connection} emote: malformed or unsupported request ({payload.Length} bytes)");
            return;
        }
        if (request.IsStart) StartEmote(connection, state, request.AnimationId);
        else if (state.ActiveEmoteAnimationId == request.AnimationId) StopEmote(connection, state);
    }

    private void StartEmote(SoeConnection connection, GatewaySessionState state, uint animationId)
    {
        // Only the twelve emotes on this character's F keys play. A request never grants control
        // over another character or arbitrary clips.
        if (!state.Emotes.TryGetAnimation(animationId, out AugustEmote emote)
            || state.Guid == 0 || !state.Authenticated
            || state.Match is not (MatchStep.Lobby or MatchStep.InMatch)
            || state.DeathSent || state.MountRequested
            || (state.Match == MatchStep.InMatch && state.Hitpoints == 0)
            || state.Fleet?.TryGetForOccupant(state.Guid, out _) == true)
            return;

        long now = Environment.TickCount64;
        // Bound key repeats without tying the gate to an assumed animation clip duration.
        if (state.LastEmoteStartAtMs is long last && now - last < 250)
            return;

        StopEmote(connection, state);
        state.ActiveEmoteAnimationId = animationId;
        state.LastEmoteStartAtMs = now;
        int viewers = SendEmote(connection, state, EmotePackets.Start(state.Guid, animationId));
        _log.Info($"{connection} emote: start {emote.Name} id={animationId} F{emote.SlotId}; locally predicted, {viewers} viewer(s)");
    }

    /// <summary>Appearance &gt; Emotes: put the clicked emote on the selected F key and keep it.</summary>
    private void HandleEmoteSelection(SoeConnection connection, GatewaySessionState state, byte[] payload)
    {
        if (!EmoteSelectionRequest.TryParse(payload, out var request) || !state.Authenticated)
        {
            _log.Warn($"{connection} emote: malformed selection ({payload.Length} bytes)");
            return;
        }
        // Defaults belong to everyone; the rest of the client's emotes are account items.
        if (_economy is not null && !AugustEmotes.DefaultSlots.Any(e => e.ItemDefinitionId == request.ItemDefinitionId)
            && !ReadAccountEconomy(state).Owns(request.ItemDefinitionId))
        {
            _log.Warn($"{connection} emote: refused unowned item {request.ItemDefinitionId}");
            return;
        }
        if (!state.Emotes.Set(request.SlotId, request.ItemDefinitionId))
        {
            _log.Warn($"{connection} emote: refused item {request.ItemDefinitionId} on slot {request.SlotId}");
            return;
        }
        state.Emotes.Save(_options.Skins.WardrobeStoreRoot, state.Guid, _log.Warn);
        // The same manager burst the Appearance editor gets when it opens; it carries the F-key map.
        SendSkinManagerState(connection, state);
        SendCharacterAppearance(connection, state, "emote selected");
        _log.Info($"{connection} emote: F{request.SlotId} is now item {request.ItemDefinitionId} "
            + EmoteLoadout.Items[request.ItemDefinitionId].Name);
    }

    private void StopEmote(SoeConnection connection, GatewaySessionState state, bool includeSelf = false)
    {
        if (state.ActiveEmoteAnimationId is not uint animationId) return;
        state.ActiveEmoteAnimationId = null;
        SendEmote(connection, state, EmotePackets.Stop(state.Guid, animationId), includeSelf);
        _log.Info($"{connection} emote: stop id={animationId}");
    }

    private int SendEmote(SoeConnection connection, GatewaySessionState state, byte[] packet, bool includeSelf = false)
    {
        // Native 140cca610/140cca740 already apply the request locally. Echoing it would
        // retrigger Emote or stop a new predicted animation with the previous EmoteExit.
        if (includeSelf) SendTunnel(connection, writer => writer.WriteRaw(packet));
        if (!_options.Peers.Relay || state.Peer is not PeerSession subject) return 0;
        _peers.CollectViewers(subject, _peerViewers);
        foreach (PeerViewer viewer in _peerViewers)
            viewer.Viewer.Sink.Send(packet);
        return _peerViewers.Count;
    }
}
