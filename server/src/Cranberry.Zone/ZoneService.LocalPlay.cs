using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Cranberry.Transport;
using Cranberry.Zone.DevConsole;
using Cranberry.Zone.Match;
using Cranberry.Zone.Vehicles;
using Cranberry.Zone.World.Doors;

namespace Cranberry.Zone;

/// <summary>
/// How a match opens on the owner's own PC (the F8 panel, "Match"). Testing a skin should not need a
/// minute under a parachute and a gas circle, so the local edition starts low over a town, without
/// gas, unless the owner asks for the retail opening. Hosted servers never read this.
/// </summary>
public sealed record LocalPlaySettings
{
    public const float MinimumHeight = 40f;
    public const float RetailHeight = 850f;

    /// <summary>Open the gas at the drop. Off: no circle, no damage, the whole map is playable.</summary>
    public bool Gas { get; init; }

    /// <summary>
    /// Metres above the landing point the canopy opens. The descent rate is the client's own
    /// (9.8 m/s hands off, about 45 m/s dived), so this is what decides how long the drop takes.
    /// 850 keeps the retail sky spawn.
    /// </summary>
    public float DropHeight { get; init; } = 60f;

    /// <summary>A place name from the map, or empty for a random town.</summary>
    public string Place { get; init; } = "";

    /// <summary>"" for a match without bots, or the field of the bot battle royale: "normal" (2017) or "novice" (2016).</summary>
    public string Bots { get; init; } = "";

    /// <summary>The panel's opening: a low drop on open ground beside a looting area.</summary>
    public bool Quick => Bots.Length == 0 && DropHeight < RetailHeight;

    public LocalPlaySettings Normalised() => this with
    {
        DropHeight = float.IsFinite(DropHeight) ? Math.Clamp(DropHeight, MinimumHeight, RetailHeight) : 60f,
        Place = Place ?? "",
        Bots = Bots is "normal" or "novice" ? Bots : "",
    };
}

public sealed partial class ZoneService
{
    private static readonly bool LocalManaged =
        Environment.GetEnvironmentVariable("CRANBERRY_LOCAL_MANAGED") == "1";

    /// <summary>Markers within the loot radius that make a place a town rather than a camp.</summary>
    private const int TownMarkers = 500;

    private LocalPlaySettings? _localPlay;

    private string? LocalPlayPath => string.IsNullOrWhiteSpace(_options.Skins.WardrobeStoreRoot)
        ? null : Path.Combine(_options.Skins.WardrobeStoreRoot, "local-play.json");

    /// <summary>The owner's choices, or null on any server that is not the managed local edition.</summary>
    private LocalPlaySettings? LocalPlay
    {
        get
        {
            if (!LocalManaged) return null;
            if (_localPlay is not null) return _localPlay;
            try
            {
                if (LocalPlayPath is { } path && File.Exists(path))
                    _localPlay = JsonSerializer.Deserialize<LocalPlaySettings>(File.ReadAllText(path))?.Normalised();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                _log.Warn("local play settings could not be read: " + ex.Message);
            }
            return _localPlay ??= new LocalPlaySettings();
        }
    }

