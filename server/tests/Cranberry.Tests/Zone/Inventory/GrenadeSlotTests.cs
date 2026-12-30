using Cranberry.Zone;
using Cranberry.Zone.Inventory;
using Cranberry.Zone.Weapons;

namespace Cranberry.Tests.Zone.Inventory;

public sealed class GrenadeSlotTests
{
    private static PlayerInventory Fresh()
    {
        ulong guid = 0x8000;
        var inventory = new PlayerInventory(0x1234, () => ++guid,
            new InventoryOptions { StarterOutfit = [], WieldFirstWeapon = false });
        inventory.Bootstrap();
        return inventory;
    }

    [Theory]
    [InlineData(65u)]
    [InlineData(2235u)]
    [InlineData(2236u)]
    [InlineData(2237u)]
    [InlineData(14u)]
    [InlineData(1710u)]
    public void AThrowableGoesToKeyThreeAndLeavesTheFirstTwoToTheGuns(uint definition)
    {
        var inventory = Fresh();
        var placement = inventory.TryPickUp(definition, 1, out var grenade);
        Assert.Equal(InventoryPlacementKind.LoadoutSlot, placement.Kind);
        Assert.Equal(SurvivorLoadout.Wheel3, placement.LoadoutSlotId);
        Assert.Equal(SurvivorLoadout.Wheel1, inventory.TryPickUp(2229, 1, out _).LoadoutSlotId);
        Assert.Equal(SurvivorLoadout.Wheel2, inventory.TryPickUp(1374, 1, out _).LoadoutSlotId);

        Assert.True(inventory.TrySelectLoadoutSlot(SurvivorLoadout.Wheel3, out _));
        Assert.Equal(grenade!.Guid, inventory.WieldedItemGuid);

        // The slot change must still deliver a resolvable native throwable fire mode.
        var session = new WeaponSession(WeaponStageOptions.Default);
        Assert.NotNull(session.CreateTail(definition));
        Assert.True(AugustThrowables.TryGet(definition, out _));
    }

    [Fact]
    public void EverySlotTheServerFillsIsOneTheClientHas()
    {
        // LoadoutSlots.txt of the August client, loadout 17.
        uint[] client = [1, 2, 4, 5, 7, 10, 11, 12, 13, 14, 16, 25, 27, 28, 29, 38, 40, 41, 43, 45, 47, 48];
        foreach (uint slot in SurvivorLoadout.WheelOrder) Assert.Contains(slot, client);
        Assert.Contains(SurvivorLoadout.Throwables, client);
        Assert.Equal(client, LoadoutSlotTable.Slots(SurvivorLoadout.Id).Select(slot => slot.SlotId));
    }

    [Fact]
    public void OneIsReadyAndTheOthersAreInTheBag()
    {
        var inventory = Fresh();
        inventory.TryPickUp(65, 1, out var ready);
        foreach (uint next in new uint[] { 65, 2236, 14 })
        {
            Assert.Equal(InventoryPlacementKind.Container, inventory.TryPickUp(next, 1, out var carried).Kind);
            Assert.Equal(inventory.BaseBag!.Guid, carried!.ContainerGuid);
        }
        Assert.Equal(ready!.Guid, inventory.LoadoutSlots[SurvivorLoadout.Wheel3].Guid);
        Assert.False(inventory.LoadoutSlots.ContainsKey(SurvivorLoadout.Wheel1));
    }

