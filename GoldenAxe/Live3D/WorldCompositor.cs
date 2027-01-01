using System;
using Silk.NET.OpenGL;

namespace GoldenAxe;

/// <summary>
/// Stage 1 contains its own opaque scenery. Its otherwise unused alpha channel stores
/// fighter coverage. Only the 320x224 arcade overlays need to cross the CPU/GPU boundary.
/// </summary>
internal sealed class WorldCompositor : IDisposable
{
    private readonly GlDevice m_device;
    private readonly GL m_gl;
    private readonly int[] m_overlay = new int[ArcadeData.Width * ArcadeData.Height];
    private readonly uint m_program, m_vao, m_arcade;
    private readonly int m_extent, m_grade, m_output, m_glow, m_flash;
    private readonly (uint Texture, uint Fbo) m_small;
    private (uint Texture, uint Fbo) m_read;
    private readonly uint m_dustProgram, m_dustVao, m_dustBuffer;
    private readonly float[] m_dust = new float[8 * ParticlePool.DefaultCapacity];

    public WorldCompositor(GlDevice device)
    {
        m_device = device;
        m_gl = device.Gl;
        var gl = m_gl;
        m_program = device.Compile(device.Header() + Vertex, device.Header() + Fragment);
        m_dustProgram = device.Compile(device.Header() + ParticleVertex, device.Header() + ParticleFragment);
        m_vao = gl.GenVertexArray();
        m_dustVao = gl.GenVertexArray();
        m_dustBuffer = gl.GenBuffer();
        gl.BindVertexArray(m_dustVao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, m_dustBuffer);
        for (uint i = 0; i < 2; i++)
        {
            gl.EnableVertexAttribArray(i);
            gl.VertexAttribPointer(i, 4, VertexAttribPointerType.Float, false, 32, (nint)(16 * i));
            gl.VertexAttribDivisor(i, 1);
        }
        gl.BindVertexArray(0);
        gl.UseProgram(m_program);
        gl.Uniform1(gl.GetUniformLocation(m_program, "scene"), 0);
        gl.Uniform1(gl.GetUniformLocation(m_program, "arcade"), 1);
        gl.Uniform1(gl.GetUniformLocation(m_program, "smallScene"), 2);
        m_extent = gl.GetUniformLocation(m_program, "extent");
        m_grade = gl.GetUniformLocation(m_program, "grade");
        m_output = gl.GetUniformLocation(m_program, "readback");
        m_glow = gl.GetUniformLocation(m_program, "glow");
        m_flash = gl.GetUniformLocation(m_program, "magic");
        m_arcade = Texture(ArcadeData.Width, ArcadeData.Height, nearest: true);
        m_small = Target(ArcadeData.Width, ArcadeData.Height);
    }