    private void SetLocalPlay(LocalPlaySettings settings)
    {
        _localPlay = settings.Normalised();
        if (LocalPlayPath is not { } path) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(_localPlay));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn("local play settings could not be saved: " + ex.Message);
        }
    }

    /// <summary>Whether this match opens with gas; <c>/gas start</c> can still open it later.</summary>
    private bool GasAtDrop => _options.EnableGas && LocalPlay is not { Gas: false, Bots: "" };

    /// <summary>
    /// Moves a planned drop to the owner's choice: the named place or a random town, on the parking
    /// spot nearest its loot (open ground, not a roof), at the chosen height.
    /// </summary>
    private DropPlan LocalDrop(DropPlan plan)
    {
        // With bots only a named place counts: the height, the ring and the flight stay the retail ones.
        if (LocalPlay is not { } play || !play.Quick && !(play.Bots.Length > 0 && play.Place.Length > 0) || _drop.Places(out _) is not { Count: > 0 } places) return plan;

        DropPoi poi = plan.Poi;
        if (play.Place.Length > 0 && TeleportPlaces.Find(places, play.Place) is { Count: > 0 } named)
            poi = named[0];
        else if (!GasAtDrop)
        {
            var towns = places.Places.Where(p => p.AnchorNeighbours >= TownMarkers).ToArray();
            if (towns.Length > 0) poi = towns[(int)(plan.MatchSeed % (ulong)towns.Length)];
        }

        Vector3 ground = poi.Anchor;
        float nearest = 250f * 250f;
        foreach (ref readonly VehicleAnchor pad in VehicleAnchorData.Value.Anchors)
        {
            float x = pad.Position.X - poi.Anchor.X, z = pad.Position.Z - poi.Anchor.Z;
            float distance = x * x + z * z;
            if (distance >= nearest) continue;
            nearest = distance;
            ground = pad.Position;
        }

        return plan with
        {
            Poi = poi,
            Position = ground,
            AirPosition = ground with { Y = ground.Y + (play.Quick ? play.DropHeight : plan.DescentMetres) },
            MarkersWithinLootRadius = places.CountWithin(ground, _options.Drop.LootRadius),
            UsedAnchor = false,
        };
    }

    /// <summary>
    /// From the menu, a lobby or a finished match straight into a new one. The lobby itself cannot be
    /// skipped (the client builds the world there), so this waits for it and starts at once.
    /// </summary>
    private ConsoleReply QuickStart(SoeConnection connection, GatewaySessionState state, bool waitLobby = false)
    {
        if (state.Match == MatchStep.Lobby && state.PregameClientReady)
            return ConsoleStartMatch(connection, state);
        if (state.Match is MatchStep.InMatch or MatchStep.Ended)
        {
            ConsoleReply lobby = ConsoleAbandonMatch(connection, state, ended: false);
            if (state.Match != MatchStep.Transferring) return lobby;
        }
        else if (state.Match is not (MatchStep.Menu or MatchStep.Queued or MatchStep.Transferring or MatchStep.Zoning or MatchStep.Lobby))
            return ConsoleReply.Refused($"not now: {state.Match}");
        // From the menu the client has to press PLAY itself. Zoning it from here leaves it in its menu
        // state: it reopens the main menu inside the match and waits on the loading screen for ever.
        bool fromMenu = state.Match is MatchStep.Menu or MatchStep.Queued;

        int attempt = ++state.QuickStartAttempt;
        long until = Environment.TickCount64 + (fromMenu ? 600_000 : 90_000);
        long lobbySince = 0;
        // With bots the lobby is part of the game: it runs its normal countdown.
        if (waitLobby)
            return ConsoleReply.Did(fromMenu ? "press PLAY; the lobby is full of bots" : "loading a fresh match; the lobby is full of bots");
        void Wait()
        {
            if (state.QuickStartAttempt != attempt || Environment.TickCount64 > until
                || state.Match is MatchStep.Dropping or MatchStep.InMatch
                || (state.Match == MatchStep.Menu && !fromMenu)) return;
            // Give the client a moment on its feet: a drop in the same tick as the lobby arrival has no
            // finished world to leave.
            if (state.Match != MatchStep.Lobby || !state.PregameClientReady || !state.LobbyHudSent) lobbySince = 0;
            else if (lobbySince == 0) lobbySince = Environment.TickCount64;
            else if (Environment.TickCount64 - lobbySince >= 2500)
            {
                ConsoleStartMatch(connection, state);
                if (state.Match != MatchStep.Lobby) return;
            }
            Later(connection, 500, Wait);
        }
        Later(connection, 1500, Wait);
        return ConsoleReply.Did(fromMenu ? "press PLAY; the match then starts by itself" : "loading a fresh match; it starts by itself");
    }

    /// <summary>
    /// The panel's own actions, one word after "play". Returns null for anything that is not one.
    /// </summary>
    private ConsoleReply? RunLocalPlay(SoeConnection connection, GatewaySessionState state, string line)
    {
        if (LocalPlay is not { } play || !line.StartsWith("play ", StringComparison.Ordinal)) return null;
        string[] words = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        string value = words.Length > 2 ? words[2] : "";
        switch (words.Length > 1 ? words[1] : "")
        {
            case "quick":
                return QuickStart(connection, state);
            case "bots" when value is "off" or "normal" or "novice":
                SetLocalPlay(play with { Bots = value == "off" ? "" : value });
                if (value != "off") _ = RoyaleDataTask.Value;
                return ConsoleReply.Did(value == "off" ? "no bots from the next match on"
                    : $"the next match is a bot battle royale ({value}): 150 people, gas, retail drop height");
            case "royale" when value is "normal" or "novice":
                SetLocalPlay(play with { Bots = value });
                _ = RoyaleDataTask.Value;
                // A lobby that is already waiting is filled on the spot.
                if (state.Match == MatchStep.Lobby && RoyaleOf(state) is null)
                {
                    OpenRoyale(connection, state);
                    return ConsoleReply.Did("the lobby fills up; the match starts by itself, or with Start now");
                }
                return QuickStart(connection, state, waitLobby: true);
            case "gas" when value is "on" or "off":
                SetLocalPlay(play with { Gas = value == "on" });
                return ConsoleReply.Did(value == "on" ? "gas opens at the next drop" : "no gas from the next match on");
            case "height" when float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float height)
                && float.IsFinite(height):
                SetLocalPlay(play with { DropHeight = height });
                return ConsoleReply.Did($"next drop opens at {LocalPlay!.DropHeight:0} m");
            case "place" when value == "random":
                SetLocalPlay(play with { Place = "" });
                return ConsoleReply.Did("next drop: a random town");
            case "place" when _drop.Places(out _) is { } places && TeleportPlaces.Find(places, value) is { Count: > 0 } found:
                SetLocalPlay(play with { Place = found[0].Area });
                return ConsoleReply.Did($"next drop: {found[0].Area}");
            case "camera":
                return ResetView(connection, state);
            case "carskin":
                return CycleVehicleSkin(connection, state, value == "off");
            default:
                return ConsoleReply.Failed("unknown panel action");
        }
    }

    /// <summary>
    /// The client can keep its own character faded out after an in-place world change until the
    /// camera is pushed. A teleport onto the same spot rebuilds the camera around the character.
    /// </summary>
    private ConsoleReply ResetView(SoeConnection connection, GatewaySessionState state)
    {
        if (state.Match is not (MatchStep.Lobby or MatchStep.InMatch) || state.ChuteGuid != 0 || state.MountRequested
            || state.Fleet?.TryGetForOccupant(state.Guid, out _) == true
            || state.Movement.Player?.Position is not Vector3 here)
            return ConsoleReply.Failed("stand on foot in the lobby or a match first");
        var mark = new Vector4(here with { Y = here.Y + 0.1f }, 1f);
        SendTunnel(connection, writer => new UpdateLocation(mark, new Vector4(0, 0, 0, 1), Apply: true).WriteTo(writer));
        state.Dress.Forget();
        SendCharacterAppearance(connection, state, "view reset");
        PushCamera(connection, state, here);
        return ConsoleReply.Did("view reset; stand still for a second");
    }

    /// <summary>
    /// What brings a faded-out character back is the camera being pushed right up to it and let go again, as when
    /// one walks through a low doorway. Doors stand around the player for a moment and do just that, whatever way
    /// the camera looks. Only this client is told of them.
    /// </summary>
    private void PushCamera(SoeConnection connection, GatewaySessionState state, Vector3 here)
    {
        if (state.CameraDoorsUp) return;
        DoorKind kind = default;
        foreach (DoorKind one in DoorData.Value.Kinds)
        {
            if (kind.Name is null || one.Name == "ResidentialFront") kind = one;
        }
        if (kind.Name is null) return;
        state.CameraDoorsUp = true;
        var guids = new List<ulong>();
        for (int side = 0; side < 4; side++)
        {
            float turn = side * MathF.PI / 2;
            var away = new Vector3(MathF.Sin(turn), 0, MathF.Cos(turn));
            var along = new Vector3(MathF.Cos(turn), 0, -MathF.Sin(turn));
            // A door hangs on its own origin; one from either corner closes the side whichever way it reaches.
            foreach (float corner in (ReadOnlySpan<float>)[-1f, 1f])
            {
                ulong guid = _nextCloudAnchorGuid++;
                uint transient = _nextCloudAnchorTransientId++;
                var door = new AddLightweightDoor(guid, transient, DoorCollision.SpawnModelFor(kind, _options.DoorCollision),
                    here + away * 0.75f + along * (corner * 0.75f), corner < 0 ? turn : turn + MathF.PI, kind.DoorTableId, _options.DoorRotation);
                SendTunnel(connection, door.WriteTo);
                SendTunnel(connection, new LightweightToFullNpc(transient, guid).WriteTo);
                SendTunnel(connection, new SetCollidablePacket(guid, Collidable: false).WriteTo);
                SendTunnel(connection, new SetCollidablePacket(guid, Collidable: true).WriteTo);
                guids.Add(guid);
            }
        }
        Later(connection, 1200, () =>
        {
            state.CameraDoorsUp = false;
            foreach (ulong guid in guids) SendTunnel(connection, new RemovePlayer(guid).WriteTo);
        });
    }

    /// <summary>After a match-to-lobby return the character often stays faded out: reset once it has loaded.</summary>
    private void ResetViewAtLobby(SoeConnection connection, GatewaySessionState state)
    {
        if (!LocalManaged) return;
        long until = Environment.TickCount64 + 60_000;
        void Wait()
        {
            if (Environment.TickCount64 > until || state.Match is not (MatchStep.Transferring or MatchStep.Zoning or MatchStep.Lobby)) return;
            if (state.Match == MatchStep.Lobby && state.LobbyHudSent)
                Later(connection, 1200, () => { if (state.Match == MatchStep.Lobby) ResetView(connection, state); });
            else Later(connection, 500, Wait);
        }
        Later(connection, 1500, Wait);
    }

    /// <summary>Repaints the car the owner sits in, or the nearest one, with the next game paint.</summary>
    private ConsoleReply CycleVehicleSkin(SoeConnection connection, GatewaySessionState state, bool stock)
    {
        MatchVehicle? car = state.Fleet?.TryGetForOccupant(state.Guid, out MatchVehicle? mine) == true
            ? mine : NearestVehicle(state);
        if (car is null) return ConsoleReply.Failed("no vehicle near; spawn one first");
        uint kind = car.Definition.VehicleId;
        if (car.Definition.IsMod) return ConsoleReply.Failed("the looks of an own vehicle are chosen in the main menu, under Appearance, Vehicles");
        VehicleSkinChoice[] paints = [.. VehicleSkinCatalog.All.Where(s => s.VehicleId == kind)];
        if (paints.Length == 0) return ConsoleReply.Failed($"{car.Definition.Name} has no paints");
        uint current = car.SkinShaderGroup ?? VehicleShaderGroups.For(kind);
        int next = Array.FindIndex(paints, s => s.ShaderGroupId == current) + 1;
        uint shader = stock ? VehicleShaderGroups.For(kind) : paints[next % paints.Length].ShaderGroupId;
        if (shader == 0) return ConsoleReply.Failed("this vehicle's stock paint returns when it is spawned again");
        car.SkinShaderGroup = shader;
        SendVehicleControlToViewers(connection, state, car, writer =>
            VehicleSkinPackets.WriteNotify(writer, car.Guid, state.Guid, shader));
        return ConsoleReply.Did(stock ? $"{car.Definition.Name}: stock paint"
            : $"{car.Definition.Name}: paint {next % paints.Length + 1} of {paints.Length} (item {paints[next % paints.Length].ItemId})");
    }
}
