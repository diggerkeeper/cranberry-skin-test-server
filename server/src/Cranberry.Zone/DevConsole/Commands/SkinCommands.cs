namespace Cranberry.Zone.DevConsole.Commands;

/// <summary>Wardrobe shortcuts for testing skins without the GEAR grid (local skin mods first).</summary>
public static class SkinCommands
{
    public static CommandRegistry AddTo(CommandRegistry registry)
    {
        registry.Register(new ConsoleCommand { Name = "wear", Aliases = ["skin"], Group = "items", Tier = ConsoleTier.Player,
            Usage = "/wear <reward id> | /wear off <reward id|category id>",
            Summary = "put a wardrobe skin on now (any owned or mod skin), or take one off; saved like a GEAR click",
            Run = Wear });
        registry.Register(new ConsoleCommand { Name = "skins", Aliases = ["mods"], Group = "items", Tier = ConsoleTier.Player,
            Usage = "/skins [text] [page]",
            Summary = "list skin ids to use with /wear: your own and ZEmu skins first, then the catalogue",
            Run = Skins });
        return registry;
    }

    private static ConsoleReply Wear(CommandCall call)
    {
        if (call.Count < 1 || call.Count > 2) return call.Usage();
        bool off = call.Line.Word(0, "").Equals("off", StringComparison.OrdinalIgnoreCase);
        string what = off ? call.Line.Word(1, "") : call.Line.Word(0, "");
        if (what.Length == 0) return call.Usage();
        return call.Ctx.Wear?.Invoke(what, off ? "off" : "on") ?? ConsoleReply.Failed("wardrobe unavailable");
    }

    private static ConsoleReply Skins(CommandCall call)
    {
        string filter = "";
        int page = 1;
        for (int i = 0; i < call.Count; i++)
        {
            if (call.Line.TryInt(i, out int n) && i == call.Count - 1 && n < 1000) page = n;
            else filter = (filter + " " + call.Line.Word(i, "")).Trim();
        }
        return call.Ctx.Skins?.Invoke(filter, Math.Max(1, page)) ?? ConsoleReply.Failed("wardrobe unavailable");
    }
}
