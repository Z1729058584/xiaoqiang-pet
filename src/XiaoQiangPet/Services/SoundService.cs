using System.IO;
using System.Media;
using System.Reflection;
using System.Text;

namespace XiaoQiangPet.Services;

public enum SoundCue
{
    Meow,
    Purr,
    Feed,
    Wake,
    Preview,
    Song
}

public sealed class SoundService : IDisposable
{
    private const int SampleRate = 44100;
    private static readonly (double Frequency, double Beats)[] SongNotes =
    [
        (392.00, 1), (493.88, 1), (587.33, 1.5), (0, 0.5),
        (523.25, 1), (493.88, 1), (440.00, 1.5), (0, 0.5),
        (392.00, 1), (440.00, 1), (493.88, 1), (659.25, 1),
        (587.33, 1.5), (493.88, 0.5), (440.00, 1), (392.00, 2)
    ];

    private readonly Func<bool> _enabled;
    private readonly Func<double> _volume;
    private readonly object _gate = new();
    private SoundPlayer? _player;
    private MemoryStream? _stream;
    private SoundPlayer? _ambientPlayer;
    private MemoryStream? _ambientStream;

    public SoundService(Func<bool> enabled, Func<double> volume)
    {
        _enabled = enabled;
        _volume = volume;
    }

    public bool Play(SoundCue cue)
    {
        if (!_enabled()) return false;
        var volume = Math.Clamp(_volume(), 0, 1);
        if (volume <= 0) return false;

        lock (_gate)
        {
            StopCore();
            try
            {
                _stream = BuildWave(cue, volume);
                _player = new SoundPlayer(_stream);
                _player.Load();
                _player.Play();
                return true;
            }
            catch
            {
                StopCore();
                try { SystemSounds.Asterisk.Play(); } catch { }
                return false;
            }
        }
    }

    public bool PlayLooping(SoundCue cue, double volumeMultiplier = 1)
    {
        if (!_enabled()) return false;
        var volume = Math.Clamp(_volume() * volumeMultiplier, 0, 1);
        if (volume <= 0) return false;

        lock (_gate)
        {
            StopAmbientCore();
            try
            {
                _ambientStream = BuildWave(cue, volume);
                _ambientPlayer = new SoundPlayer(_ambientStream);
                _ambientPlayer.Load();
                _ambientPlayer.PlayLooping();
                return true;
            }
            catch
            {
                StopAmbientCore();
                return false;
            }
        }
    }

    public void StopLooping()
    {
        lock (_gate) StopAmbientCore();
    }

    public void Stop()
    {
        lock (_gate)
        {
            StopCore();
            StopAmbientCore();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            StopCore();
            StopAmbientCore();
        }
    }

    private void StopCore()
    {
        try { _player?.Stop(); } catch { }
        _player?.Dispose();
        _stream?.Dispose();
        _player = null;
        _stream = null;
    }

    private void StopAmbientCore()
    {
        try { _ambientPlayer?.Stop(); } catch { }
        _ambientPlayer?.Dispose();
        _ambientStream?.Dispose();
        _ambientPlayer = null;
        _ambientStream = null;
    }

