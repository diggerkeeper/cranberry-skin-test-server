using System.Text.Json;
using Cranberry.Protocol;

namespace Cranberry.Zone.Emotes;

/// <summary>
/// The Emotes page's click on a tile: Items.RequestSetEmoteItemByItemId (0xac, sub 0x36), 22 bytes.
/// Read off 45 live requests (2026-12-18..22): five dwords, the last one the clicked item. The first
/// is the collection, as in the skin requests; the fourth is the key the selection is stored under,
/// which for an emote is its F-key slot (a skin request carries its category there).
/// </summary>
public readonly record struct EmoteSelectionRequest(uint SlotId, uint ItemDefinitionId)
{
    public const byte SubOpcode = 0x36;
    public const int Length = 2 + 5 * sizeof(uint);

    public static bool TryParse(ReadOnlySpan<byte> packet, out EmoteSelectionRequest request)
    {
        request = default;
        if (packet.Length != Length || packet[0] != ZoneOpcodes.ItemsBase || packet[1] != SubOpcode) return false;
        request = new(BitConverter.ToUInt32(packet[14..18]), BitConverter.ToUInt32(packet[18..22]));
        return true;
    }
}

/// <summary>One character's twelve F-key emotes: the client's defaults with the player's choices on top.</summary>
public sealed class EmoteLoadout
{
    /// <summary>ClientItemDefinitions rows of CODE_FACTORY_NAME EmoteAnimation: item → PARAM1 (EmoteAnimations.ID).</summary>
    public static IReadOnlyDictionary<uint, (uint AnimationId, string Name)> Items { get; } =
        new Dictionary<uint, (uint, string)>
        {
            [1999] = (20, "BirdCannon"), [2000] = (21, "BootySlap"), [2001] = (22, "CrotchChop"), [2002] = (23, "CryBaby"),
            [2003] = (24, "Grind"), [2004] = (25, "PelvicThrust"), [2005] = (26, "SarcasmDance"), [2006] = (27, "ScrewYou2"),
            [2007] = (28, "ShimmyDance"), [2008] = (29, "WereNotWorthy"), [2438] = (30, "Beg"), [2439] = (31, "Fisticuffs"),
            [2440] = (33, "Hump"), [2441] = (32, "Flex"), [3154] = (34, "FlexPoint"), [3155] = (35, "ListenToTheCrowd"),
            [3276] = (2, "WaveHello"), [3277] = (7, "Applause"), [3278] = (8, "Beckon"), [3279] = (9, "CutThroat"),
            [3280] = (18, "TeaBag"), [3281] = (13, "Laugh"), [3282] = (15, "NoWay"), [3283] = (5, "Point"),
            [3284] = (10, "Salute"), [3285] = (6, "Agree"), [3286] = (11, "DanceA"), [3287] = (3, "WaveBye"),
            [3288] = (36, "AirGuitar"), [3289] = (37, "BasicSalute"), [3290] = (38, "BlowKiss"), [3291] = (39, "Bow"),
            [3292] = (40, "ButtScratchSniff"), [3293] = (41, "Cheer"), [3294] = (43, "Confused"), [3295] = (43, "Confused"),
            [3296] = (44, "Crazy"), [3297] = (45, "Cry"), [3298] = (46, "Curse"), [3299] = (47, "Curtsey"),
            [3300] = (48, "Doh"), [3301] = (49, "FingerWaggle"), [3302] = (50, "FistPump"), [3303] = (51, "Frustrated"),
            [3304] = (52, "Flustered"), [3305] = (53, "GetAttention"), [3306] = (54, "Glare"), [3307] = (55, "HandBeckon"),
            [3308] = (56, "HappyDance"), [3309] = (57, "Hot"), [3310] = (58, "IsItRaining"), [3311] = (59, "JumpHooray"),
            [3312] = (60, "Loser"), [3313] = (61, "LookAway"), [3314] = (63, "Moon"), [3315] = (63, "Moon"),
            [3316] = (64, "Neener"), [3317] = (65, "Orate"), [3318] = (66, "Pout"), [3319] = (67, "Ponder"),
            [3320] = (68, "Peer"), [3321] = (69, "RoyalWave"), [3322] = (70, "RudeSlap"), [3323] = (71, "Sad"),
            [3324] = (72, "Scold"), [3325] = (73, "ScrewYouA"), [3326] = (74, "Scream"), [3327] = (75, "ShakeFist"),
            [3328] = (76, "ShakeHead"), [3329] = (77, "Shame"), [3330] = (78, "ShieldEyes"), [3331] = (79, "ShiverDownSpine"),
            [3332] = (80, "ShrugDance"), [3333] = (81, "Sigh"), [3334] = (82, "SingleFingerWaggle"), [3335] = (83, "Sniff"),
            [3336] = (84, "Stretch"), [3337] = (85, "Square"), [3338] = (86, "Sulk"), [3339] = (87, "SwearOath"),
            [3340] = (88, "TeaBagB"), [3341] = (89, "TapFoot"), [3342] = (90, "TeabagLight"), [3343] = (91, "Threaten"),
            [3344] = (92, "Thanks"), [3345] = (93, "ThumbsDown"), [3346] = (94, "ThumbsUp"), [3347] = (95, "Victory"),
            [3348] = (96, "Violin"), [3349] = (97, "Whistle"), [3350] = (98, "Wave"), [3351] = (99, "Wince"),
            [3352] = (100, "WooHoo"), [3353] = (16, "HandsUp"), [3354] = (17, "Sit"), [3743] = (102, "Thriller"),
            [3819] = (101, "RaiseCrown"), [3877] = (4, "DoubleBird"), [3878] = (14, "No"), [4081] = (103, "CrownGold"),
            [4082] = (104, "CrownPlatinum"), [4083] = (105, "CrownDiamond"), [4084] = (106, "CrownRoyalty"), [4088] = (108, "CrownSilver"),
            [4089] = (107, "CrownBronze"), [4326] = (109, "ChickenDance"),
        };

