using System;
using System.IO;
using System.Linq;
using System.Numerics;
using NUnit.Framework;
using SkiaSharp;

namespace GoldenAxe.Tests;

public class Live3DAssetCacheTests
{
    private static string Assets => Path.Combine(AppContext.BaseDirectory, "Assets", "3D");

    [Test]
    public void TextureDecodePreservesStraightRgbaChannels()
    {
        using var bitmap = new SKBitmap(1, 1);
        bitmap.Erase(new SKColor(240, 96, 12, 85));
        using var image = SKImage.FromBitmap(bitmap);
        using var bytes = image.Encode(SKEncodedImageFormat.Png, 100);
        var decoded = GltfTexture.TryDecode(bytes.AsSpan());
        Assert.That(decoded.Rgba, Is.EqualTo(new byte[] { 240, 96, 12, 85 }));
    }

    [Test]
    public void IndependentCliffMeshesShareDecodedImages()
    {
        var cache = new GltfModelCache(new Assets3DCatalog([Assets]));
        var wall = cache.TryLoad(Stage1CliffRocks.WallModel).Primitives.Single();
        var end = cache.TryLoad(Stage1CliffRocks.EndModel).Primitives.Single();
        Assert.That(wall, Is.Not.SameAs(end));
        Assert.That(wall.BaseColorTexture.Width, Is.GreaterThan(1));
        Assert.That(wall.BaseColorTexture, Is.SameAs(end.BaseColorTexture));
        Assert.That(wall.NormalTexture, Is.SameAs(end.NormalTexture));
        Assert.That(wall.MetallicRoughnessTexture, Is.SameAs(end.MetallicRoughnessTexture));
        Assert.That(cache.Loaded.Count(), Is.EqualTo(2));
    }

    [Test]
    public void InvalidOverridesFallThroughAndAlbedoCanBeReplacedAlone()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            const string name = "weapons/ido_sword.glb";
            Directory.CreateDirectory(Path.Combine(temp.FullName, "weapons"));
            File.WriteAllText(Path.Combine(temp.FullName, name), "incomplete local copy");
            var png = Path.Combine(temp.FullName, "weapons/ido_sword.baseColor.png");
            File.WriteAllText(png, "incomplete PNG");
            File.WriteAllText(Path.Combine(temp.FullName, "manifest.json"), "{}");
            var catalog = new Assets3DCatalog([temp.FullName, Assets]);
            Assert.That(catalog.Actors, Is.Not.Empty);
            var cache = new GltfModelCache(catalog);
            Assert.That(cache.TryLoad(name)?.Texture.Width, Is.EqualTo(1024));
            Assert.That(cache.IsLoaded(name), Is.True);
            Assert.That(cache.TryLoad("missing.glb"), Is.Null);
            Assert.That(cache.IsLoaded("missing.glb"), Is.False);
            using var bitmap = new SKBitmap(8, 8);
            bitmap.Erase(SKColors.Red);
            using var image = SKImage.FromBitmap(bitmap);
            using var bytes = image.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(png, bytes.ToArray());
            var replacement = new GltfModelCache(catalog).TryLoad(name).Primitives.Single();
            Assert.That(replacement.BaseColorTexture.Width, Is.EqualTo(8));
            Assert.That(replacement.NormalTexture.Width, Is.EqualTo(1024));
            Assert.That(replacement.MetallicRoughnessTexture.Width, Is.EqualTo(1024));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Test]
    public void RigidDrawAndSoftwareSkinPlaceTheSameSwordAndShield()
    {
        var catalog = new Assets3DCatalog([Assets]);
        var cache = new GltfModelCache(catalog);
        var draw = new Live3DActorDraw(cache);
        var actor = new ActorSnapshot { Id = 1, Kind = ActorKind.Skeleton, Palette = 113, Facing = 1, State = FighterState.Idle };
        var binding = catalog.TryBind(actor.Kind, actor.Palette);
        var model = cache.TryLoad(binding.Model);
        var posed = draw.Pose(model, binding, actor, Live3DClip.Idle, 0, null, 0, 7, false, skinOnCpu: false);
        var rigid = posed.Where(p => p.GpuRigid).ToArray();
        Assert.That(rigid.Length, Is.EqualTo(2));
        Assert.That(rigid.All(p => p.Positions == null && !p.ForceMetal), Is.True);
        var matrices = rigid.Select(p => p.RigidTransform).ToArray();
        Assert.That(draw.Bones(actor.Id), Is.Not.Empty);
        draw.Pose(model, binding, actor, Live3DClip.Idle, 0, null, 0, 7, false);
        for (var i = 0; i < rigid.Length; i++)
        {
            var item = rigid[i];
            Assert.That(item.GpuRigid, Is.False);
            var source = new Vector3(item.Source.Positions.AsSpan(0, 3));
            var expected = Vector3.Transform(source, matrices[i]);
            var actual = new Vector3(item.Positions.AsSpan(0, 3));
            Assert.That(Vector3.Distance(expected, actual), Is.LessThan(0.001f));
        }
        draw.Reset();
        Assert.That(draw.Bones(actor.Id), Is.Empty);
    }

    [Test]
    public void DroppedWeaponRestsBesideActorRegardlessOfModelScale()
    {
        var source = new GltfPrimitive { Positions = [-0.2f, 0, 0, 0.2f, 0, 0] };
        var transform = WeaponBinder.DropTransform(source, 26, false, -1);
        Assert.That(transform.Translation.X, Is.EqualTo(-10f));
        Assert.That(Vector3.Transform(new Vector3(-0.2f, 0, 0), transform).Y, Is.EqualTo(0).Within(0.001f));
    }

    [Test]
    public void FadeUsesSimulationTicksAndResetsAtGameChange()
    {
        var driver = new AnimationDriver();
        var idle = new ActorSnapshot { Id = 1, Kind = ActorKind.Hero, State = FighterState.Idle, AnimationAddress = Moves.Ax.Idle };
        var walk = idle with { State = FighterState.Walking, AnimationAddress = Moves.Ax.Walk };
        driver.Drive(idle, Moves.Ax, 10);
        var first = driver.Drive(walk, Moves.Ax, 11);
        Assert.That(first.WeightFromPrevious, Is.Positive);
        Assert.That(driver.Drive(walk, Moves.Ax, 11), Is.EqualTo(first));
        Assert.That(driver.Drive(walk, Moves.Ax, 11 + AnimationDriver.LocomotionFadeTicks).WeightFromPrevious, Is.Zero);
        driver.Reset();
        Assert.That(driver.Drive(idle, Moves.Ax, 0).WeightFromPrevious, Is.Zero);
    }
}
