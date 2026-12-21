using System;

namespace GoldenAxe;

/// <summary>Owns Live 3D initialization, per-frame rendering and HD fallback.</summary>
internal sealed class Live3DPresenter : IDisposable
{
    private readonly HdPresenter m_hd;
    private readonly Assets3DCatalog m_catalog;
    private readonly GltfModelCache m_models;
    private readonly Live3DCompositor m_compositor = new();
    private readonly int[] m_classicHd = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
    private readonly int[] m_scratch = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
    private readonly int[] m_blur = new int[ArcadeData.Width * HdAssetKeys.Scale * ArcadeData.Height * HdAssetKeys.Scale];
    private GlDevice m_device;
    private Live3DRenderer m_renderer;
    private bool m_attempted;

    public Live3DPresenter(HdPresenter hd)
    {
        m_hd = hd;
        m_catalog = Assets3DCatalog.CreateDefault();
        m_models = new GltfModelCache(m_catalog);
    }

    public bool Available { get; private set; }

    public bool DebugOverlay { get; set; }

    public Assets3DCatalog Catalog => m_catalog;

    public bool TryInitialize()
    {
        if (m_attempted)
            return Available;
        m_attempted = true;
        try
        {
            if (m_catalog.Actors.Count == 0 || m_catalog.TryReadModel("ido_ax.glb") == null || m_catalog.TryReadModel("heninger.glb") == null)
                return false;
            m_models.TryLoad("ido_ax.glb");
            m_models.TryLoad("heninger.glb");
            m_device = GlDevice.TryCreate();
            if (m_device == null)
                return false;
            m_renderer = new Live3DRenderer(m_device, m_catalog, m_models);
            Available = true;
            return true;
        }
        catch
        {
            DisposeGpu();
            Available = false;
            return false;
        }
    }

    public bool Present(ReadOnlySpan<int> classic, HdDrawLog log, Game game, Span<int> destination)
    {
        if (!Available && !TryInitialize())
            return false;
        if (game == null)
        {
            m_hd.Present(classic, ArcadeData.Width, ArcadeData.Height, log, destination);
            return true;
        }

        m_hd.Present(classic, ArcadeData.Width, ArcadeData.Height, log, destination, applyPostProcess: false);
        PixelArtUpscaler.Scale4x(classic, ArcadeData.Width, ArcadeData.Height, m_classicHd, m_scratch);
        var snapshot = SceneExtractor.Extract(game, log);
        if (!m_renderer.TryRender(snapshot, game))
        {
            Available = false;
            return false;
        }
        m_compositor.OverlayActors(destination, m_renderer.Readback, GlDevice.Width, GlDevice.Height);
        m_compositor.RestorePriority(m_classicHd, classic, ArcadeData.Width, ArcadeData.Height, log, m_hd.Catalog,
            destination, GlDevice.Width, GlDevice.Height, HdAssetKeys.Scale);
        if (DebugOverlay)
            Live3DDebugOverlay.Draw(destination, GlDevice.Width, GlDevice.Height, snapshot, game);
        HdPostProcess.Apply(destination, GlDevice.Width, GlDevice.Height, m_scratch, m_blur);
        return true;
    }

    public bool ShouldRender3D(Fighter actor, Game game)
    {
        if (actor == null || game == null)
            return false;
        var hero = actor.Kind == ActorKind.Hero ? game.Character.MagicKey : null;
        return m_catalog.TryBind(actor.Kind, actor.Palette, hero) != null;
    }

    public void Dispose() => DisposeGpu();

    private void DisposeGpu()
    {
        m_renderer?.Dispose();
        m_renderer = null;
        m_device?.Dispose();
        m_device = null;
        Available = false;
    }
}