    private readonly AugustEmote[] _slots = [.. AugustEmotes.DefaultSlots];

    public IReadOnlyList<AugustEmote> Slots => _slots;

    public bool Set(uint slotId, uint itemDefinitionId)
    {
        if (slotId is < 1 or > 12 || !Items.TryGetValue(itemDefinitionId, out var emote)) return false;
        _slots[slotId - 1] = new(slotId, itemDefinitionId, emote.AnimationId, emote.Name);
        return true;
    }

    public bool TryGetAnimation(uint animationId, out AugustEmote emote)
    {
        emote = Array.Find(_slots, slot => slot.AnimationId == animationId);
        return emote.SlotId != 0;
    }

    private static string PathFor(string root, ulong character) => Path.Combine(root, $"e-{character:x16}.json");

    public static EmoteLoadout Load(string? root, ulong character, Action<string>? log = null)
    {
        var loadout = new EmoteLoadout();
        if (string.IsNullOrWhiteSpace(root)) return loadout;
        try
        {
            string path = PathFor(root, character);
            if (File.Exists(path))
                foreach (var (slot, item) in JsonSerializer.Deserialize<Dictionary<uint, uint>>(File.ReadAllText(path)) ?? [])
                    loadout.Set(slot, item);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { log?.Invoke($"Emotes could not be restored: {ex.Message}"); }
        return loadout;
    }

    public void Save(string? root, ulong character, Action<string>? log = null)
    {
        if (string.IsNullOrWhiteSpace(root)) return;
        try
        {
            Directory.CreateDirectory(root);
            string path = PathFor(root, character);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(_slots.ToDictionary(s => s.SlotId, s => s.ItemDefinitionId)));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { log?.Invoke($"Emotes could not be saved: {ex.Message}"); }
    }
}
