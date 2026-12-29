using System.Numerics;
using Cranberry.Transport;
using Cranberry.Zone.DevConsole;

namespace Cranberry.Zone;

public sealed partial class ZoneService
{
    private void StopObservation(SoeConnection link, GatewaySessionState state, bool restore = true)
    {
        if (!state.RegularObserver) return;
        state.RegularObserver = state.HostedObserverActive = state.HostedFreeCamera = false;
        state.HostedSpectateTarget = 0;
        state.HostedCameraPosition = null;
        state.HostedObserverSequence++;
        if (state.Peer is { } peer)
        {
            peer.ObserverPosition = null;
            state.NextPeerInterestMs = 0;
            if (restore && link.State == ConnectionState.Open) RunPeerInterest(link, state, peer);
        }
        if (restore && link.State == ConnectionState.Open && state.Movement.Player?.Position is Vector3 p)
            SendTunnel(link, new UpdateLocation(new Vector4(p, 1), new Vector4(0, 0, 0, 1), Apply: true).WriteTo);
    }

    private void EndObservationRound(GatewaySessionState winner)
    {
        if (winner.HostedGameId != null) return;
        var key = BotKey(winner);
        foreach (var (link, viewer) in _throwableSessions.Values)
        {
            if (BotKey(viewer) != key || viewer.HostedGameId != null) continue;
            viewer.ObservationEnded = true;
            StopObservation(link, viewer);
            StopDemo(link, viewer);
        }
    }

    private void LostSubject(GatewaySessionState victim, ulong guid, ulong killer)
    {
        foreach (var (link, viewer) in _throwableSessions.Values)
            if (viewer.RegularObserver && viewer.HostedSpectateTarget == guid && BotKey(viewer) == BotKey(victim))
                Spectate(link, viewer, "refresh", killer);
    }

    private ConsoleReply Spectate(SoeConnection link, GatewaySessionState state, string action, ulong killer = 0)
    {
        if (action == "stop")
        {
            StopObservation(link, state);
            return ConsoleReply.Did("spectating stopped");
        }
        bool refresh = action == "refresh";
        if (state.ObservationEnded || state.HostedGameId != null || !state.DeathSent || state.VictorySent || state.LogoutPrepared
            || state.Match is not (MatchStep.InMatch or MatchStep.Ended) || link.State != ConnectionState.Open
            || (refresh && !state.RegularObserver))
        {
            StopObservation(link, state);
            return ConsoleReply.Refused("only after elimination in a regular match");
        }
        if (!refresh && action is not ("next" or "prev" or "free"))
            return ConsoleReply.Failed("use /watchround next, prev, free or stop");

        var key = BotKey(state);
        var choices = new List<(ulong Id, Vector3 At)>();
        bool restricted = IsTeamMode(state) && TeamMembers(state).Any(m => m != state && !m.DeathSent
            && !m.VictorySent && !m.LogoutPrepared && m.Match is MatchStep.InMatch or MatchStep.Dropping);
        var royale = RoyaleOf(state);
        ulong squad = IsTeamMode(state) ? TeamGuid(state) : 0;
        // Bots who play in his squad are living team mates like any other.
        restricted |= squad != 0 && royale?.Sim.Bots.Any(b => b.Team == squad && b.Body.IsAlive) == true;
        foreach (var (other, member) in _throwableSessions.Values)
        {
            if (member == state || BotKey(member) != key || member.HostedGameId != null
                || member.DeathSent || member.VictorySent || member.LogoutPrepared || member.Hitpoints == 0
                || other.State != ConnectionState.Open || member.Match != MatchStep.InMatch
                || (restricted && !AreTeammates(state, member))) continue;
            var at = member.Fleet?.TryGetForOccupant(member.Guid, out var car) == true
                ? car?.Position : WorldStreamPosition(member);
            if (at is Vector3 p) choices.Add((member.Guid, p));
        }
        if (!restricted && _botWorlds.TryGetValue(key, out var world))
            foreach (var bot in world.Bots)
                if (bot.Body.IsAlive) choices.Add((bot.Body.WorldGuid, bot.Body.Position));

        if (royale is not null)
            foreach (var bot in royale.Sim.Bots)
                if (bot.Body.IsAlive && (!restricted || bot.Team == squad)) choices.Add((bot.Id, bot.Position));

        if (restricted && (choices.Count == 0 || action == "free"))
        {
            if (choices.Count == 0) StopObservation(link, state);
            return ConsoleReply.Refused("only living teammates may be followed");
        }
        bool free = action == "free" || choices.Count == 0 || (refresh && state.HostedFreeCamera && !restricted);
        ulong target = 0;
        Vector3? position = state.HostedCameraPosition ?? state.Movement.Player?.Position;
        if (!free)
        {
            choices.Sort((a, b) => a.Id.CompareTo(b.Id));
            int i = choices.FindIndex(c => c.Id == state.HostedSpectateTarget);
            if (refresh && i < 0 && killer != 0) i = choices.FindIndex(c => c.Id == killer);
            if (i < 0)
            {
                i = action == "prev" ? choices.Count - 1 : choices.FindIndex(c => c.Id > state.HostedSpectateTarget);
                if (i < 0) i = 0;
            }
            else if (!refresh) i = (i + (action == "prev" ? -1 : 1) + choices.Count) % choices.Count;
            (target, position) = choices[i];
        }
        if (position is not Vector3 destination) return ConsoleReply.Failed("no camera position");
        if (refresh && state.HostedSpectateTarget == target && state.HostedFreeCamera == free)
        {
            if (!free && destination != state.HostedCameraPosition)
                SetHostedCameraPosition(link, state, destination, teleport: true);
        }
        else
        {
            state.RegularObserver = true;
            BeginObservation(link, state, target, free, destination);
        }
        return ConsoleReply.Did(free ? "free camera" : $"watching {target}");
    }
}
