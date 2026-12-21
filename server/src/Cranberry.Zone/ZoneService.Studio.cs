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

    private void StartStudioPanel(SoeConnection connection, GatewaySessionState state, ConsoleEngine engine)
    {
        if (state.StudioPanelStarted || LocalOwnerAccountId is null || state.AccountId != LocalOwnerAccountId ||
            Environment.GetEnvironmentVariable("CRANBERRY_LOCAL_MANAGED") != "1" ||
            !Guid.TryParseExact(Environment.GetEnvironmentVariable("CRANBERRY_STUDIO_PANEL"), "N", out var id)) return;
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "H1Z1StudioHub", "jobs", id.ToString("N"));
        if (!Directory.Exists(folder)) return;
        string file = Path.Combine(folder, "action");
        try { File.WriteAllText(Path.Combine(folder, "ready"), "1"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        state.StudioPanelStarted = true;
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
                    {
                        var ctx = BuildConsoleContext(connection, state);
                        engine.RefreshRefusals(ctx);
                        var parts = line.Split(' ', 2);
                        engine.ExecuteLine(ctx, state.DevConsole, parts[0], parts.Length == 2 ? parts[1] : "");
                    }
                }
            }
            catch (Exception ex) { _log.Warn("Studio panel: " + ex.GetType().Name); }
            Later(connection, 300, ReadPanel);
        }
        Later(connection, 300, ReadPanel);
    }

    internal static bool AllowedStudioAction(string text) => text is
        "match start" or
        "match drop" or
        "match status" or
        "match lobby" or
        "match end" or
        "players" or
        "gas pause" or
        "gas resume" or
        "gas next" or
        "gas status" or
        "gas start" or
        "gas stop" or
        "time dawn" or
        "time noon" or
        "time dusk" or
        "time night" or
        "time freeze" or
        "time reset" or
        "sky clear" or
        "sky cloudy" or
        "sky rain" or
        "sky fog" or
        "sky vivid" or
        "sky reset" or
        "dummies 1" or
        "dummies 10" or
        "dummies dress me" or
        "dummies dress kit" or
        "dummies clear" or
        "model" or
        "model refresh" or
        "model clear" or
        "skins" or
        "bots spawn 1 easy" or
        "bots spawn 1 normal" or
        "bots spawn 1 hard" or
        "bots freeze" or
        "bots resume" or
        "bots clear" or
        "target spawn" or
        "target clear" or
        "bots status" or
        "heal" or
        "ammo" or
        "kit guns" or
        "kit meds" or
        "kit armour" or
        "kit throwables" or
        "kit pvp" or
        "loot airdrop" or
        "inv" or
        "godmode on" or
        "godmode off" or
        "chute" or
        "speed 2" or
        "speed 1" or
        "tp back" or
        "where" or
        "doors open" or
        "doors close" or
        "car offroader" or
        "car pickup" or
        "car policecar" or
        "car atv" or
        "enter" or
        "exit" or
        "fuel 100" or
        "cars"
        || System.Text.RegularExpressions.Regex.IsMatch(text, @"\Awear (off )?[1-9][0-9]{0,9}\z")
            && uint.TryParse(text.Split(' ')[^1], out _);
}
