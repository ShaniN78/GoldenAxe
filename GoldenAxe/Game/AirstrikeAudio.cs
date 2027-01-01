using System;

namespace GoldenAxe;

/// <summary>Procedural Doppler jet whoosh and bomb thumps. Headless callers never need a device.</summary>
internal static class AirstrikeAudio
{
    public const int SampleRate = 22050;
    public const int PeakCeiling = 14000;
    public const int MaxExplosionVoices = 3;

    public static float FlybySeconds(int level) => Airstrike.FlightTicks(level) / 60f;

    public static short[] Synthesize(AirstrikeCue cue, int level)
    {
        level = Math.Clamp(level, 1, 4);
        return cue == AirstrikeCue.Flyby ? Flyby(level) : Explosion(level);
    }

    private static short[] Flyby(int level)
    {
        var seconds = FlybySeconds(level);
        var count = (int)(SampleRate * seconds);
        var samples = new short[count];
        var rng = new Random(0xA15 + level * 97);
        double phase = 0;
        for (var i = 0; i < count; i++)
        {
            var t = i / (double)SampleRate;
            var u = t / seconds;
            // Approaching tone starts high, then the Doppler drop as the jet passes.
            var freq = 420 + 780 * (1 - u) * (1 - u) - 160 * u;
            phase += 2 * Math.PI * freq / SampleRate;
            var noise = rng.NextDouble() * 2 - 1;
            var envelope = Math.Sin(Math.PI * Math.Clamp(u, 0, 1));
            envelope *= envelope;
            var tone = Math.Sin(phase) * 0.22 + Math.Sin(phase * 2.03) * 0.08;
            var whoosh = noise * (0.18 + 0.22 * (1 - Math.Abs(u - 0.45)));
            var sample = (tone + whoosh) * envelope * (0.55 + 0.1 * level);
            samples[i] = Encode(sample);
        }
        return samples;
    }

    private static short[] Explosion(int level)
    {
        var seconds = 0.28f + level * 0.05f;
        var count = (int)(SampleRate * seconds);
        var samples = new short[count];
        var rng = new Random(0xB0B + level * 13);
        for (var i = 0; i < count; i++)
        {
            var t = i / (double)SampleRate;
            var u = t / seconds;
            var thump = Math.Sin(2 * Math.PI * (70 - 28 * u) * t) * Math.Exp(-u * 7.5);
            var crack = (rng.NextDouble() * 2 - 1) * Math.Exp(-u * 14);
            var rumble = Math.Sin(2 * Math.PI * 38 * t) * Math.Exp(-u * 4.2) * 0.45;
            var sample = (thump * 0.7 + crack * 0.35 + rumble) * (0.7 + 0.12 * level);
            samples[i] = Encode(sample);
        }
        return samples;
    }

    /// <summary>Soft-clip into a ceiling that leaves room for music, arcade SFX and overlapping blasts.</summary>
    internal static short Encode(double sample)
    {
        if (!double.IsFinite(sample))
            return 0;
        var limited = Math.Tanh(sample);
        var pcm = (int)Math.Round(limited * PeakCeiling);
        return (short)Math.Clamp(pcm, -PeakCeiling, PeakCeiling);
    }
}