    private static MemoryStream BuildWave(SoundCue cue, double volume)
    {
        if (cue is SoundCue.Meow or SoundCue.Purr)
        {
            return BuildEmbeddedWave(cue, volume);
        }

        var duration = cue switch
        {
            SoundCue.Feed => 0.72,
            SoundCue.Wake => 0.55,
            SoundCue.Preview => 1.25,
            SoundCue.Song => SongNotes.Sum(note => note.Beats) * 0.34,
            _ => 0.5
        };
        var count = (int)(SampleRate * duration);
        var stream = new MemoryStream(44 + count * 2);
        using var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true);

        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + count * 2);
        writer.Write("WAVEfmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(SampleRate);
        writer.Write(SampleRate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8.ToArray());
        writer.Write(count * 2);

        for (var i = 0; i < count; i++)
        {
            var t = (double)i / SampleRate;
            var sample = cue switch
            {
                SoundCue.Feed => FeedSample(t, duration),
                SoundCue.Wake => ChirpSample(t, duration, 520, 880),
                SoundCue.Preview => PreviewSample(t),
                SoundCue.Song => SongSample(t),
                _ => 0
            };
            var scaled = Math.Tanh(sample * 1.15) * volume * 0.62;
            writer.Write((short)(Math.Clamp(scaled, -1, 1) * short.MaxValue));
        }

        stream.Position = 0;
        return stream;
    }

    private static MemoryStream BuildEmbeddedWave(SoundCue cue, double volume)
    {
        var resourceName = cue == SoundCue.Meow
            ? "XiaoQiangPet.Assets.Sounds.cat_meow.wav"
            : "XiaoQiangPet.Assets.Sounds.cat_purr.wav";
        using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing sound resource: {resourceName}");
        using var buffer = new MemoryStream();
        resource.CopyTo(buffer);
        var bytes = buffer.ToArray();
        ApplyPcmVolume(bytes, cue == SoundCue.Purr ? volume * 0.82 : volume);
        return new MemoryStream(bytes, writable: false);
    }

    private static void ApplyPcmVolume(byte[] wave, double volume)
    {
        var offset = 12;
        while (offset + 8 <= wave.Length)
        {
            var chunkId = Encoding.ASCII.GetString(wave, offset, 4);
            var chunkSize = BitConverter.ToInt32(wave, offset + 4);
            var dataStart = offset + 8;
            if (chunkSize < 0 || dataStart + chunkSize > wave.Length) break;
            if (chunkId == "data")
            {
                var end = dataStart + chunkSize;
                for (var i = dataStart; i + 1 < end; i += 2)
                {
                    var sample = BitConverter.ToInt16(wave, i);
                    var scaled = (short)Math.Clamp(Math.Round(sample * volume), short.MinValue, short.MaxValue);
                    wave[i] = (byte)(scaled & 0xff);
                    wave[i + 1] = (byte)((scaled >> 8) & 0xff);
                }
                return;
            }
            offset = dataStart + chunkSize + (chunkSize & 1);
        }

        throw new InvalidDataException("Embedded sound is not a supported 16-bit PCM WAV file.");
    }

    private static double FeedSample(double t, double duration)
    {
        var envelope = EdgeEnvelope(t, duration, 0.025, 0.09);
        var bite = Math.Pow(Math.Max(0, Math.Sin(2 * Math.PI * 6.5 * t)), 7);
        var tone = Math.Sin(2 * Math.PI * (310 + 55 * Math.Sin(2 * Math.PI * 6.5 * t)) * t);
        var click = Math.Sin(2 * Math.PI * 1150 * t) * bite;
        return envelope * (tone * 0.48 + click * 0.34);
    }

    private static double ChirpSample(double t, double duration, double from, double to)
    {
        var progress = Math.Clamp(t / duration, 0, 1);
        var frequency = from + (to - from) * progress;
        return EdgeEnvelope(t, duration, 0.025, 0.14) * (
            0.72 * Math.Sin(2 * Math.PI * frequency * t) +
            0.22 * Math.Sin(2 * Math.PI * frequency * 2 * t));
    }

    private static double PreviewSample(double t)
    {
        var noteIndex = Math.Min(2, (int)(t / 0.4));
        var local = t - noteIndex * 0.4;
        var frequency = new[] { 523.25, 659.25, 783.99 }[noteIndex];
        var envelope = EdgeEnvelope(local, 0.36, 0.02, 0.1);
        return envelope * (0.76 * Math.Sin(2 * Math.PI * frequency * local) +
                           0.2 * Math.Sin(2 * Math.PI * frequency * 2 * local));
    }

    private static double SongSample(double t)
    {
        const double beatDuration = 0.34;
        var cursor = 0.0;
        foreach (var (frequency, beats) in SongNotes)
        {
            var noteDuration = beats * beatDuration;
            if (t < cursor + noteDuration)
            {
                if (frequency <= 0) return 0;
                var local = t - cursor;
                var envelope = EdgeEnvelope(local, noteDuration, 0.035, Math.Min(0.13, noteDuration * 0.3));
                var vibrato = Math.Sin(2 * Math.PI * 5.2 * local) * 0.018;
                var phase = 2 * Math.PI * frequency * local + vibrato;
                return envelope * (0.64 * Math.Sin(phase) + 0.24 * Math.Sin(phase * 2) + 0.1 * Math.Sin(phase * 3));
            }
            cursor += noteDuration;
        }
        return 0;
    }

    private static double EdgeEnvelope(double t, double duration, double attack, double release)
    {
        if (t < 0 || t >= duration) return 0;
        var fadeIn = Math.Clamp(t / attack, 0, 1);
        var fadeOut = Math.Clamp((duration - t) / release, 0, 1);
        return Math.Sin(fadeIn * Math.PI / 2) * Math.Sin(fadeOut * Math.PI / 2);
    }
}
