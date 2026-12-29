using System.Numerics;
using Cranberry.Zone;
using Cranberry.Zone.Combat;
using Cranberry.Zone.Movement;

namespace Cranberry.Tests.Zone.Combat;

public sealed class CombatBotTests
{
    private static CombatBot Create() => new(new PracticeTarget(12, 4_000_000, Vector3.Zero,
        new(0, 0, 0, 1), 10000) { IsCombatBot = true }, "normal", 0);

    [Fact]
    public void BotChasesFiresReloadsAndCanBeFrozenOrKilled()
    {
        var bot = Create();
        BotOpponent[] players = [new(1, new(0, 0, 50))];
        bool reloaded = false;
        int rounds = 30;
        for (long time = 100; time < 90000; time += 100)
        {
            bot.Tick(time, players, (_, _) => 0, false);
            if (bot.Magazine > rounds) reloaded = true;
            rounds = bot.Magazine;
        }
        Assert.NotEqual(Vector3.Zero, bot.Body.Position);
        Assert.True(bot.ShotsFired > 30);
        Assert.InRange(bot.Hits, 1, bot.ShotsFired - 1);
        Assert.True(reloaded);
        var position = bot.Body.Position;
        int shots = bot.ShotsFired;
        Assert.Null(bot.Tick(91000, players, (_, _) => 0, true));
        Assert.Equal(position, bot.Body.Position);
        Assert.Equal(shots, bot.ShotsFired);
        bot.Body.Damage(10000, 92000);
        Assert.Null(bot.Tick(93000, players, (_, _) => 0, false));
        Assert.Equal(shots, bot.ShotsFired);
    }

    [Fact]
    public void BotDoesNotShootAcrossTerrainOrChaseOutOfRangePlayers()
    {
        var bot = Create();
        for (long time = 100; time < 10000; time += 100)
            Assert.Null(bot.Tick(time, [new(1, new(0, 0, 40))], (_, z) => z is > 1 and < 39 ? 100 : 0, false));
        Assert.Equal(0, bot.ShotsFired);
        var position = bot.Body.Position;
        Assert.Null(bot.Tick(12000, [new(1, new(5000, 0, 5000))], (_, _) => 0, false));
        Assert.Equal(position, bot.Body.Position);
    }

    [Fact]
    public void MovingPoseRoundTripsThroughTheAugustDecoderIncludingNegativeCoordinates()
    {
        var bot = Create();
        bot.Body.Move(new(-1234.56f, 30.25f, -123.45f), 0);
        bot.Tick(100, [new(1, new(-1220, 30.25f, -123))], (_, _) => 30.25f, false);
        var record = ClientMovementUpdate.Parse(BotMovement.Record(bot, 100));
        Assert.InRange(Vector3.Distance(bot.Body.Position, record.Position!.Value), 0, 0.02f);
        Assert.Equal(bot.Facing, record.Orientation);
        Assert.InRange(MathF.Abs(MathF.IEEERemainder(bot.Facing + record.Scalar154!.Value - bot.Heading, MathF.Tau)), 0, 0.006f);
        Assert.InRange(Math.Abs(bot.Speed - record.HorizontalSpeed!.Value), 0, 0.051f);
        Assert.Equal(0x10401u, record.Posture & ~0x8000u);
        // the head looks where the body faces: lookInfo (yaw, pitch, 0, 0)
        Assert.NotNull(record.Rotation);
        Assert.InRange(Math.Abs(record.Rotation!.Value.X - bot.Facing), 0, 0.01f);
        Assert.Equal(0f, record.Rotation!.Value.Y);
    }

    [Theory]
    [InlineData("easy", 2.9f)]
    [InlineData("hard", 4.5f)]
    public void NobodyTurnsFasterThanAHandTurnsAMouse(string difficulty, float most)
    {
        var bot = new CombatBot(new(8, 8, Vector3.Zero, new(0, 0, 0, 1), 10_000), difficulty, 0);
        float before = bot.Facing, spin = 0;
        for (long time = 100; time < 60_000; time += 100)
        {
            // The opponent keeps appearing on the other side.
            bot.Tick(time, [new(1, new(0, 0, time / 5000 % 2 == 0 ? 40 : -40))], (_, _) => 0, false);
            float now = MathF.IEEERemainder(bot.Facing - before, MathF.Tau) * 10;
            Assert.InRange(MathF.Abs(now), 0, most);
            Assert.True(MathF.Abs(now) <= MathF.Abs(spin) + 1.9f, "it takes a moment to get going");
            before = bot.Facing; spin = now;
        }
    }

    [Fact]
    public void ASideStepIsAVelocityBesideTheFacingAndAJumpSaysSo()
    {
        var step = ClientMovementUpdate.Parse(BotMovement.Record(new(1, 2, 3), 0.5f, 4, 100, travel: 0.5f + MathF.PI / 2));
        Assert.Equal(0.5f, step.Orientation);
        Assert.InRange(step.Scalar154!.Value, 1.56f, 1.58f);
        Assert.Equal(4f, step.HorizontalSpeed);
        var jump = ClientMovementUpdate.Parse(BotMovement.Record(default, 0, 3, 100, BotMovement.JumpPosture(true), rise: 4));
        Assert.True(new MovementPosture(jump.Posture!.Value).IsJumping);
        Assert.Equal(5f, jump.HorizontalSpeed);                       // the length of the whole velocity
        Assert.InRange(jump.VerticalSpeed!.Value, 0.92f, 0.94f);      // and its pitch
        var fall = new MovementPosture(BotMovement.JumpPosture(false));
        Assert.True(fall.IsAirborne && !fall.IsJumping && !fall.IsOnGround);
    }

    [Fact]
    public void BotMovesTheWayItFacesAndOnlyFiresAtTheAimedWalk()
    {
        var bot = Create();
        BotOpponent[] players = [new(1, new(0, 0, 60))];
        for (long time = 100; time < 60000; time += 100)
        {
            Vector3 from = bot.Body.Position;
            bool fired = bot.Tick(time, players, (_, _) => 0, false) is not null;
            Vector3 step = bot.Body.Position - from;
            // What a client extrapolates from heading and speed is where the next record puts the body.
            Vector3 told = new Vector3(MathF.Sin(bot.Heading), 0, MathF.Cos(bot.Heading)) * (bot.Speed * 0.1f);
            Assert.InRange(Vector3.Distance(step, told), 0, 0.001f);
            if (!fired) continue;
            Assert.Equal(2u, bot.Stance);
            Assert.InRange(bot.Speed, 0, 1.52f);
        }
        Assert.True(bot.ShotsFired > 20);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1.2f)]
    [InlineData(-2.5f)]
    public void SpawnQuaternionYawMatchesTheMovementHeading(float heading)
    {
        var q = new Vector4(0, MathF.Sin(heading / 2), 0, MathF.Cos(heading / 2));
        Assert.InRange(Math.Abs(Cranberry.Zone.World.FullCharacterPackets.YawOf(q) - heading), 0, 1e-4f);
    }
}
