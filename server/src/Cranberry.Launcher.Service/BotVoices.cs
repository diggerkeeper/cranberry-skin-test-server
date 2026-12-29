using System.Buffers.Binary;
using System.Collections.Concurrent;
using Cranberry.Launcher.Core.Voice;
using Cranberry.Zone;

namespace Cranberry.Launcher.Service;

/// <summary>
/// The bots' voices: WAV clips the owner puts into his own folder. Nothing is shipped, downloaded or
/// imitated. One subfolder is one voice; a clip's name begins with the occasion (spot1.wav, hurt_2.wav).
/// Without clips the bots stay silent.
/// </summary>
public sealed class BotVoices : IDisposable
{
    public const string FolderName = "bot-voices";
    public static readonly string[] Occasions = ["lobby", "spot", "hurt", "help", "kill", "death", "laugh"];
    private const int MaxClips = 600, MaxSeconds = 12, MaxTalkers = 4;
    private const long MaxFileBytes = 24 * 1024 * 1024;

    private sealed record Voice(string Name, Dictionary<string, List<byte[][]>> Clips);
    private sealed class Talk(BotVoiceLine line, byte[][] frames, long now) { public BotVoiceLine Line = line; public byte[][] Frames = frames; public int At; public long Begin = now; }

    private readonly string _folder;
    private readonly VoiceRouter _router;
    private readonly float _volume;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<ulong, Talk> _talks = [];
    private readonly ConcurrentDictionary<ulong, uint> _sequence = [];
    private readonly Random _random = new();
    private readonly object _start = new();
    private Task<List<Voice>>? _voices;
    private Task? _pump;

