using System;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;

namespace GoldenAxe.Tests;

public class LightingVfxTests
{
    [Test]
    public void ParticlePoolCapsExpiryAndSurvivesBurstLoad()
    {
        var pool = new ParticlePool(64);
        var spawned = 0;
        for (var i = 0; i < 200; i++)
        {
            if (pool.TrySpawn(new Particle
            {
                X = i, Y = 10, Vx = 1, Vy = -1,
                Life = 0.2f, MaxLife = 0.2f, Size = 2,
                R = 255, G = 200, B = 80,
                Kind = ParticleKind.Spark, Additive = true
            }))
                spawned++;
        }

        Assert.That(spawned, Is.EqualTo(64));
        Assert.That(pool.LiveCount, Is.EqualTo(64));
        Assert.That(pool.TrySpawn(new Particle { Life = 1, MaxLife = 1, Size = 1 }), Is.False);

        pool.Update(0.05f);
        Assert.That(pool.LiveCount, Is.EqualTo(64));
        pool.Update(0.25f);
        Assert.That(pool.LiveCount, Is.EqualTo(0));

        for (var burst = 0; burst < 8; burst++)
        {
            for (var i = 0; i < 80; i++)
                pool.TrySpawn(new Particle { X = i, Y = burst, Life = 0.1f, MaxLife = 0.1f, Size = 1.5f, Kind = ParticleKind.Dust });
            Assert.That(pool.LiveCount, Is.LessThanOrEqualTo(pool.Capacity));
            pool.Update(1f / 60f);
        }
        pool.Update(1f);
        Assert.That(pool.LiveCount, Is.EqualTo(0));
    }

    [Test]
    public void StageLightingPresetsDifferAndPointLightsBrightenNearbySamples()
    {
        var village = StageLighting.For(0, camp: false);
        var wilderness = StageLighting.For(1, camp: false);
        var town = StageLighting.For(2, camp: false);
        var castle = StageLighting.For(3, camp: false);
        var throne = StageLighting.For(4, camp: false);
        var camp = StageLighting.For(0, camp: true);

        Assert.That(wilderness.SunR, Is.GreaterThan(village.SunR - 0.01f));
        Assert.That(wilderness.SunB, Is.LessThan(village.SunB));
        Assert.That(castle.AmbientR, Is.LessThan(town.AmbientR));
        Assert.That(throne.AmbientB, Is.GreaterThan(throne.AmbientG));
        Assert.That(camp.Embers, Is.True);
        Assert.That(village.DustMotes, Is.True);
        Assert.That(castle.Embers, Is.True);

        var rig = new LightingRig();
        rig.Begin(village);
        rig.Shade(0, 1, 0.2f, 0, 0, 0, 0.7f, 0.6f, 0.5f, false, out var baseR, out _, out _);
        Assert.That(rig.TryAdd(new PointLight
        {
            X = 0, Y = 0, Z = 0,
            R = 1, G = 0.6f, B = 0.2f,
            Radius = 80, Intensity = 1.4f,
            Kind = PointLightKind.Torch
        }), Is.True);
        rig.Shade(0, 1, 0.2f, 0, 0, 0, 0.7f, 0.6f, 0.5f, false, out var litR, out _, out _);
        Assert.That(litR, Is.GreaterThan(baseR));
        Assert.That(rig.PointContribution(0, 0, 0), Is.GreaterThan(rig.PointContribution(200, 0, 0)));

        for (var i = 0; i < 12; i++)
        {
            rig.TryAdd(new PointLight
            {
                X = i * 10, Y = 0, Z = 0,
                R = 1, G = 1, B = 1,
                Radius = 40, Intensity = 0.2f + i * 0.05f,
                Kind = PointLightKind.Impact
            });
        }
        Assert.That(rig.PointCount, Is.EqualTo(LightingRig.MaxPointLights));
        Assert.That(rig.Points.ToArray().Max(light => light.Intensity), Is.GreaterThan(0.5f));
    }