    [Fact]
    public void AThirdGunSendsTheThrowableToTheBagUnlessItIsInTheHand()
    {
        var inventory = Fresh();
        inventory.TryPickUp(65, 1, out var grenade);
        inventory.TryPickUp(1374, 1, out _);
        inventory.TryPickUp(2229, 1, out _);
        var third = inventory.TryPickUp(1889, 1, out var gun);
        Assert.Equal(SurvivorLoadout.Wheel3, third.LoadoutSlotId);
        Assert.Equal(grenade!.Guid, third.DisplacedItemGuid);
        Assert.Equal(inventory.BaseBag!.Guid, grenade.ContainerGuid);
        Assert.Equal(gun!.Guid, inventory.LoadoutSlots[SurvivorLoadout.Wheel3].Guid);
        // With three guns the next one is carried, and it can still be put on a key by hand.
        Assert.Equal(InventoryPlacementKind.Container, inventory.TryPickUp(65, 1, out _).Kind);
        Assert.Equal(ItemActionKind.Refused, ItemVerbs.Equip(inventory, grenade, ItemUseOptionKind.EquipItem).Kind);
        Assert.Equal(SurvivorLoadout.Wheel2,
            ItemVerbs.Equip(inventory, grenade, ItemUseOptionKind.EquipItem, SurvivorLoadout.Wheel2).BoundLoadoutSlotId);

        var holding = Fresh();
        holding.TryPickUp(65, 1, out var held);
        holding.TryPickUp(1374, 1, out _);
        holding.TryPickUp(2229, 1, out _);
        Assert.True(holding.TrySelectLoadoutSlot(SurvivorLoadout.Wheel3, out _));
        holding.TryPickUp(1702, 1, out _);
        Assert.Equal(held!.Guid, holding.WieldedItemGuid);
    }

    [Fact]
    public void FinalThrowClearsOnlyItsSlotAndPreservesTheCarriedReserve()
    {
        var inventory = Fresh();
        inventory.TryPickUp(65, 1, out var grenade);
        Assert.Equal(InventoryPlacementKind.Container, inventory.TryPickUp(65, 1, out var reserve).Kind);
        Assert.Equal(1u, grenade!.Count); // August grenades have MAX_STACK_SIZE=1.
        Assert.NotEqual(grenade.Guid, reserve!.Guid);
        Assert.True(inventory.TrySelectLoadoutSlot(SurvivorLoadout.Throwables, out _));
        Assert.Equal(1u, inventory.RemoveUnits(grenade.Guid, 1));
        Assert.False(inventory.LoadoutSlots.ContainsKey(SurvivorLoadout.Throwables));
        Assert.Equal(1u, reserve.Count);
        Assert.Equal(inventory.BaseBag!.Guid, reserve.ContainerGuid);
        Assert.Equal(SurvivorLoadout.Throwables,
            ItemVerbs.Equip(inventory, reserve, ItemUseOptionKind.EquipItem).BoundLoadoutSlotId);
        Assert.Equal(SurvivorLoadout.Fists, inventory.CurrentLoadoutSlotId);
        Assert.Equal(0ul, inventory.WieldedItemGuid);
        Assert.True(inventory.TrySelectLoadoutSlot(SurvivorLoadout.Binoculars, out _));
        Assert.Equal(PlayerInventory.SurvivorBinocularsItemDefinitionId,
            inventory.LoadoutSlots[SurvivorLoadout.Binoculars].DefinitionId);
        Assert.True(inventory.TrySelectLoadoutSlot(SurvivorLoadout.Fists, out _));
        Assert.False(inventory.EquipmentSlots.ContainsKey(BodySlots.RightHand));
    }

    [Fact]
    public void HotkeysAreThoseOfTheClient()
    {
        string Key(uint slot) =>
            LoadoutSlotTable.TryGet(17, slot, out var found) ? found.SlotInputAction : "";
        Assert.Equal(["Slot1", "Slot2", "Slot3", "Slot4", "Slot5"], new[]
        {
            Key(SurvivorLoadout.Wheel1), Key(SurvivorLoadout.Wheel2), Key(SurvivorLoadout.Throwables),
            Key(SurvivorLoadout.Fists), Key(SurvivorLoadout.Binoculars),
        });
        Assert.True(LoadoutSlotTable.TryGet(17, SurvivorLoadout.Fists, out var fists));
        Assert.True(fists.Required);
        Assert.Equal(85u, fists.ItemId);
    }
}
