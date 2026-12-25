using System.Buffers.Binary;
using Cranberry.Zone;

namespace Cranberry.Tests.Zone.Appearance;

/// <summary>mods/appearance.bin beside the release's own table: no item map twice, else no skin has colours.</summary>
public class SkinModAppearanceTests
{
    private static byte[] Packet(params (uint Item, uint Row)[] maps)
    {
        using var packet = new MemoryStream();
        void Number(uint value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
            packet.Write(bytes);
        }
        packet.Write([1, 2]);
        Number(0);
        Number((uint)maps.Length);
        foreach ((uint item, uint row) in maps)
        {
            Number(item);
            Number(1);
            Number(row);
        }
        Number(0);
        return packet.ToArray();
    }

    [Fact]
    public void AnItemTheReleaseHasAlreadyIsReplacedNotAddedAgain()
    {
        byte[] merged = CranberrySkinMods.Merge(
            Packet((4107, 1), (4108, 2)), Packet((4108, 90), (4108, 91), (25001, 92)), out string note);

        Assert.Equal(Packet((4107, 1), (4108, 90), (25001, 92)), merged);
        Assert.Contains("2 item map(s) were there twice", note);
    }

    [Fact]
    public void AModWithItemsOfItsOwnIsAppended()
    {
        byte[] merged = CranberrySkinMods.Merge(Packet((4107, 1)), Packet((25001, 92)), out string note);

        Assert.Equal(Packet((4107, 1), (25001, 92)), merged);
        Assert.DoesNotContain("twice", note);
    }
}
