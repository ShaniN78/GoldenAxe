using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace GoldenAxe;

/// <summary>Owns the render state of one window. GL objects only run on the context thread.</summary>
internal sealed class Live3DPresenter : IDisposable
{
    private readonly HdPresenter m_hd;
    private readonly Assets3DCatalog m_catalog = Assets3DCatalog.CreateDefault();
    private readonly GltfModelCache m_models;
    private readonly Live3DCompositor m_compositor = new();
    private readonly HashSet<int> m_drawnActors = [];
    private readonly CancellationTokenSource m_stop = new();
    private Task m_loading;
    private int m_decoded;
    private Queue<GltfModel> m_pending;
    private GlDevice m_device;
    private Live3DRenderer m_renderer;
    private Menu3DRenderer m_menu;
    private WorldCompositor m_world;
    private Software3DRasterizer m_software;
    private SceneSnapshot m_snapshot;
    private Game m_game;
    private int[] m_livePixels, m_scratch, m_blur;
    private bool m_attempted;
    private bool m_lostGpu;
    private uint? m_output;
    private int m_width, m_height;
    private Live3DQuality m_quality;

    public Live3DPresenter(HdPresenter hd, Live3DQuality quality = Live3DQuality.High)
    {
        m_hd = hd;
        m_models = new GltfModelCache(m_catalog);
        m_quality = quality;
    }

    public bool Available { get; private set; }
    public bool DebugOverlay { get; set; }
    public Assets3DCatalog Catalog => m_catalog;
    public string BackendName { get; private set; } = "Loading";
    public string Adapter => m_device?.Adapter;
    public int Samples => m_device?.SampleCount ?? 1;
    public string FallbackReason { get; private set; }
    public int LoadedRigCount => Volatile.Read(ref m_decoded);
    public LightingRig Lighting { get; set; }
    public ParticlePool Particles { get; set; }
    public bool DrewWorld { get; private set; }
    public bool DirectFrame { get; private set; }
    public bool Hosted { get; private set; }
    public bool Loading => m_loading != null;
    public bool HasUploads => m_pending?.Count > 0 && m_renderer != null;
    public bool FrameHasActorPixels => m_drawnActors.Count > 0;
    public Live3DQuality Quality
    {
        get => m_quality;
        set
        {
            m_quality = value;
            m_device?.SetQuality(value);
        }
    }