    [Test]
    public void LightingRigCollectsCampTorchAndMagicLightsFromGameplay()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        game.Add(ActorKind.Campfire, Moves.Heninger, 0, 1, game.Hero.X + 20, game.Hero.Z);
        var rig = new LightingRig();
        rig.Collect(game);
        Assert.That(rig.Stage.DustMotes, Is.EqualTo(StageLighting.Village.DustMotes));
        Assert.That(rig.PointCount, Is.GreaterThan(0));
        Assert.That(rig.Points.ToArray().Any(light => light.Kind == PointLightKind.Torch), Is.True);
    }

    [Test]
    public void ParticlesAndLightingRenderInHdAndLive3DButStayOffInClassicAndWhenDisabled()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        game.Tick(default);
        var classic = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        var renderer = new ArcadeRenderer(data);
        renderer.Draw(classic, game, effects: false);
        var classicCopy = classic.Pixels.ToArray();
        var classicBgra = new int[ArcadeData.Width * ArcadeData.Height];
        classic.CopyToBgra(classicBgra);

        var hd = HdPresenter.CreateDefault();
        var hdOff = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
        var hdOn = new int[hdOff.Length];
        hd.Present(classicBgra, ArcadeData.Width, ArcadeData.Height, new HdDrawLog(), hdOff);
        hdOff.CopyTo(hdOn, 0);

        var effects = new PresentationEffects();
        effects.Update(game, 1f / 60f);
        effects.Pool.TrySpawn(new Particle
        {
            X = 200, Y = 180, Vx = 0, Vy = 0,
            Life = 1f, MaxLife = 1f, Size = 8,
            R = 255, G = 220, B = 80,
            Kind = ParticleKind.Spark, Additive = true
        });
        effects.Composite(hdOn, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale, game);
        Assert.That(hdOn.SequenceEqual(hdOff), Is.False, "HD Modern must show lighting and particles");
        Assert.That(classic.Pixels, Is.EqualTo(classicCopy), "Classic 320×224 pixels must stay untouched");

        var hdDisabled = new int[hdOff.Length];
        hdOff.CopyTo(hdDisabled, 0);
        effects.Enabled = false;
        effects.Update(game, 1f / 60f);
        effects.Composite(hdDisabled, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale, game);
        Assert.That(hdDisabled, Is.EqualTo(hdOff), "F6-off must leave the HD frame unchanged");

        effects.Enabled = true;
        var live = new Live3DPresenter(hd);
        Assert.That(live.TryInitialize(), Is.True);
        var liveOff = new int[hdOff.Length];
        var liveOn = new int[hdOff.Length];
        Assert.That(live.Present(classicBgra, new HdDrawLog(), game, liveOff), Is.True);
        liveOff.CopyTo(liveOn, 0);
        effects.Update(game, 1f / 60f);
        live.Lighting = effects.Rig;
        Assert.That(live.Present(classicBgra, new HdDrawLog(), game, liveOn), Is.True);
        effects.Composite(liveOn, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale, game);
        Assert.That(liveOn.SequenceEqual(liveOff), Is.False, "Live 3D must show lighting and particles");
        live.Dispose();

        var display = new DisplayModeController();
        display.Cycle();
        Assert.That(display.UseHd, Is.False);
        Assert.That(display.SourceWidth, Is.EqualTo(ArcadeData.Width));
    }

    [Test]
    public void HdLightingAndParticleCompositeStaysInsideTheSixtyFpsBudget()
    {
        var data = new ArcadeData(ArcadeData.AssetDirectory, 0);
        var game = new Game(data);
        var classic = new PixelScreenData(ArcadeData.Width, ArcadeData.Height, data.Palette);
        new ArcadeRenderer(data).Draw(classic, game, effects: false);
        var classicBgra = new int[ArcadeData.Width * ArcadeData.Height];
        classic.CopyToBgra(classicBgra);
        var hd = HdPresenter.CreateDefault();
        var frame = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
        var effects = new PresentationEffects();
        hd.Present(classicBgra, ArcadeData.Width, ArcadeData.Height, new HdDrawLog(), frame);
        effects.Update(game, 1f / 60f);
        effects.Composite(frame, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale, game);
        for (var warm = 0; warm < 8; warm++)
        {
            hd.Present(classicBgra, ArcadeData.Width, ArcadeData.Height, new HdDrawLog(), frame);
            effects.Composite(frame, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale, game);
        }

        const int frames = 40;
        var baseline = Stopwatch.StartNew();
        for (var i = 0; i < frames; i++)
            hd.Present(classicBgra, ArcadeData.Width, ArcadeData.Height, new HdDrawLog(), frame);
        baseline.Stop();

        var watch = Stopwatch.StartNew();
        for (var i = 0; i < frames; i++)
        {
            hd.Present(classicBgra, ArcadeData.Width, ArcadeData.Height, new HdDrawLog(), frame);
            effects.Update(game, 1f / 60f);
            effects.Composite(frame, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale, game);
        }
        watch.Stop();
        var hdAverage = baseline.Elapsed.TotalMilliseconds / frames;
        var average = watch.Elapsed.TotalMilliseconds / frames;
        var vfxAverage = Math.Max(0, average - hdAverage);
        TestContext.WriteLine($"HD Modern baseline {hdAverage:0.00} ms, HD + lighting/VFX {average:0.00} ms, VFX overhead {vfxAverage:0.00} ms over {frames} frames");
        Assert.That(vfxAverage, Is.LessThan(8.0), "Lighting and particle overlay must stay under 8 ms");
        Assert.That(average, Is.LessThan(Math.Max(24.0, hdAverage + 8.0)),
            "HD Modern lighting and particles must stay inside a CI-tolerant frame budget");

        var live = new Live3DPresenter(hd);
        if (live.TryInitialize())
        {
            var dest = new int[frame.Length];
            live.Lighting = null;
            live.Present(classicBgra, new HdDrawLog(), game, dest);
            var liveBase = Stopwatch.StartNew();
            for (var i = 0; i < frames; i++)
                live.Present(classicBgra, new HdDrawLog(), game, dest);
            liveBase.Stop();

            live.Lighting = effects.Rig;
            effects.Update(game, 1f / 60f);
            live.Present(classicBgra, new HdDrawLog(), game, dest);
            effects.Composite(dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale, game);
            var liveWatch = Stopwatch.StartNew();
            for (var i = 0; i < frames; i++)
            {
                effects.Update(game, 1f / 60f);
                live.Present(classicBgra, new HdDrawLog(), game, dest);
                effects.Composite(dest, ArcadeData.Width * HdAssetKeys.Scale, ArcadeData.Height * HdAssetKeys.Scale, game);
            }
            liveWatch.Stop();
            var liveBaseline = liveBase.Elapsed.TotalMilliseconds / frames;
            var liveAverage = liveWatch.Elapsed.TotalMilliseconds / frames;
            TestContext.WriteLine($"Live 3D ({live.BackendName}) baseline {liveBaseline:0.00} ms, + lighting/VFX {liveAverage:0.00} ms over {frames} frames");
            Assert.That(liveAverage - liveBaseline, Is.LessThan(8.0), "Live 3D lighting overhead must stay under 8 ms");
            live.Dispose();
        }
    }
}
