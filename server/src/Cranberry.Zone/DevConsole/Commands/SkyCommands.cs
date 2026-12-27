namespace Cranberry.Zone.DevConsole.Commands;

/// <summary>/sky: switch clouds, fog and rain live for everyone on this server.</summary>
public static class SkyCommands
{
    public static CommandRegistry AddTo(CommandRegistry registry)
    {
        registry.Register(new ConsoleCommand
        {
            Name = "sky", Aliases = ["weather", "clouds"], Group = "world", Tier = ConsoleTier.Owner,
            Usage = "/sky [clear|retail|cloudy|rain|fog|vivid|none|<preset>|list|reset]",
            Summary = "switch the sky: clouds, fog and rain (live, for everyone)",
            Examples = ["/sky clear", "/sky cloudy", "/sky rain", "/sky none", "/sky list", "/sky reset"],
            Detail = ["clear = blue sky with scattered clouds; retail = the same with the August 2017 clouds as they were, in rows; cloudy/rain/fog = the client's own rainy-day clouds, with fog only for fog;",
                "none = Cranberry's default cloudless sky. The choice is sent at once and on every later zone and match until /sky reset."],
            Run = Run,
        });
        return registry;
    }

    private static ConsoleReply Run(CommandCall call)
    {
        if (call.Ctx.Sky is not { } sky) return ConsoleReply.Failed("sky switching is not wired on this build");
        if (call.Count > 1) return call.Usage();
        return sky(call.Line.Word(0) ?? "list");
    }
}