    private unsafe uint Texture(uint w, uint h, bool nearest)
    {
        var gl = m_gl;
        var texture = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, texture);
        var zeros = new byte[checked((int)(w * h * 4))];
        fixed (byte* clear = zeros)
            gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, w, h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, clear);
        int filter = (int)(nearest ? TextureMinFilter.Nearest : TextureMinFilter.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, filter);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, filter);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        return texture;
    }

    private (uint Texture, uint Fbo) Target(uint w, uint h)
    {
        var texture = Texture(w, h, false);
        var fbo = m_gl.GenFramebuffer();
        m_gl.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
        m_gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
            TextureTarget.Texture2D, texture, 0);
        if (m_gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
            throw new InvalidOperationException("Incomplete world composite target");
        return (texture, fbo);
    }

    internal static void PackOverlay(ReadOnlySpan<int> classic, HdDrawLog log, Span<int> packed)
    {
        var hud = log?.HasHudMask == true ? log.HudMask : null;
        var play = log?.HasGameplayMask == true ? log.GameplayMask : null;
        for (var i = 0; i < packed.Length; i++)
        {
            var mask = hud != null && hud[i] != 0 ? 255 : play != null && play[i] != 0 ? 128 : 0;
            packed[i] = (classic[i] & 0xffffff) | (mask << 24);
        }
    }

    public unsafe void Prepare(ReadOnlySpan<int> classic, HdDrawLog log, LightingRig lighting, Game game)
    {
        PackOverlay(classic, log, m_overlay);
        var gl = m_gl;
        gl.UseProgram(m_program);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, m_arcade);
        gl.PixelStore(PixelStoreParameter.UnpackAlignment, 4);
        fixed (int* pixels = m_overlay)
            gl.TexSubImage2D(TextureTarget.Texture2D, 0, 0, 0, ArcadeData.Width, ArcadeData.Height,
                PixelFormat.Rgba, PixelType.UnsignedByte, pixels);
        gl.ActiveTexture(TextureUnit.Texture0);
        var s = lighting?.Stage;
        gl.Uniform4(m_grade, s?.GradeR ?? 1f, s?.GradeG ?? 1f, s?.GradeB ?? 1f, s?.Vignette ?? 0f);
        if (lighting != null && game.Airstrike.Active && game.Airstrike.FloorFlash() > 0.05f)
        {
            var flash = game.Airstrike.FloorFlash();
            gl.Uniform4(m_flash, 1f, 0.45f, 0.18f, 0.08f + flash * 0.22f);
        }
        else if (lighting != null && game.MagicTick >= 0)
        {
            LightingRig.MagicColor(game.MagicCharacter.MagicKey, out var r, out var g, out var b);
            gl.Uniform4(m_flash, r, g, b, 0.10f);
        }
        else
            gl.Uniform4(m_flash, 0f, 0f, 0f, 0f);
        if (game.Airstrike.SkyDarkenAmount > 0.01f)
        {
            var dark = 1f - game.Airstrike.SkyDarkenAmount;
            gl.Uniform4(m_grade, (s?.GradeR ?? 1f) * dark, (s?.GradeG ?? 1f) * dark * 0.92f, (s?.GradeB ?? 1f) * dark * 0.85f, s?.Vignette ?? 0f);
        }
        gl.Uniform1(m_glow, lighting != null && m_device.Quality != Live3DQuality.Low ? 1 : 0);
    }

    public void Finish(ParticlePool particles, uint? host = null, int width = GlDevice.Width, int height = GlDevice.Height)
    {
        var gl = m_gl;
        gl.Disable(EnableCap.DepthTest);
        gl.Disable(EnableCap.Blend);
        if (particles?.LiveCount > 0)
            DrawParticles(particles.Live);
        m_device.ResolveScene();
        if (m_device.Quality != Live3DQuality.Low)
        {
            gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, m_device.Framebuffer);
            gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, m_small.Fbo);
            gl.BlitFramebuffer(0, 0, m_device.SceneWidth, m_device.SceneHeight, 0, 0, ArcadeData.Width, ArcadeData.Height,
                ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Linear);
        }
        if (!host.HasValue && m_read.Fbo == 0)
            m_read = Target(GlDevice.Width, GlDevice.Height);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, host ?? m_read.Fbo);
        var viewport = Live3DSurface.CompositeViewport(host.HasValue, width, height);
        gl.Viewport(0, 0, (uint)viewport.Width, (uint)viewport.Height);
        gl.UseProgram(m_program);
        gl.Uniform1(m_output, host.HasValue ? 0 : 1);
        gl.Uniform2(m_extent, (float)m_device.SceneWidth / GlDevice.Width, (float)m_device.SceneHeight / GlDevice.Height);
        gl.ActiveTexture(TextureUnit.Texture2);
        gl.BindTexture(TextureTarget.Texture2D, m_small.Texture);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, m_arcade);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, m_device.ColorTexture);
        gl.BindVertexArray(m_vao);
        gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        gl.BindVertexArray(0);
        gl.BindTexture(TextureTarget.Texture2D, 0);
        if (!host.HasValue)
            m_device.ReadCompositeFrom(m_read.Fbo);
    }

    private unsafe void DrawParticles(ReadOnlySpan<Particle> particles)
    {
        var count = 0;
        foreach (ref readonly var p in particles)
        {
            if (count == m_dust.Length) break;
            var fade = Math.Clamp(p.Life / Math.Max(0.001f, p.MaxLife), 0f, 1f);
            m_dust[count++] = p.X;
            m_dust[count++] = p.Y;
            m_dust[count++] = Math.Max(1f, p.Size * (0.55f + 0.45f * fade));
            m_dust[count++] = p.Additive ? 0f : 1f;
            m_dust[count++] = p.R / 255f;
            m_dust[count++] = p.G / 255f;
            m_dust[count++] = p.B / 255f;
            m_dust[count++] = fade * (p.Additive ? 0.9f : 0.7f);
        }
        var gl = m_gl;
        gl.UseProgram(m_dustProgram);
        gl.BindVertexArray(m_dustVao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, m_dustBuffer);
        fixed (float* data = m_dust)
            gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(count * sizeof(float)), data, BufferUsageARB.StreamDraw);
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
        gl.ColorMask(true, true, true, false);
        gl.DrawArraysInstanced(PrimitiveType.TriangleStrip, 0, 4, (uint)(count / 8));
        gl.ColorMask(true, true, true, true);
        gl.Disable(EnableCap.Blend);
    }

    public void Dispose()
    {
        m_gl.DeleteVertexArray(m_vao);
        m_gl.DeleteVertexArray(m_dustVao);
        m_gl.DeleteBuffer(m_dustBuffer);
        m_gl.DeleteProgram(m_program);
        m_gl.DeleteProgram(m_dustProgram);
        m_gl.DeleteTexture(m_arcade);
        m_gl.DeleteTexture(m_small.Texture);
        m_gl.DeleteFramebuffer(m_small.Fbo);
        m_gl.DeleteTexture(m_read.Texture);
        m_gl.DeleteFramebuffer(m_read.Fbo);
    }

    private const string Vertex = """
        out vec2 uv;
        void main(){
            uv = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
            gl_Position = vec4(uv * 2.0 - 1.0, 0.0, 1.0);
        }
        """;
    private const string Fragment = """
        in vec2 uv;
        out vec4 color;
        uniform sampler2D scene, arcade, smallScene;
        uniform vec2 extent;
        uniform vec4 grade, magic;
        uniform bool readback, glow;
        vec3 bright(vec2 p) {
            vec3 rgb = texture(smallScene,p).rgb;
            return rgb * smoothstep(0.67, 0.98, dot(rgb, vec3(0.49,0.42,0.09)));
        }
        void main(){
            vec2 p = vec2(uv.x, readback ? 1.0-uv.y : uv.y);
            vec2 halfTexel = vec2(0.5/1280.0,0.5/896.0);
            vec4 world = texture(scene,clamp(p*extent,halfTexel,extent-halfTexel));
            vec3 rgb = world.rgb;
            if(glow){
                vec2 d = vec2(1.7/320.0,1.7/224.0);
                rgb += 0.085 * (bright(p+d) + bright(p-d) + bright(p+vec2(-d.x,d.y)) + bright(p+vec2(d.x,-d.y)));
            }
            vec2 v = p*2.0-1.0;
            rgb *= grade.rgb * (1.0 - grade.a * 0.275 * dot(v,v));
            rgb = mix(rgb, magic.rgb, magic.a);
            vec4 overlay = texture(arcade,vec2(p.x,1.0-p.y));
            if (overlay.a > 0.75 || (overlay.a > 0.25 && world.a < 0.7843))
                rgb = overlay.bgr;
            color = readback ? vec4(rgb.bgr,world.a) : vec4(rgb,1.0);
        }
        """;
    private const string ParticleVertex = """
        layout(location=0) in vec4 box;
        layout(location=1) in vec4 tint;
        out vec2 delta;
        out vec4 shade;
        out float opacity;
        void main(){
            delta = vec2(gl_VertexID & 1, gl_VertexID >> 1)*2.0 - 1.0;
            vec2 p = (box.xy + delta*box.z)/vec2(1280.0,896.0);
            gl_Position = vec4(p.x*2.0-1.0,1.0-p.y*2.0,0.0,1.0);
            shade = tint;
            opacity = box.w;
        }
        """;
    private const string ParticleFragment = """
        in vec2 delta;
        in vec4 shade;
        in float opacity;
        out vec4 color;
        void main(){
            float a = shade.a * max(0.0,1.0-dot(delta,delta));
            color = vec4(shade.rgb*a,opacity*a);
        }
        """;
}
