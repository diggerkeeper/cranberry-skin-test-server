using Cranberry.Zone;
using Cranberry.Zone.Emotes;

namespace Cranberry.Tests.Zone;

public sealed class LocalPanelTests
{
    [Theory]
    [InlineData("match lobby")]
    [InlineData("give 84 5")]
    [InlineData("play height 120")]
    [InlineData("play place PVResidential")]
    [InlineData("speed 1.25")]
    [InlineData("time 6:30")]
    [InlineData("wear off 25071")]
    [InlineData("car atv")]
    [InlineData("car 101")]
    public void ThePanelMaySendItsOwnRows(string line) => Assert.True(ZoneService.AllowedStudioAction(line));

    [Theory]
    [InlineData("raw 00")]
    [InlineData("evict someone")]
    [InlineData("tier me admin")]
    [InlineData("give 99999999999")]
    [InlineData("match start\n")]
    [InlineData("dummies 51")]
    [InlineData("car 1")]
    [InlineData("car x101")]
    public void NothingElseGetsThrough(string line) => Assert.False(ZoneService.AllowedStudioAction(line));

    [Fact]
    public void DropHeightStaysInRange()
    {
        Assert.Equal(LocalPlaySettings.MinimumHeight, new LocalPlaySettings { DropHeight = 1 }.Normalised().DropHeight);
        Assert.Equal(LocalPlaySettings.RetailHeight, new LocalPlaySettings { DropHeight = 9000 }.Normalised().DropHeight);
        Assert.False(new LocalPlaySettings { DropHeight = 850 }.Quick);
    }

    [Fact]
    public void AClickedEmoteReplacesTheSlotsEmote()
    {
        // Captured from the August client, 2026-12-22 23:03:38.
        Assert.True(EmoteSelectionRequest.TryParse(
            Convert.FromHexString("AC3601000000000000000100000001000000CF070000"), out var request));
        Assert.Equal(new EmoteSelectionRequest(1, 1999), request);

        var loadout = new EmoteLoadout();
        Assert.True(loadout.Set(request.SlotId, request.ItemDefinitionId));
        Assert.True(loadout.TryGetAnimation(20, out AugustEmote emote));
        Assert.Equal("BirdCannon", emote.Name);
        Assert.False(loadout.TryGetAnimation(2, out _));
        Assert.Equal(12, loadout.Slots.Count);
        Assert.False(loadout.Set(13, 1999));
        Assert.False(loadout.Set(1, 84));
    }

    [Fact]
    public void EveryDefaultEmoteIsAKnownItem() => Assert.All(AugustEmotes.DefaultSlots,
        e => Assert.Equal(e.AnimationId, EmoteLoadout.Items[e.ItemDefinitionId].AnimationId));
}
