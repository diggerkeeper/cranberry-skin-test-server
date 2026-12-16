namespace Cranberry.Zone.DevConsole.Commands;

public static class TimeCommands
{
    public static CommandRegistry AddTo(CommandRegistry registry)
    {
        registry.Register(new ConsoleCommand
        {
            Name = "time", Group = "world", Tier = ConsoleTier.Owner,
            Usage = "/time [0-23[:mm]|dawn|noon|dusk|night|flow <rate>|freeze|reset]",
            Summary = "show or set the UTC sky clock for everyone",
            Examples = ["/time", "/time 6:30", "/time dusk", "/time flow 60", "/time freeze", "/time reset"],
            Detail = ["Hours and presets freeze the sky at the chosen time. Dawn/noon/dusk/night = 06/12/18/22 UTC.",
                "Flow uses game seconds per real second. Reset freezes noon. Re-enter the zone if the sky stays unchanged."],
            Run = call => call.Ctx.Time is { } time
                ? time(call.Line.Tokens) ?? call.Usage()
                : ConsoleReply.Failed("sky clock is not wired on this build"),
        });
        return registry;
    }
}
