using Cranberry.Transport;
using Cranberry.Zone.DevConsole;
using Cranberry.Zone.Inventory;

namespace Cranberry.Zone;

public sealed partial class ZoneService
{
    private static readonly bool StudioSingleFx =
        Environment.GetEnvironmentVariable("CRANBERRY_SINGLE_WORN_FX") == "1";

    // Optional diagnostic mode. Never change appearance rows, mesh, tint, or held weapon.
    internal static void LimitWornEffects(List<CharacterEquipmentAttachment> outfit)
    {
        bool kept = false;
        for (int i = 0; i < outfit.Count; i++)
        {
            var a = outfit[i];
            if (a.SlotId == AugustHeldWeapon.RightHandSlotId || a.EffectId == 0) continue;
            if (kept) outfit[i] = a with { EffectId = 0 };
            kept = true;
        }
    }

    /// <summary>
    /// The F8 panel lives in the launcher, beside the game. It drops one command line at a time into
    /// "action"; this answers with "reply" (what the command said) and keeps "state" current, so the
    /// panel shows real switches instead of guesses.
    /// </summary>
    private void StartStudioPanel(SoeConnection connection, GatewaySessionState state, ConsoleEngine engine)
    {
        if (state.StudioPanelStarted || LocalOwnerAccountId is null || state.AccountId != LocalOwnerAccountId ||
            !LocalManaged ||
            !Guid.TryParseExact(Environment.GetEnvironmentVariable("CRANBERRY_STUDIO_PANEL"), "N", out var id)) return;
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "H1Z1StudioHub", "jobs", id.ToString("N"));
        if (!Directory.Exists(folder)) return;
        string file = Path.Combine(folder, "action");
        try
        {
            File.WriteAllLines(Path.Combine(folder, "places"),
                _drop.Places(out _)?.Places.Where(p => p.AnchorNeighbours >= TownMarkers).Select(p => p.Area) ?? []);
            File.WriteAllLines(Path.Combine(folder, "skins"), CranberrySkinMods.PanelRows());
            File.WriteAllLines(Path.Combine(folder, "vehicles"), CranberrySkinMods.PanelVehicles());
            File.WriteAllText(Path.Combine(folder, "ready"), "1");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        state.StudioPanelStarted = true;
        string published = "";
        int replies = 0;

        void Publish(string name, string text)
        {
            string path = Path.Combine(folder, name);
            File.WriteAllText(path + ".new", text);
            File.Move(path + ".new", path, overwrite: true);
        }

        void ReadPanel()
        {
            if (connection.Tag != state || state.AccountId != LocalOwnerAccountId || !Directory.Exists(folder)) return;
            try
            {
                if (File.Exists(file) && new FileInfo(file).Length <= 64)
                {
                    string line = File.ReadAllText(file);
                    File.Delete(file);
                    if (AllowedStudioAction(line) && ResolveConsoleTier(connection, state) == ConsoleTier.Owner)
                        Publish("reply", $"{++replies}\n{RunPanelLine(connection, state, engine, line)}");
                    else
                    {
                        // A row the panel has and this list does not know must not end in silence (skin.23: own vehicles).
                        _log.Warn($"{connection} panel: refused '{line.ReplaceLineEndings(" ")}'");
                        Publish("reply", $"{++replies}\nnot allowed from this panel: {line.ReplaceLineEndings(" ")}");
                    }
                }
                string now = PanelState(state);
                if (now != published) Publish("state", published = now);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            catch (Exception ex) { _log.Warn("Studio panel: " + ex.GetType().Name + " " + ex.Message); }
            Later(connection, 200, ReadPanel);
        }
        Later(connection, 200, ReadPanel);
    }

    private string RunPanelLine(SoeConnection connection, GatewaySessionState state, ConsoleEngine engine, string line)
    {
        if (RunLocalPlay(connection, state, line) is { } own)
        {
            _log.Info($"{connection} panel: {line} -> {string.Join(" / ", own.Lines)}");
            return string.Join('\n', own.Lines);
        }
        var heard = new RecordingSurface();
        var ctx = BuildConsoleContext(connection, state, heard);
        engine.RefreshRefusals(ctx);
        var parts = line.Split(' ', 2);
        engine.ExecuteLine(ctx, state.DevConsole, parts[0], parts.Length == 2 ? parts[1] : "");
        return string.Join('\n', heard.All);
    }

    /// <summary>key=value lines the panel draws its switches from.</summary>
    private string PanelState(GatewaySessionState state)
    {
        var play = LocalPlay ?? new LocalPlaySettings();
        return FormattableString.Invariant($"""
            match={state.Match}
            bots={(play.Bots.Length > 0 ? play.Bots : "off")}
            botson={(play.Bots.Length > 0 ? "on" : "off")}
            gas={(play.Gas ? "on" : "off")}
            gasnow={(state.Gas is { Running: true } gas ? gas.Paused ? "paused" : "on" : "off")}
            height={play.DropHeight:0}
            place={(play.Place.Length == 0 ? "random" : play.Place)}
            god={(state.DevConsole.Invulnerable ? "on" : "off")}
            speed={state.DevConsole.SpeedMultiplier:0.##}
            """);
    }

    // The panel can only send what it has a button or a slider for.
    private static readonly System.Text.RegularExpressions.Regex PanelLine = new(
        @"\A(?:"
        + @"match (?:start|drop|status|lobby|end)|players|inv|where|heal|ammo|hood|gear|combat|help"
        + @"|gas (?:pause|resume|next|status|start|stop)"
        + @"|time (?:dawn|noon|dusk|night|freeze|reset|(?:[01]?[0-9]|2[0-3]):[0-5][0-9]|flow [0-9]{1,3})"
        + @"|sky (?:clear|cloudy|rain|fog|vivid|reset)"
        + @"|dummies (?:[1-9]|[1-4][0-9]|50|clear|dress (?:me|kit))|model(?: refresh| clear)?|skins"
        + @"|bots (?:spawn (?:[1-9]|[1-4][0-9]|50) (?:easy|normal|hard)|freeze|resume|clear|status|demo(?: (?:move|crouch|jump|aim|swap|reload|heal|emote|stop))?)"
        + @"|spectate (?:next|prev|free|stop)"
        + @"|target (?:spawn|clear)"
        + @"|kit (?:guns|meds|armour|throwables|pvp|ammo)|loot (?:airdrop|ring)|drop (?:hand|guns)"
        + @"|give [1-9][0-9]{0,9}(?: [1-9][0-9]{0,2})?|wear (?:off )?[1-9][0-9]{0,9}"
        + @"|godmode (?:on|off)|chute(?: [1-9][0-9]{1,3})?|speed [0-9](?:\.[0-9]{1,2})?|up(?: [1-9][0-9]{0,2})?"
        + @"|tp (?:back|[A-Za-z0-9]{2,40})|doors (?:open|close)"
        + @"|car (?:offroader|pickup|policecar|atv|[1-9][0-9]{2,5})|enter|exit|fuel 100|cars"
        + @"|play (?:quick|camera|gas (?:on|off)|height [0-9]{2,3}|place [A-Za-z0-9]{2,40}|carskin(?: off)?|bots (?:off|normal|novice)|royale (?:normal|novice))"
        + @")\z", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    internal static bool AllowedStudioAction(string text) => PanelLine.IsMatch(text)
        && text.Split(' ').All(word => !word.All(char.IsAsciiDigit) || uint.TryParse(word, out _));
}
