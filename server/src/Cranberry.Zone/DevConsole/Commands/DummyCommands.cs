namespace Cranberry.Zone.DevConsole.Commands;

/// <summary>/dummies: scatter standing practice dummies in front of the player.</summary>
public static class DummyCommands
{
    public static CommandRegistry AddTo(CommandRegistry registry)
    {
        registry.Register(new ConsoleCommand
        {
            Name = "dummies", Aliases = ["dummy", "jiaren"], Group = "world", Tier = ConsoleTier.Owner,
            Gate = MatchGate.InMatch,
            Usage = "/dummies [count=10] [spread=20] [rank] [me] | /dummies dress me|kit | /dummies clear",
            Summary = "scatter practice dummies in front of you, in the practice kit or in your own outfit",
            Examples = ["/dummies", "/dummies 30", "/dummies 15 40", "/dummies 10 20 gold", "/dummies 10 me",
                "/dummies dress me", "/dummies clear"],
            Detail = ["Dummies stand still at random spots and facings, 3 m to 3 m + spread ahead and spread wide, at least 1.5 m apart.",
                "me: they wear what you wear (wardrobe skins, imported skins, your weapon skin). dress me / dress kit re-dresses the standing ones.",
                "Each call adds more (up to 50 standing); /dummies clear or /target clear removes them. Kills award points like /target."],
            Run = Run,
        });
        return registry;
    }

    private static ConsoleReply Run(CommandCall call)
    {
        if (call.Ctx.Dummies is not { } dummies) return ConsoleReply.Failed("dummies are not wired on this build");
        if (call.Line.Word(0) == "clear") return call.Count > 1 ? call.Usage("clear takes no extra arguments") : dummies(0, 0, null, false);
        if (call.Line.Word(0) == "dress")
        {
            if (call.Ctx.DummyDress is not { } dress) return ConsoleReply.Failed("dressing dummies is not wired on this build");
            return call.Count == 2 ? dress(call.Line.Word(1) ?? "") : call.Usage("use /dummies dress me or /dummies dress kit");
        }
        // "me" may close any form: /dummies me, /dummies 10 me, /dummies 10 20 gold me
        int words = call.Count;
        bool me = words > 0 && call.Line.Word(words - 1) == "me";
        if (me) words--;
        int count = 10;
        float spread = 20;
        if (words > 0 && (!call.Line.TryInt(0, out count) || count is < 1 or > 50))
            return call.Usage("count must be a whole number from 1 to 50");
        if (words > 1 && (!call.Line.TryFloat(1, out spread) || !float.IsFinite(spread) || spread is < 3 or > 100))
            return call.Usage("spread must be 3-100 metres");
        if (words > 3) return call.Usage();
        return dummies(count, spread, words > 2 ? call.Line.Word(2) : null, me);
    }
}
