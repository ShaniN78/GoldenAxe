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
    HdModern
}

/// <summary>
/// Cycles Classic CRT, Classic Original and HD Modern, and can jump between the last classic mode and HD.
/// </summary>
internal sealed class DisplayModeController
{
    private PictureMode m_classic = PictureMode.ClassicCrt;

    public PictureMode Mode { get; private set; } = PictureMode.ClassicCrt;

    public bool UseHd => Mode == PictureMode.HdModern;

    public bool UseCrt => Mode == PictureMode.ClassicCrt;

    public int SourceWidth => UseHd ? ArcadeData.Width * HdAssetKeys.Scale : ArcadeData.Width;

    public int SourceHeight => UseHd ? ArcadeData.Height * HdAssetKeys.Scale : ArcadeData.Height;

    public void Cycle()
    {
        Mode = Mode switch
        {
            PictureMode.ClassicCrt => PictureMode.ClassicOriginal,
            PictureMode.ClassicOriginal => PictureMode.HdModern,
            _ => PictureMode.ClassicCrt
        };
        if (Mode != PictureMode.HdModern)
            m_classic = Mode;
    }

    public void ToggleCrt()
    {
        var next = m_classic == PictureMode.ClassicCrt ? PictureMode.ClassicOriginal : PictureMode.ClassicCrt;
        m_classic = next;
        if (Mode != PictureMode.HdModern)
            Mode = next;
    }

    public void ToggleHd() => Mode = Mode == PictureMode.HdModern ? m_classic : PictureMode.HdModern;
}
