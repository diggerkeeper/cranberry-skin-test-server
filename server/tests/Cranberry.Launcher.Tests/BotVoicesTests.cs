using System.Buffers.Binary;
using System.Numerics;
using Cranberry.Launcher.Core.Voice;
using Cranberry.Launcher.Service;
using Cranberry.Zone;

namespace Cranberry.Launcher.Tests;

public sealed class BotVoicesTests
{
    private static byte[] Wav(int rate, int channels, int bits, double seconds)
    {
        int frames = (int)(rate * seconds), width = bits / 8;
        var d = new byte[44 + frames * channels * width];
        "RIFF"u8.CopyTo(d); BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(4), d.Length - 8); "WAVEfmt "u8.CopyTo(d.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(16), 16); BinaryPrimitives.WriteInt16LittleEndian(d.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(d.AsSpan(22), (short)channels); BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(24), rate);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(28), rate * channels * width); BinaryPrimitives.WriteInt16LittleEndian(d.AsSpan(32), (short)(channels * width));
        BinaryPrimitives.WriteInt16LittleEndian(d.AsSpan(34), (short)bits); "data"u8.CopyTo(d.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(40), d.Length - 44);
        for (int i = 0; i < frames; i++)
            for (int c = 0; c < channels; c++)
            {
                double v = Math.Sin(2 * Math.PI * 440 * i / rate) * 0.5;
                int at = 44 + (i * channels + c) * width;
                if (bits == 16) BinaryPrimitives.WriteInt16LittleEndian(d.AsSpan(at), (short)(v * 32767));
                else { int n = (int)(v * 8388607); d[at] = (byte)n; d[at + 1] = (byte)(n >> 8); d[at + 2] = (byte)(n >> 16); }
            }
        return d;
    }

    [Theory]
    [InlineData(48000, 2, 16)]
    [InlineData(44100, 1, 24)]
    [InlineData(8000, 1, 16)]
    public void AnyOrdinaryWavBecomesSixteenKilohertzMono(int rate, int channels, int bits)
    {
        var pcm = BotVoices.Decode(Wav(rate, channels, bits, 0.5))!;
        Assert.InRange(pcm.Length, 7990, 8010);
        int crossings = Enumerable.Range(1, pcm.Length - 1).Count(i => pcm[i - 1] < 0 && pcm[i] >= 0);
        Assert.InRange(crossings, 217, 223);                                    // still 440 Hz
        Assert.InRange(pcm.Max(), (short)14000, (short)16500);
        Assert.Null(BotVoices.Decode(new byte[100]));
        Assert.Null(BotVoices.Decode("RIFF____WAVE"u8.ToArray()));
    }

    [Fact]
    public async Task ABotIsHeardNearByWithHisNameOnTheListAndNobodyElseIs()
    {
        string folder = Path.Combine(Path.GetTempPath(), "bot-voices-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "one"));
            File.WriteAllBytes(Path.Combine(folder, "one", "spot1.wav"), Wav(48000, 1, 16, 0.4));
            File.WriteAllText(Path.Combine(folder, "one", "hurt.wav"), "not a sound");
            var router = new VoiceRouter();
            var near = router.Connect("near"); var far = router.Connect("far");
            using var voices = new BotVoices(folder, router, 1);
            Assert.True(File.Exists(Path.Combine(folder, "README.txt")));
            void World() => router.UpdateWorld([new("near", 1, 1, new(5, 0, 0), 0), new("far", 2, 1, new(500, 0, 0), 0)], Environment.TickCount64);
            var line = new BotVoiceLine(77, 1, Vector3.Zero, 0, 12, "spot");
            var audio = new List<VoiceDelivery>(); bool listed = false, deliverable = true;
            for (int i = 0; i < 150 && audio.Count < 20; i++)
            {
                World();
                if (audio.Count == 0) voices.Say(line);
                await Task.Delay(20);
                while (near.Outgoing.TryRead(out var d))
                    if (d.Control is null) { audio.Add(d); deliverable &= router.CanDeliver(near, d, Environment.TickCount64); }
                listed |= router.HudViews(Environment.TickCount64).Where(v => v.CharacterId == 1).SelectMany(v => v.Speakers).Contains(77ul);
            }
            Assert.InRange(audio.Count, 19, 25);
            Assert.All(audio, d => Assert.Equal(77ul, d.Speaker));
            Assert.Equal(audio.Select(a => a.Sequence).Order(), audio.Select(a => a.Sequence).Distinct());
            Assert.True(listed && deliverable);
            while (far.Outgoing.TryRead(out var d)) Assert.NotNull(d.Control);
            voices.Say(line with { Occasion = "kill", CharacterId = 78 });       // no clip for that: silence
            await Task.Delay(60);
            Assert.DoesNotContain(router.HudViews(Environment.TickCount64).SelectMany(v => v.Speakers), s => s == 78);
        }
        finally { Directory.Delete(folder, true); }
    }
}
