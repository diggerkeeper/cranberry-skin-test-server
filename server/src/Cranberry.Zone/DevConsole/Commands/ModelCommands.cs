namespace Cranberry.Zone.DevConsole.Commands;

/// <summary>/model: four mannequins in front of the player - front, left, right and back view - that copy him.</summary>
public static class ModelCommands
{
    public static CommandRegistry AddTo(CommandRegistry registry)
    {
        registry.Register(new ConsoleCommand
        {
            Name = "model", Aliases = ["mote", "mannequin", "models"], Group = "world", Tier = ConsoleTier.Owner,
            Gate = MatchGate.InMatch,
            Usage = "/model [distance=3.5] | /model refresh | /model clear",
            Summary = "four mannequins in front of you (front, left, right, back view) wearing and holding what you do",
            Examples = ["/model", "/model 5", "/model refresh", "/model clear"],
            Detail = ["They stand in a row in front of you, left to right: front view (facing you), left side, right side, back view.",
                "They wear exactly what you wear - nothing else - and hold the gun you hold, in your stance (H toggles it).",
                "A change of clothes, gun or stance follows by itself; /model refresh copies you again if anything looks behind.",
                "/model again replaces them where you now stand; /model clear removes them."],
            Run = Run,
        });
        return registry;
    }

    private static ConsoleReply Run(CommandCall call)
    {
        if (call.Ctx.Model is not { } model) return ConsoleReply.Failed("mannequins are not wired on this build");
        if (call.Count > 1) return call.Usage();
        string word = call.Line.Word(0) ?? "";
        if (word is "clear" or "refresh" or "r") return model(word == "r" ? "refresh" : word, 0);
        float distance = 3.5f;
        if (word != "" && (!call.Line.TryFloat(0, out distance) || !float.IsFinite(distance) || distance is < 1.5f or > 20))
            return call.Usage("distance must be 1.5-20 metres");
        return model("spawn", distance);
    }
}
