// Code authored by Dean Edis (DeanTheCoder).
// Anyone is free to copy, modify, use, compile, or distribute this software,
// either in source code form or as a compiled binary, for any purpose.
// If you modify the code, please retain this copyright header.
// THE SOFTWARE IS PROVIDED AS IS, WITHOUT WARRANTY OF ANY KIND.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DTC.Core.Extensions;

namespace GoldenAxe;

/// <summary>The window-facing HD path: shipped and local PNG overrides over a 4× true-color frame.</summary>
internal sealed class HdPresenter
{
    private readonly HdCompositor m_compositor = new();

    public HdPresenter(HdAssetCatalog catalog) => Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

    public HdAssetCatalog Catalog { get; }
    internal ReadOnlySpan<int> ClassicHd => m_compositor.ClassicHd;

    public static HdPresenter CreateDefault()
    {
        var roots = new List<string>();
        var local = TryLocalHdDirectory();
        if (local != null)
            roots.Add(local);
        roots.Add(Path.Combine(AppContext.BaseDirectory, "Assets", "HD"));
        roots.Add(Path.Combine(AppContext.BaseDirectory, "Assets", "GoldenAxe", "HD"));
        return new HdPresenter(new HdAssetCatalog(roots));
    }

    public void Present(ReadOnlySpan<int> classic, int width, int height, HdDrawLog log, Span<int> destination, bool applyPostProcess = true) =>
        m_compositor.Compose(classic, width, height, log, Catalog, destination, applyPostProcess: applyPostProcess);

    private static string TryLocalHdDirectory()
    {
        try
        {
            var entry = Assembly.GetEntryAssembly();
            if (entry == null)
                return null;
            return Path.Combine(entry.GetAppSettingsPath().FullName, "GoldenAxe", "HD");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }
}
