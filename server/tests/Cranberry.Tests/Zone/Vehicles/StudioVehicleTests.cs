using System.Numerics;
using Cranberry.Zone;
using Cranberry.Zone.DevConsole.Commands;
using Cranberry.Zone.Vehicles;

namespace Cranberry.Tests.Zone.Vehicles;

/// <summary>Vehicles of the user's own (H1Z1 Asset Studio, mods/new-vehicles.json).</summary>
public sealed class StudioVehicleTests
{
    private static readonly CranberrySkinMods.ModNewVehicle Fast =
        new(101, 2, 30012, "Studio_Vehicle_Fast.adr", "Fast One", Seats: 3, Move: 1010, Speed: 150, Health: 200, Fuel: 50, Share: 40);

    private static VehicleRoster With(params CranberrySkinMods.ModNewVehicle[] mods) => VehicleRoster.LoadDefault().With(mods);

    [Fact]
    public void ItsLampsHornSmokeAndWreckAreItsOwn()
    {
        var mod = Fast with { Lights = 6030, Boost = 6028, Damage = [6031, 0, 6033, 6034], Wreck = 30013, Horn = 5558 };
        VehicleDefinition own = With(mod).Require(101), plain = With(Fast).Require(101);
        Assert.Equal((6030u, 6028u, 5558u, 30013u), (own.HeadlightsEffect, own.BoostEffect, own.HornEffect, own.WreckModel));
        Assert.Equal((6031u, 324u, 6033u, 6034u), (own.DamageStageEffect(1), own.DamageStageEffect(2), own.DamageStageEffect(3), own.DamageStageEffect(4)));
        Assert.Equal((321u, 319u, 5557u, 9315u, 325u), (plain.HeadlightsEffect, plain.BoostEffect, plain.HornEffect, plain.WreckModel, plain.DamageStageEffect(1)));
        Assert.Equal(0u, With(mod with { Silent = true }).Require(101).HornEffect);
    }

    [Fact]
    public void ItHasItsOwnNumbersAndIsBuiltLikeItsBase()
    {
        VehicleRoster roster = With(Fast);
        VehicleDefinition own = roster.Require(101), truck = roster.Require(2);
        Assert.Equal(5, roster.Count);
        Assert.Equal(2u, own.BaseId);
        Assert.True(own.IsMod);
        Assert.Equal(30012u, own.ModelId);
        Assert.Equal(truck.DestroyedModelId, own.DestroyedModelId);
        Assert.Equal(3, own.SeatCount);
        Assert.True(own.DriverSeat.IsDriver);
        Assert.All(own.Seats, seat => Assert.True(seat.LoopNextSeatIndex < own.SeatCount));
        Assert.Equal(truck.DriveModes.Select(m => m.MoveInfoId - 20 + 1010), own.DriveModes.Select(m => m.MoveInfoId));
        Assert.Equal(truck.DriveModes[0].MaxForward * 1.5f, own.DriveModes[0].MaxForward);
        Assert.False(truck.IsMod);
        Assert.Equal(truck.VehicleId, truck.BaseId);
    }

    [Fact]
    public void ATakenNumberOrAnUnknownBaseIsLeftOut()
    {
        Assert.Equal(4, With(Fast with { Id = 3 }, Fast with { Base = 13 }).Count);
        Assert.Equal(5, With(Fast, Fast with { Name = "Twin" }).Count);
    }

    [Fact]
    public void SharedNumbersPointAtTheBase()
    {
        VehicleDefinition own = With(Fast with { Move = 20, Speed = 100 }).Require(101);
        Assert.Equal(VehicleRoster.LoadDefault().Require(2).DriveModes, own.DriveModes);
    }

    [Fact]
    public void ItTakesItsShareOfTheBasesPlacesAndNoOthers()
    {
        VehicleAnchorSet anchors = VehicleAnchorSet.LoadDefault();
        var options = new VehicleSpawnPlanOptions { SpawnChance = 1 };
        var before = VehicleSpawnPlanner.Plan(anchors, VehicleRoster.LoadDefault(), 42, options);
        var after = VehicleSpawnPlanner.Plan(anchors, With(Fast), 42, options, [Fast]);
        Assert.Equal(before.Count, after.Count);
        int trucks = before.Count(car => car.VehicleId == 2), own = after.Count(car => car.VehicleId == 101);
        Assert.InRange(own / (double)trucks, .25, .55);
        foreach (var (was, now) in before.Zip(after))
        {
            Assert.Equal(was.Position, now.Position);
            if (was.VehicleId != 2) Assert.Equal(was, now);
        }

        Assert.Equal(before, VehicleSpawnPlanner.Plan(anchors, With(Fast), 42, options, [Fast with { Share = 0 }]));
    }

    [Fact]
    public void HealthAndFuelLastByItsNumbers()
    {
        VehicleRoster roster = With(Fast);
        var fleet = new VehicleFleet(roster);
        var own = new MatchVehicle(1, 1, roster.Require(101), Vector3.Zero, 0, 100_000, 5_000);
        var truck = new MatchVehicle(2, 2, roster.Require(2), Vector3.Zero, 0, 100_000, 5_000);
        fleet.Add(own);
        fleet.Add(truck);
        fleet.Damage(own, 1_000);
        fleet.Damage(truck, 1_000);
        Assert.Equal(99_500u, own.Health);
        Assert.Equal(99_000u, truck.Health);
        own.EngineOn = truck.EngineOn = true;
        fleet.BurnFuel(1);
        Assert.Equal((5_000 - truck.Fuel) * 2, 5_000 - own.Fuel, 2);
    }

    [Fact]
    public void ItIsCalledByItsNumberOrItsName()
    {
        var words = VehicleCommands.ModWords(Fast).ToArray();
        Assert.Equal(["101", "FastOne"], words.Select(w => w.Word));
        Assert.All(words, w => Assert.Equal(101u, w.VehicleId));
    }
}
