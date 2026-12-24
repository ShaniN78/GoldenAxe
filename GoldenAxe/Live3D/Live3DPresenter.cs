using System;
using System.Collections.Generic;

namespace GoldenAxe;

/// <summary>Owns Live 3D initialization, GPU/software rendering, HD fallback and sprite suppression.</summary>
internal sealed class Live3DPresenter : IDisposable
{
    private readonly HdPresenter m_hd;
    private readonly Assets3DCatalog m_catalog;
    private readonly GltfModelCache m_models;
    private readonly Live3DCompositor m_compositor = new();
    private readonly int[] m_classicHd = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
    private readonly int[] m_scratch = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
    private readonly int[] m_blur = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
    private readonly HashSet<int> m_drawnActors = [];
    private GlDevice m_device;
    private Live3DRenderer m_renderer;
    private Software3DRasterizer m_software;
    private SceneSnapshot m_snapshot;
    private int[] m_livePixels;
    private bool m_attempted;
    private bool m_gpuFailed;
    private bool m_drewEnvironment;

    public Live3DPresenter(HdPresenter hd)
    {
        m_hd = hd;
        m_catalog = Assets3DCatalog.CreateDefault();
        m_models = new GltfModelCache(m_catalog);
    }

    public bool Available { get; private set; }

    public bool DebugOverlay { get; set; }

    public Assets3DCatalog Catalog => m_catalog;

    public string BackendName { get; private set; } = "Unavailable";

    public string FallbackReason { get; private set; }

    public int LoadedRigCount { get; private set; }

    public bool TryInitialize()
    {
        if (m_attempted)
            return Available;
        m_attempted = true;
        try
        {
            if (m_catalog.Actors.Count == 0 || m_catalog.TryReadModel("characters/ido.glb") == null || m_catalog.TryReadModel("characters/heninger.glb") == null)
            {
                FallbackReason = "3D assets missing";
                return false;
            }
            LoadedRigCount = 0;
            foreach (var name in new[]
                     {
                         "characters/ido.glb", "characters/tyris.glb", "characters/gilius.glb", "characters/death_adder.glb",
                         "characters/heninger.glb", "characters/longmoan.glb", "characters/amazon.glb", "characters/bad_brother.glb",
                         "characters/skeleton.glb", "characters/armored_skeleton.glb", "characters/knight.glb", "characters/thief_gnome.glb",
                         "characters/chicken_leg.glb", "characters/dragon.glb", "characters/red_dragon.glb",
                         "characters/alex.glb", "characters/villager_man.glb", "characters/villager_woman.glb",
                         "characters/villager_boy.glb", "characters/villager_girl.glb",
                         "characters/king.glb", "characters/princess.glb"
                     })
            {
                if (m_models.TryLoad(name) != null)
                    LoadedRigCount++;
            }
            foreach (var name in new[]
                     {
                         "weapons/ido_sword.glb", "weapons/tyris_sword.glb", "weapons/gilius_axe.glb",
                         "weapons/heninger_club.glb", "weapons/enemy_sword.glb", "weapons/enemy_shield.glb",
                         "weapons/bad_brother_hammer.glb", "weapons/death_adder_axe.glb",
                         Stage1Environment3D.PotionModel, Stage1Environment3D.FoodModel,
                         Stage1Environment3D.TurtleVillageSignModel,
                         Stage1CliffRocks.WallModel, Stage1CliffRocks.EndModel
                     })
                m_models.TryLoad(name);
            m_software = new Software3DRasterizer(m_catalog, m_models);
            TryStartGpu();
            Available = m_software != null;
            BackendName = m_renderer != null ? m_device.ApiName : "Software 3D";
            if (m_renderer == null)
                FallbackReason ??= "OpenGL unavailable";
            return Available;
        }
        catch (Exception ex)
        {
            DisposeGpu();
            Available = m_software != null;
            BackendName = Available ? "Software 3D" : "Unavailable";
            FallbackReason = ex.Message;
            return Available;
        }
    }