    /// <summary>One CPU producer. No UI access to the cache until ownership passes back in FinishLoading.</summary>
    public void BeginLoading()
    {
        if (m_attempted || Loading) return;
        var token = m_stop.Token;
        m_loading = Task.Run(() =>
        {
            var paths = new List<string>();
            foreach (var binding in m_catalog.Actors)
            {
                paths.Add(binding.Model);
                paths.Add(binding.Weapon);
                paths.Add(binding.Shield);
            }
            paths.AddRange(Enum.GetValues<Stage1PropKind>().Select(Stage1Environment3D.ModelPath));
            paths.AddRange(CampEnvironment3D.ModelPaths());
            paths.AddRange(Stage2Environment3D.ModelPaths());
            paths.AddRange(Stage3Environment3D.ModelPaths());
            paths.AddRange([Stage1CliffRocks.WallModel, Stage1CliffRocks.EndModel,
                Stage1Environment3D.PotionModel, Stage1Environment3D.FoodModel, CampScene3D.CampfireModel,
                Airstrike.ModelPath, RunePuzzleDirector.ModelPath, Menu3DRenderer.EmblemPath]);
            foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (token.IsCancellationRequested) return;
                if (m_models.TryLoad(path) is { Skinned: true })
                    Interlocked.Increment(ref m_decoded);
            }
        }, token);
    }

    internal bool CpuReady => m_loading?.IsCompleted == true;

    public bool FinishLoading(GlDevice host = null)
    {
        if (!CpuReady) return false;
        var task = m_loading;
        m_loading = null;
        if (!task.IsCompletedSuccessfully)
        {
            FallbackReason = task.Exception?.GetBaseException().Message ?? "Loading cancelled";
            return false;
        }
        var ok = Initialize(host);
        if (m_renderer != null)
            m_pending = new Queue<GltfModel>(m_models.Loaded.OrderByDescending(IsOpeningAsset));
        return ok;
    }

    private static bool IsOpeningAsset(GltfModel model) =>
        model.Path.StartsWith("environment/") || model.Path is "characters/ido.glb" or "characters/hero_amazon.glb"
            or "characters/shani.glb" or "characters/alex.glb" or "characters/heninger.glb" or "weapons/ido_sword.glb"
            or "weapons/tyris_sword.glb" or "weapons/gilius_axe.glb";

    public void UploadNext()
    {
        if (HasUploads)
        {
            try { m_renderer.WarmModel(m_pending.Dequeue()); }
            catch (Exception ex) { UseSoftware(ex.Message); }
        }
    }

    // Non-window consumers (tests and captures) load on demand.
    public bool TryInitialize() => !Loading && Initialize(null);

    private bool Initialize(GlDevice host)
    {
        if (m_attempted) return Available;
        m_attempted = true;
        if (m_catalog.Actors.Count == 0 || m_models.TryLoad("characters/ido.glb") == null ||
            m_models.TryLoad("characters/heninger.glb") == null)
        {
            FallbackReason = "3D assets missing";
            return false;
        }
        m_models.TryLoad(Stage1Environment3D.PotionModel);
        m_models.TryLoad(Stage1Environment3D.FoodModel);
        m_models.TryLoad(CampScene3D.CampfireModel);
        m_models.TryLoad(Airstrike.ModelPath);
        m_models.TryLoad(RunePuzzleDirector.ModelPath);
        m_decoded = m_models.Loaded.Count(m => m.Skinned);
        Available = true;
        Hosted = host != null;
        try
        {
            m_device = host ?? GlDevice.TryCreate();
            if (m_device == null)
                throw new InvalidOperationException("OpenGL context unavailable");
            m_device.SetQuality(Quality);
            m_renderer = new Live3DRenderer(m_device, m_catalog, m_models);
            m_menu = new Menu3DRenderer(m_device, m_models);
            m_world = new WorldCompositor(m_device);
            m_renderer.BeforeReadback = FinishWorld;
            BackendName = m_device.ApiName;
        }
        catch (Exception ex) { UseSoftware(ex.Message); }
        return true;
    }

    private void FinishWorld() => m_world.Finish(Particles, m_output, m_width, m_height);

    public bool Present(ReadOnlySpan<int> classic, HdDrawLog log, Game game, Span<int> destination,
        uint? framebuffer = null, int width = GlDevice.Width, int height = GlDevice.Height)
    {
        if (!Available && !TryInitialize()) return false;
        DirectFrame = DrewWorld = m_lostGpu = false;
        if (game == null)
        {
            m_hd.Present(classic, ArcadeData.Width, ArcadeData.Height, log, destination);
            m_drawnActors.Clear();
            m_snapshot = null;
            m_game = null;
            return true;
        }
        if (game != m_game)
            m_drawnActors.Clear();
        m_game = game;
        m_snapshot = SceneExtractor.Extract(game, log);
        if (m_renderer != null)
        {
            m_device.MakeCurrent();
            m_output = null;
            if (Live3DWorld.IsActive(game))
            {
                m_world.Prepare(classic, log, Lighting, game);
                // Confirm coverage on the first frame of each new cast before bypassing readback.
                if (framebuffer.HasValue && !DebugOverlay && VerifiedCast() && game.RuneChests?.NeedsPresentedOverlay != true)
                    m_output = framebuffer;
            }
            m_renderer.SkipReadback = m_output.HasValue;
            m_width = width;
            m_height = height;
        }
        if (!RenderActors(game)) return false;
        if (DirectFrame) return true;
        Compose(classic, log, game, destination);
        RunePuzzleOverlay.DrawPresented(destination, m_width > 0 ? m_width : GlDevice.Width,
            m_height > 0 ? m_height : GlDevice.Height, game);
        return true;
    }

    /// <summary>Composites the live 3D gold emblem under the 2D title overlay. Returns false to keep the 2D emblem.</summary>
    internal bool PresentTitle(ReadOnlySpan<int> classic, ReadOnlySpan<int> background, HdDrawLog log, Span<int> destination,
        int titleTick, double brightness)
    {
        if (!Available && !TryInitialize()) return false;
        if (m_menu == null || !m_menu.Available || m_device == null)
            return false;
        DirectFrame = DrewWorld = false;
        m_hd.Present(background, ArcadeData.Width, ArcadeData.Height, log, destination, applyPostProcess: false);
        if (!m_menu.TryRender(titleTick, brightness))
            return false;
        CompositeEmblem(destination, m_menu.Readback);
        RestoreTitleOverlay(classic, background, destination);
        m_scratch ??= new int[GlDevice.Width * GlDevice.Height];
        m_blur ??= new int[m_scratch.Length];
        HdPostProcess.Apply(destination, GlDevice.Width, GlDevice.Height, m_scratch, m_blur);
        return true;
    }

    private void RestoreTitleOverlay(ReadOnlySpan<int> classic, ReadOnlySpan<int> background, Span<int> destination)
    {
        if (classic.Length < ArcadeData.Width * ArcadeData.Height || background.Length < classic.Length)
            return;
        m_overlay ??= new int[GlDevice.Width * GlDevice.Height];
        m_hd.Present(classic, ArcadeData.Width, ArcadeData.Height, null, m_overlay, applyPostProcess: false);
        var overlay = m_overlay;
        var scale = HdAssetKeys.Scale;
        for (var y = 0; y < ArcadeData.Height; y++)
        for (var x = 0; x < ArcadeData.Width; x++)
        {
            var i = y * ArcadeData.Width + x;
            if (((classic[i] ^ background[i]) & 0xffffff) == 0)
                continue;
            var left = x * scale;
            var top = y * scale;
            for (var row = 0; row < scale; row++)
                overlay.AsSpan((top + row) * GlDevice.Width + left, scale)
                    .CopyTo(destination.Slice((top + row) * GlDevice.Width + left, scale));
        }
    }

    private int[] m_overlay;

    private static void CompositeEmblem(Span<int> destination, ReadOnlySpan<int> emblem)
    {
        var count = Math.Min(destination.Length, emblem.Length);
        for (var i = 0; i < count; i++)
        {
            var source = emblem[i];
            var alpha = (source >> 24) & 255;
            if (alpha <= 8)
                continue;
            if (alpha >= 250)
            {
                destination[i] = source | unchecked((int)0xff000000);
                continue;
            }
            var dest = destination[i];
            var inverse = 255 - alpha;
            var b = ((source & 255) * alpha + (dest & 255) * inverse) / 255;
            var g = (((source >> 8) & 255) * alpha + ((dest >> 8) & 255) * inverse) / 255;
            var r = (((source >> 16) & 255) * alpha + ((dest >> 16) & 255) * inverse) / 255;
            destination[i] = b | (g << 8) | (r << 16) | unchecked((int)0xff000000);
        }
    }

    private bool VerifiedCast()
    {
        if (m_drawnActors.Count == 0) return false;
        foreach (var actor in m_snapshot.Actors)
            if (!m_drawnActors.Contains(actor.Id) && Live3DCoverage.ActorOnScreen(actor, m_snapshot)
                && m_catalog.TryBind(actor.Kind, actor.Palette, actor.Kind == ActorKind.Hero ? Game.HeroKeyFromPalette(actor.Palette) : null) != null)
                return false;
        return true;
    }

    /// <summary>Only the 2D content changed. Keep the original pose, shadows, particles and color pass.</summary>
    internal void Recompose(ReadOnlySpan<int> classic, HdDrawLog log, Game game, Span<int> destination)
    {
        if (DrewWorld)
        {
            m_device.MakeCurrent();
            m_world.Prepare(classic, log, Lighting, game);
            m_world.Finish(null);
            m_device.ReadBgra(m_livePixels);
        }
        Compose(classic, log, game, destination);
        RunePuzzleOverlay.DrawPresented(destination, GlDevice.Width, GlDevice.Height, game);
    }

    private void Compose(ReadOnlySpan<int> classic, HdDrawLog log, Game game, Span<int> destination)
    {
        if (DrewWorld)
        {
            var opaque = new Vector<int>(unchecked((int)0xff000000));
            for (var i = 0; i < m_livePixels.Length; i += Vector<int>.Count)
                (new Vector<int>(m_livePixels, i) | opaque).CopyTo(destination[i..]);
        }
        else
        {
            m_hd.Present(classic, ArcadeData.Width, ArcadeData.Height, log, destination, applyPostProcess: false);
            m_compositor.OverlayActors(destination, m_livePixels, GlDevice.Width, GlDevice.Height);
            m_compositor.RestorePriority(m_hd.ClassicHd, classic, ArcadeData.Width, ArcadeData.Height, log, m_hd.Catalog,
                destination, GlDevice.Width, GlDevice.Height, HdAssetKeys.Scale);
            m_scratch ??= new int[GlDevice.Width * GlDevice.Height];
            m_blur ??= new int[m_scratch.Length];
            HdPostProcess.Apply(destination, GlDevice.Width, GlDevice.Height, m_scratch, m_blur);
            m_compositor.RestoreHud(m_hd.ClassicHd, ArcadeData.Width, ArcadeData.Height, log,
                destination, GlDevice.Width, GlDevice.Height, HdAssetKeys.Scale);
        }
        if (DebugOverlay)
            Live3DDebugOverlay.Draw(destination, GlDevice.Width, GlDevice.Height, m_snapshot, game);
    }

    public bool ShouldRender3D(Fighter actor, Game game)
    {
        if (!Available || actor == null || game == null)
            return false;
        if (Stage1Environment3D.IsPickup(actor.Kind))
            return m_renderer?.CanDrawPickup(actor.Kind) == true;
        if (CampScene3D.IsCampfire(actor.Kind))
            return m_renderer?.CanDrawCampfire() == true;
        var hero = actor.Kind == ActorKind.Hero ? Game.HeroKeyFromPalette(actor.Palette) : null;
        var binding = m_catalog.TryBind(actor.Kind, actor.Palette, hero);
        return binding != null && m_models.TryLoad(binding.Model) != null;
    }

    public bool ShouldSuppressSprite(Fighter actor, Game game) =>
        m_game == game && ShouldRender3D(actor, game) && m_drawnActors.Contains(actor.Id);

    public bool CanDrawAirstrike => Available && (m_models.IsLoaded(Airstrike.ModelPath) || m_models.TryLoad(Airstrike.ModelPath) != null);

    public bool ShouldSuppressCaptives(Game game)
    {
        if (game == null || game != m_game || m_snapshot == null || !CastleRescue.Visible(game))
            return false;
        var saw = false;
        foreach (var actor in m_snapshot.Actors)
        {
            if (actor.Kind is not (ActorKind.King or ActorKind.Princess) || !Live3DCoverage.ActorOnScreen(actor, m_snapshot))
                continue;
            saw = true;
            if (!m_drawnActors.Contains(actor.Id)) return false;
        }
        return saw;
    }

    public bool NeedsSpriteRestore(Game game)
    {
        if (game == null || m_snapshot == null || DirectFrame) return false;
        if (m_lostGpu) return true;
        foreach (var actor in m_snapshot.Actors)
        {
            if (m_drawnActors.Contains(actor.Id) || !Live3DCoverage.ActorOnScreen(actor, m_snapshot)) continue;
            var hero = actor.Kind == ActorKind.Hero ? Game.HeroKeyFromPalette(actor.Palette) : null;
            var binding = m_catalog.TryBind(actor.Kind, actor.Palette, hero);
            if (binding != null && m_models.IsLoaded(binding.Model)) return true;
        }
        foreach (var p in m_snapshot.Pickups)
            if (m_renderer?.CanDrawPickup(p.Kind) == true && !m_drawnActors.Contains(p.Id))
                return true;
        foreach (var fire in m_snapshot.Campfires)
            if (m_renderer?.CanDrawCampfire() == true && !m_drawnActors.Contains(fire.Id))
                return true;
        return false;
    }

    private bool RenderActors(Game game)
    {
        var expectVisible = false;
        foreach (var actor in m_snapshot.Actors)
        {
            var hero = actor.Kind == ActorKind.Hero ? Game.HeroKeyFromPalette(actor.Palette) : null;
            if (m_catalog.TryBind(actor.Kind, actor.Palette, hero) != null && Live3DCoverage.ActorOnScreen(actor, m_snapshot))
                expectVisible = true;
        }
        if (m_renderer != null)
        {
            if (m_renderer.TryRender(m_snapshot, game, Lighting) &&
                (!expectVisible || m_renderer.OpaquePixels > 0 || m_renderer.DrewEnvironment))
            {
                DrewWorld = m_renderer.DrewEnvironment;
                DirectFrame = DrewWorld && m_output.HasValue;
                if (DirectFrame) return true;
                m_livePixels = m_renderer.Readback;
            }
            else
            {
                m_lostGpu = true;
                UseSoftware(m_renderer.LastError ?? "OpenGL frame was empty");
            }
        }
        m_drawnActors.Clear();
        if (m_renderer == null)
        {
            m_software ??= new Software3DRasterizer(m_catalog, m_models);
            if (!m_software.TryRender(m_snapshot, game, Lighting))
                return Available = false;
            m_livePixels = m_software.Readback;
        }
        foreach (var actor in m_snapshot.Actors)
            if (Live3DCoverage.ActorHasPixels(m_livePixels, GlDevice.Width, GlDevice.Height, actor, m_snapshot))
                m_drawnActors.Add(actor.Id);
        foreach (var pickup in m_snapshot.Pickups)
            if (m_renderer?.DrewPickup(pickup.Id) == true)
                m_drawnActors.Add(pickup.Id);
        foreach (var fire in m_snapshot.Campfires)
            if (m_renderer?.DrewCampfire(fire.Id) == true)
                m_drawnActors.Add(fire.Id);
        return true;
    }

    private void UseSoftware(string reason)
    {
        FallbackReason = reason;
        BackendName = "Software 3D";
        ReleaseGpu();
    }

    // On context loss the objects are already invalid. Never issue GL deletes against another context.
    internal void DetachHost(bool lost)
    {
        if (!Hosted) return;
        if (!lost) ReleaseGpu();
        m_device = null;
        m_renderer = null;
        m_menu = null;
        m_world = null;
        Hosted = false;
        m_attempted = Available = false;
        m_drawnActors.Clear();
    }

    private void ReleaseGpu()
    {
        m_device?.MakeCurrent();
        m_world?.Dispose();
        m_menu?.Dispose();
        m_renderer?.Dispose();
        if (!Hosted) m_device?.Dispose();
        m_world = null;
        m_menu = null;
        m_renderer = null;
        m_device = null;
        m_pending = null;
    }

    public void Dispose()
    {
        m_stop.Cancel();
        if (!Hosted) ReleaseGpu();
        Available = false;
    }
}
