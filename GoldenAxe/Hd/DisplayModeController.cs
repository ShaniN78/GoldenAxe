// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// either in source code form or as a compiled binary, for any purpose.
// If you modify the code, please retain this copyright header.
// THE SOFTWARE IS PROVIDED AS IS, WITHOUT WARRANTY OF ANY KIND.

namespace GoldenAxe;

/// <summary>How the window presents the arcade frame. Gameplay always stays on the classic surface.</summary>
internal enum PictureMode
{
    ClassicCrt,
    ClassicOriginal,
    HdModern,
    Hd3D
}

/// <summary>
/// Starts in Live 3D when the GPU path is available, otherwise HD Modern.
/// F2 cycles Classic CRT, Classic Original, HD Modern and Live 3D.
/// F3 jumps between HD Modern and the last classic mode. F4 toggles Live 3D.
/// </summary>
internal sealed class DisplayModeController
{
    private PictureMode m_classic = PictureMode.ClassicCrt;
    private PictureMode m_before3D = PictureMode.HdModern;

    public DisplayModeController(bool live3DAvailable = true)
    {
        Live3DAvailable = live3DAvailable;
        Mode = live3DAvailable ? PictureMode.Hd3D : PictureMode.HdModern;
    }

    public PictureMode Mode { get; private set; }

    public bool Live3DAvailable { get; private set; }

    public bool UseLive3D => Mode == PictureMode.Hd3D && Live3DAvailable;

    public bool UseHd => Mode is PictureMode.HdModern or PictureMode.Hd3D;

    public bool UseCrt => Mode == PictureMode.ClassicCrt;

    public int SourceWidth => UseHd ? ArcadeData.Width * HdAssetKeys.Scale : ArcadeData.Width;

    public int SourceHeight => UseHd ? ArcadeData.Height * HdAssetKeys.Scale : ArcadeData.Height;

    public string ModeLabel => Mode switch
    {
        PictureMode.ClassicCrt => "Classic CRT",
        PictureMode.ClassicOriginal => "Classic Original",
        PictureMode.HdModern => "HD Modern",
        _ => "Live 3D"
    };

    public void SetLive3DAvailable(bool available)
    {
        Live3DAvailable = available;
        if (!available && Mode == PictureMode.Hd3D)
            Mode = PictureMode.HdModern;
    }

    public void Cycle()
    {
        Mode = Mode switch
        {
            PictureMode.ClassicCrt => PictureMode.ClassicOriginal,
            PictureMode.ClassicOriginal => PictureMode.HdModern,
            PictureMode.HdModern => Live3DAvailable ? PictureMode.Hd3D : PictureMode.ClassicCrt,
            _ => PictureMode.ClassicCrt
        };
        Remember(Mode);
    }

    public void ToggleCrt()
    {
        var next = m_classic == PictureMode.ClassicCrt ? PictureMode.ClassicOriginal : PictureMode.ClassicCrt;
        m_classic = next;
        if (Mode is PictureMode.ClassicCrt or PictureMode.ClassicOriginal)
            Mode = next;
    }

    public void ToggleHd()
    {
        Mode = Mode == PictureMode.HdModern ? m_classic : PictureMode.HdModern;
        Remember(Mode);
    }

    public void ToggleLive3D()
    {
        if (!Live3DAvailable)
        {
            Mode = PictureMode.HdModern;
            return;
        }
        if (Mode == PictureMode.Hd3D)
            Mode = m_before3D == PictureMode.Hd3D ? PictureMode.HdModern : m_before3D;
        else
        {
            m_before3D = Mode;
            Mode = PictureMode.Hd3D;
        }
        Remember(Mode);
    }

    public void FallBackToHd()
    {
        Live3DAvailable = false;
        if (Mode == PictureMode.Hd3D)
            Mode = PictureMode.HdModern;
    }

    private void Remember(PictureMode mode)
    {
        if (mode is PictureMode.ClassicCrt or PictureMode.ClassicOriginal)
            m_classic = mode;
        if (mode != PictureMode.Hd3D)
            m_before3D = mode;
    }
}