    public LightingRig Lighting { get; set; }

    public bool Present(ReadOnlySpan<int> classic, HdDrawLog log, Game game, Span<int> destination)
    {
        if (!Available && !TryInitialize())
            return false;
        if (game == null)
        {
            m_hd.Present(classic, ArcadeData.Width, ArcadeData.Height, log, destination);
            m_drawnActors.Clear();
            return true;
        }

        m_hd.Present(classic, ArcadeData.Width, ArcadeData.Height, log, destination, applyPostProcess: false);
        PixelArtUpscaler.Scale4x(classic, ArcadeData.Width, ArcadeData.Height, m_classicHd, m_scratch);
        m_snapshot = SceneExtractor.Extract(game, log);
        if (!RenderActors(m_snapshot, game))
            return false;
        m_compositor.OverlayActors(destination, m_livePixels, GlDevice.Width, GlDevice.Height);
        if (m_drewEnvironment)
        {
            var coverage = m_renderer != null ? m_renderer.ActorCoverage : ReadOnlySpan<int>.Empty;
            m_compositor.RestoreGameplayOverlay(m_classicHd, ArcadeData.Width, ArcadeData.Height, log, coverage,
                destination, GlDevice.Width, GlDevice.Height, HdAssetKeys.Scale);
            m_compositor.RestoreHud(m_classicHd, ArcadeData.Width, ArcadeData.Height, log,
                destination, GlDevice.Width, GlDevice.Height, HdAssetKeys.Scale);
        }
        else
            m_compositor.RestorePriority(m_classicHd, classic, ArcadeData.Width, ArcadeData.Height, log, m_hd.Catalog,
                destination, GlDevice.Width, GlDevice.Height, HdAssetKeys.Scale);
        if (DebugOverlay)
            Live3DDebugOverlay.Draw(destination, GlDevice.Width, GlDevice.Height, m_snapshot, game);
        HdPostProcess.Apply(destination, GlDevice.Width, GlDevice.Height, m_scratch, m_blur);
        return true;
    }

    public bool ShouldRender3D(Fighter actor, Game game)
    {
        if (actor == null || game == null)
            return false;
        if (Stage1Environment3D.IsPickup(actor.Kind))
            return m_catalog.TryReadModel(Stage1Environment3D.PickupModel(actor.Kind)) != null;
        var hero = actor.Kind == ActorKind.Hero ? game.Character.MagicKey : null;
        return m_catalog.TryBind(actor.Kind, actor.Palette, hero) != null;
    }

    /// <summary>Hide the 2D/HD sprite only after this actor produced shaded 3D pixels this frame.</summary>
    public bool ShouldSuppressSprite(Fighter actor, Game game)
    {
        if (!ShouldRender3D(actor, game) || m_snapshot == null || m_livePixels == null)
            return false;
        if (Stage1Environment3D.IsPickup(actor.Kind))
            return m_drawnActors.Contains(actor.Id);
        return m_drawnActors.Contains(actor.Id);
    }

    public bool ShouldSuppressCaptives(Game game)
    {
        if (game == null || m_snapshot == null || m_livePixels == null || !CastleRescue.Visible(game))
            return false;
        var saw = false;
        foreach (var actor in m_snapshot.Actors)
        {
            if (actor.Kind is not (ActorKind.King or ActorKind.Princess))
                continue;
            if (!Live3DCoverage.ActorOnScreen(actor, m_snapshot))
                continue;
            saw = true;
            if (!m_drawnActors.Contains(actor.Id))
                return false;
        }
        return saw;
    }

    public bool FrameHasActorPixels => m_drawnActors.Count > 0;