    public BotVoices(string folder, VoiceRouter router, float volume)
    {
        (_folder, _router, _volume) = (folder, router, volume);
        try
        {
            Directory.CreateDirectory(folder);
            string note = Path.Combine(folder, "README.txt");
            if (!File.Exists(note)) File.WriteAllText(note, Readme);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Called on the game's listener thread: it only looks things up and never waits.</summary>
    public void Say(BotVoiceLine line)
    {
        if (_stop.IsCancellationRequested || _talks.Count >= MaxTalkers || _talks.ContainsKey(line.CharacterId)) return;
        Task<List<Voice>> voices;
        lock (_start) voices = _voices ??= Task.Run(() => Load(_folder, _volume, _stop.Token));
        if (!voices.IsCompletedSuccessfully || voices.Result.Count == 0) return;
        var voice = voices.Result[(line.Person & int.MaxValue) % voices.Result.Count];
        if (!voice.Clips.TryGetValue(line.Occasion, out var clips) && !voice.Clips.TryGetValue("", out clips)) return;
        byte[][] frames;
        lock (_random) frames = clips[_random.Next(clips.Count)];
        if (!_talks.TryAdd(line.CharacterId, new(line, frames, Environment.TickCount64))) return;
        lock (_start) if (_pump is null || _pump.IsCompleted) _pump = Task.Run(Pump);
    }

    private async Task Pump()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(VoiceWire.FrameMs));
        int idle = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
                long now = Environment.TickCount64;
                foreach (var (id, talk) in _talks)
                {
                    // By the clock, not by the tick: a timer that wakes late sends what is due, never a slower voice.
                    int due = Math.Min(talk.Frames.Length, (int)((now - talk.Begin) / VoiceWire.FrameMs) + 1);
                    var at = new VoiceParticipant("bot:" + id, id, talk.Line.MatchId, talk.Line.Position, talk.Line.Heading);
                    for (int sent = 0; talk.At < due && sent < 4; sent++)
                        _router.Speak(at, _sequence.AddOrUpdate(id, 1, (_, n) => unchecked(n + 1)), talk.Frames[talk.At++], now);
                    if (talk.At >= talk.Frames.Length) _talks.TryRemove(id, out _);
                }
                idle = _talks.IsEmpty ? idle + 1 : 0;
                if (idle < 100) continue;
                lock (_start) if (_talks.IsEmpty) { _pump = null; return; }
            }
        }
        catch (OperationCanceledException) { }
    }

    private static List<Voice> Load(string folder, float volume, CancellationToken stop)
    {
        var voices = new List<Voice>(); int count = 0;
        try
        {
            // Loose clips in the folder itself are one voice as well.
            foreach (string place in Directory.GetDirectories(folder).Order(StringComparer.OrdinalIgnoreCase).Prepend(folder))
            {
                var clips = new Dictionary<string, List<byte[][]>>();
                foreach (string file in Directory.GetFiles(place, "*.wav").Order(StringComparer.OrdinalIgnoreCase))
                {
                    stop.ThrowIfCancellationRequested();
                    if (++count > MaxClips || new FileInfo(file).Length > MaxFileBytes) continue;
                    try
                    {
                        if (Decode(File.ReadAllBytes(file)) is not { Length: >= VoiceWire.FrameSamples } pcm) continue;
                        string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                        string occasion = Occasions.FirstOrDefault(name.StartsWith) ?? "";
                        if (!clips.TryGetValue(occasion, out var list)) clips.Add(occasion, list = []);
                        list.Add(Encode(pcm, volume));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or Concentus.OpusException) { }
                }
                if (clips.Count > 0) voices.Add(new(Path.GetFileName(place), clips));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return voices;
    }

    private static byte[][] Encode(short[] pcm, float volume)
    {
        using var encoder = new VoiceEncoder();
        int frames = Math.Min((pcm.Length + VoiceWire.FrameSamples - 1) / VoiceWire.FrameSamples, MaxSeconds * 1000 / VoiceWire.FrameMs);
        var result = new byte[frames][];
        var frame = new short[VoiceWire.FrameSamples];
        for (int i = 0; i < frames; i++)
        {
            for (int k = 0; k < frame.Length; k++)
                frame[k] = i * frame.Length + k < pcm.Length ? (short)Math.Clamp(pcm[i * frame.Length + k] * volume, short.MinValue, short.MaxValue) : (short)0;
            result[i] = encoder.Encode(frame);
        }
        return result;
    }

    /// <summary>PCM 8, 16, 24 or 32 bit or float, any rate, any channels, to 16 kHz mono. Null for anything else.</summary>
    public static short[]? Decode(byte[] wav)
    {
        ReadOnlySpan<byte> d = wav;
        if (d.Length < 44 || !d[..4].SequenceEqual("RIFF"u8) || !d[8..12].SequenceEqual("WAVE"u8)) return null;
        int kind = 0, channels = 0, rate = 0, bits = 0;
        ReadOnlySpan<byte> data = default;
        for (int at = 12; at + 8 <= d.Length;)
        {
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(d[(at + 4)..]);
            int length = (int)Math.Min(size, (uint)(d.Length - at - 8));
            var body = d.Slice(at + 8, length);
            if (d.Slice(at, 4).SequenceEqual("fmt "u8) && length >= 16)
            {
                kind = BinaryPrimitives.ReadUInt16LittleEndian(body); channels = BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(body[4..]); bits = BinaryPrimitives.ReadUInt16LittleEndian(body[14..]);
                if (kind == 0xfffe && length >= 26) kind = BinaryPrimitives.ReadUInt16LittleEndian(body[24..]);
            }
            else if (d.Slice(at, 4).SequenceEqual("data"u8)) { data = body; break; }
            at += 8 + length + (length & 1);
        }
        if (channels is < 1 or > 8 || rate is < 4000 or > 384_000 || data.IsEmpty || !(kind == 1 && bits is 8 or 16 or 24 or 32 || kind == 3 && bits == 32)) return null;
        int width = bits / 8, total = Math.Min(data.Length / (width * channels), rate * MaxSeconds);
        var mono = new float[total];
        for (int i = 0; i < total; i++)
        {
            float sum = 0;
            for (int c = 0; c < channels; c++)
            {
                var s = data[((i * channels + c) * width)..];
                float v = kind == 3 ? BinaryPrimitives.ReadSingleLittleEndian(s) : bits switch
                {
                    8 => (s[0] - 128) / 128f,
                    16 => BinaryPrimitives.ReadInt16LittleEndian(s) / 32768f,
                    24 => ((s[2] << 24 | s[1] << 16 | s[0] << 8) >> 8) / 8388608f,
                    _ => BinaryPrimitives.ReadInt32LittleEndian(s) / 2147483648f,
                };
                sum += float.IsFinite(v) ? v : 0;
            }
            mono[i] = sum / channels;
        }
        // Average what falls into one new sample: enough of a low-pass for speech.
        double step = rate / (double)VoiceWire.SampleRate;
        var result = new short[(int)(total / step)];
        for (int i = 0; i < result.Length; i++)
        {
            double from = i * step, to = from + Math.Max(1, step);
            float sum = 0; int n = 0;
            if (step >= 1) for (int k = (int)from; k < to && k < total; k++) { sum += mono[k]; n++; }
            else { int k = (int)from; float part = (float)(from - k); sum = mono[k] * (1 - part) + mono[Math.Min(k + 1, total - 1)] * part; n = 1; }
            result[i] = (short)Math.Clamp(sum / Math.Max(1, n) * 32767, short.MinValue, short.MaxValue);
        }
        return result;
    }

    public void Dispose() { _stop.Cancel(); _talks.Clear(); }

    private const string Readme = """
        机器人语音 / Voices for the bots

        把你自己的 WAV 录音放进这里。一个子文件夹 = 一个人的声音（数量不限，每个机器人固定用其中一个）。
        文件名开头写场合：
          lobby*.wav  大厅里闲聊        spot*.wav  发现敌人
          hurt*.wav   被打中            help*.wav  血量很低，求饶
          kill*.wav   击杀之后          death*.wav 被击杀
          laugh*.wav  大笑
        其他名字的文件任何场合都会用。每段最长 12 秒，改动后重启服务器生效。
        在 bots.json 的 voiceVolume 里调音量。需要在启动器里打开近距离语音才听得到。
        请只放你有权使用的录音；不要放别人的声音。

        Put your own WAV clips here. One subfolder is one voice. The name begins with the occasion
        (lobby, spot, hurt, help, kill, death, laugh); any other name is used for every occasion.
        Restart the server after changes. Proximity voice has to be on in the launcher.
        Only use recordings you have the right to use.
        """;
}
