using System.Linq;
using System.Numerics;
using NUnit.Framework;

namespace GoldenAxe.Tests;

[NonParallelizable]
public partial class Live3DWorldPassTests
{
    [Test]
    public void RaisedCastersAndReceiversOnTheSameSunRayShareShadowTexels()
    {
        foreach (var stage in new[] { Stage1Environment3D.WildernessMood, Stage1Environment3D.VillageMood })
        {
            var matrix = Stage1Environment3D.ShadowTransform(-810, stage);
            var receiver = new Vector3(4980, Stage1Environment3D.FloorY - Stage1Environment3D.LedgeY, 4240);
            var caster = receiver + 64 * new Vector3(stage.SunX, stage.SunY, -stage.SunZ);
            var projected = Vector3.Transform(receiver, matrix);
            var shadow = Vector3.Transform(caster, matrix);
            Assert.That(shadow.X, Is.EqualTo(projected.X).Within(1e-5));
            Assert.That(shadow.Y, Is.EqualTo(projected.Y).Within(1e-5));
            Assert.That(shadow.Z, Is.InRange(0f, projected.Z - 0.01f));
        }
    }

    [Test]
    public void SharedTextureCacheReusesAnImageWithinEachColourSpace()
    {
        using var device = GlDevice.TryCreate();
        if (device == null)
            Assert.Ignore("OpenGL context unavailable");
        using var textures = new Live3DTextures(device);
        var image = new GltfTexture { Width = 2, Height = 2, Rgba = new byte[16] };
        var colour = textures.Get(image, true);
        var data = textures.Get(image, false);
        Assert.That(data, Is.Not.EqualTo(colour));
        textures.SetQuality(Live3DQuality.Low);
        textures.SetQuality(Live3DQuality.High);
        Assert.That(textures.Get(image, true), Is.EqualTo(colour));
        Assert.That(textures.Get(image, false), Is.EqualTo(data));
        Assert.That(textures.Count, Is.EqualTo(2));
    }

    [Test]
    public void WorldAlphaContainsOnlyActorCoverageAndDirectRenderingLeavesCpuFrameAlone()
    {
        using var device = GlDevice.TryCreate();
        if (device == null)
            Assert.Ignore("OpenGL context unavailable");
        var enabled = Stage1Environment3D.Enabled;
        try
        {
            Stage1Environment3D.Enabled = true;
            var catalog = Assets3DCatalog.CreateDefault();
            var models = new GltfModelCache(catalog);
            using var renderer = new Live3DRenderer(device, catalog, models);
            Assert.That(renderer.CanDrawPickup(ActorKind.Food), Is.False);
            renderer.WarmModel(models.TryLoad(Stage1Environment3D.PotionModel));
            Assert.That(renderer.CanDrawPickup(ActorKind.Potion), Is.True);
            Assert.That(renderer.CanDrawPickup(ActorKind.Food), Is.False);

            var game = new Game(new ArcadeData(ArcadeData.AssetDirectory, 0));
            game.Tick(default);
            var scene = SceneExtractor.Extract(game, null);
            var hero = scene.Actors.First(a => a.Kind == ActorKind.Hero);
            scene.Pickups.Add(new PickupSnapshot(9001, ActorKind.Potion, hero.X + 36, hero.Z, hero.Y, hero.Ground, hero.Y));
            var calls = 0;
            renderer.BeforeReadback = () => calls++;
            Assert.That(renderer.TryRender(scene, game), Is.True, renderer.LastError);
            Assert.That(calls, Is.EqualTo(1));
            Assert.That(renderer.DrewPickup(9001), Is.True);
            Assert.That(renderer.ActorCoverage, Is.SameAs(renderer.Readback));
            Assert.That(Live3DCoverage.ActorHasPixels(renderer.ActorCoverage, GlDevice.Width, GlDevice.Height,
                hero, scene), Is.True);
            Assert.That(renderer.Readback.Count(pixel => (uint)pixel >> 24 == 0 && pixel != 0),
                Is.GreaterThan(renderer.Readback.Length / 2), "Opaque world RGB must survive with a clear actor mask");

            scene.Pickups.Clear();
            renderer.Readback[0] = 0x12345678;
            renderer.SkipReadback = true;
            Assert.That(renderer.TryRender(scene, game), Is.True, renderer.LastError);
            Assert.That(calls, Is.EqualTo(2));
            Assert.That(renderer.Readback[0], Is.EqualTo(0x12345678));
            Assert.That(renderer.DrewPickup(9001), Is.False);

            Stage1Environment3D.Enabled = false;
            Assert.That(renderer.TryRender(scene, game), Is.True, renderer.LastError);
            Assert.That(renderer.DrewEnvironment, Is.False);
            Assert.That(renderer.Readback[0], Is.EqualTo(0));
            Assert.That(calls, Is.EqualTo(2));
        }
        finally
        {
            Stage1Environment3D.Enabled = enabled;
        }
    }
}
