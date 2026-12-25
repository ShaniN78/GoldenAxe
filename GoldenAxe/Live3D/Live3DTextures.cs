using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;

namespace GoldenAxe;

/// <summary>One cache per GL context. glTF colour maps are sRGB, normal and metal/roughness maps are linear.</summary>
internal sealed class Live3DTextures : IDisposable
{
    private readonly GL m_gl;
    private readonly float m_maxAnisotropy;
    private float m_anisotropy = 1f;
    private readonly Dictionary<(GltfTexture Image, bool Srgb), uint> m_ids = new();

    public Live3DTextures(GlDevice device)
    {
        m_gl = device.Gl;
        if (m_gl.IsExtensionPresent("GL_EXT_texture_filter_anisotropic") ||
            m_gl.IsExtensionPresent("GL_ARB_texture_filter_anisotropic"))
        {
            m_maxAnisotropy = m_gl.GetFloat(GLEnum.MaxTextureMaxAnisotropy);
            SetQuality(device.Quality);
        }
    }

    internal int Count => m_ids.Count;

    public void SetQuality(Live3DQuality quality)
    {
        if (m_maxAnisotropy <= 1f)
            return;
        var level = Math.Min(m_maxAnisotropy, quality switch
        {
            Live3DQuality.High => 8f,
            Live3DQuality.Balanced => 4f,
            _ => 1f
        });
        if (level == m_anisotropy)
            return;
        m_anisotropy = level;
        foreach (var pair in m_ids)
        {
            if (pair.Key.Image.Width == 1 && pair.Key.Image.Height == 1)
                continue;
            m_gl.BindTexture(TextureTarget.Texture2D, pair.Value);
            m_gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMaxAnisotropy, level);
        }
    }

    public void Warm(GltfPrimitive primitive)
    {
        Get(primitive.BaseColorTexture ?? GltfTexture.White, true);
        Get(primitive.NormalTexture ?? GltfTexture.FlatNormal, false);
        Get(primitive.MetallicRoughnessTexture ?? GltfTexture.DefaultMetalRough, false);
        Get(primitive.EmissiveTexture ?? GltfTexture.Black, true);
    }

    public unsafe uint Get(GltfTexture image, bool srgb)
    {
        var key = (image, srgb);
        if (m_ids.TryGetValue(key, out var id))
            return id;

        var gl = m_gl;
        id = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, id);
        fixed (byte* pixels = image.Rgba)
            gl.TexImage2D(TextureTarget.Texture2D, 0, srgb ? InternalFormat.Srgb8Alpha8 : InternalFormat.Rgba8,
                (uint)image.Width, (uint)image.Height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        var mipmapped = image.Width > 1 || image.Height > 1;
        if (mipmapped)
        {
            gl.GenerateMipmap(TextureTarget.Texture2D);
            if (m_anisotropy > 1f)
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMaxAnisotropy, m_anisotropy);
        }
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter,
            (int)(mipmapped ? TextureMinFilter.LinearMipmapLinear : TextureMinFilter.Linear));
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        m_ids.Add(key, id);
        return id;
    }

    public void Dispose()
    {
        foreach (var id in m_ids.Values)
            m_gl.DeleteTexture(id);
        m_ids.Clear();
    }
}