    public bool NeedsSpriteRestore(Game game)
    {
        if (game == null || m_snapshot == null)
            return false;
        foreach (var actor in game.Actors)
        {
            if (!ShouldRender3D(actor, game))
                continue;
            if (Stage1Environment3D.IsPickup(actor.Kind))
            {
                if (!m_drawnActors.Contains(actor.Id))
                    return true;
                continue;
            }
            foreach (var snap in m_snapshot.Actors)
            {
                if (snap.Id != actor.Id)
                    continue;
                if (Live3DCoverage.ActorOnScreen(snap, m_snapshot) && !m_drawnActors.Contains(actor.Id))
                    return true;
            }
        }
        if (CastleRescue.Visible(game))
        {
            foreach (var snap in m_snapshot.Actors)
            {
                if (snap.Kind is not (ActorKind.King or ActorKind.Princess))
                    continue;
                if (Live3DCoverage.ActorOnScreen(snap, m_snapshot) && !m_drawnActors.Contains(snap.Id))
                    return true;
            }
        }
        return false;
    }

    public void Dispose() => DisposeGpu();

    private bool RenderActors(SceneSnapshot snapshot, Game game)
    {
        m_drawnActors.Clear();
        m_livePixels = null;
        m_drewEnvironment = false;
        var expectVisible = false;
        foreach (var actor in snapshot.Actors)
        {
            var hero = actor.Kind == ActorKind.Hero ? game.Character.MagicKey : null;
            if (m_catalog.TryBind(actor.Kind, actor.Palette, hero) != null && Live3DCoverage.ActorOnScreen(actor, snapshot))
                expectVisible = true;
        }

        if (m_renderer != null && !m_gpuFailed)
        {
            if (m_renderer.TryRender(snapshot, game, Lighting) && (!expectVisible || m_renderer.OpaquePixels > 0 || m_renderer.DrewEnvironment))
            {
                m_livePixels = m_renderer.Readback;
                m_drewEnvironment = m_renderer.DrewEnvironment;
                BackendName = m_device.ApiName;
            }
            else
            {
                m_gpuFailed = true;
                FallbackReason = m_renderer.OpaquePixels == 0 ? "OpenGL frame was empty" : "OpenGL render failed";
                DisposeGpuKeepSoftware();
            }
        }

        if (m_livePixels == null)
        {
            if (m_software == null || !m_software.TryRender(snapshot, game, Lighting))
                return false;
            m_livePixels = m_software.Readback;
            BackendName = "Software 3D";
            if (expectVisible && m_software.OpaquePixels == 0)
                FallbackReason ??= "3D frame had no shaded pixels";
        }

        var coverage = m_drewEnvironment && m_renderer != null ? m_renderer.ActorCoverage : m_livePixels;
        foreach (var actor in snapshot.Actors)
        {
            if (Live3DCoverage.ActorHasPixels(coverage, GlDevice.Width, GlDevice.Height, actor, snapshot))
                m_drawnActors.Add(actor.Id);
        }
        if (m_renderer != null && m_livePixels != null
            && m_catalog.TryReadModel(Stage1Environment3D.PotionModel) != null)
        {
            foreach (var pickup in snapshot.Pickups)
                m_drawnActors.Add(pickup.Id);
        }
        return true;
    }

    private void TryStartGpu()
    {
        try
        {
            m_device = GlDevice.TryCreate();
            if (m_device == null)
            {
                FallbackReason = "OpenGL context failed";
                return;
            }
            if (Stage1Environment3D.Enabled)
            {
                foreach (Stage1PropKind kind in Enum.GetValues<Stage1PropKind>())
                    m_models.TryLoad(Stage1Environment3D.ModelPath(kind));
                m_models.TryLoad(Stage1CliffRocks.WallModel);
                m_models.TryLoad(Stage1CliffRocks.EndModel);
            }
            m_renderer = new Live3DRenderer(m_device, m_catalog, m_models);
            m_renderer.WarmLoadedModels();
        }
        catch (Exception ex)
        {
            FallbackReason = ex.Message;
            DisposeGpuKeepSoftware();
        }
    }

    private void DisposeGpuKeepSoftware()
    {
        m_renderer?.Dispose();
        m_renderer = null;
        m_device?.Dispose();
        m_device = null;
    }

    private void DisposeGpu()
    {
        DisposeGpuKeepSoftware();
        Available = false;
    }
}
