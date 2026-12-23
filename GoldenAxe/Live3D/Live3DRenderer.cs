using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.OpenGL;

namespace GoldenAxe;

/// <summary>GPU Live 3D pass: glTF PBR maps, Cook-Torrance lighting, self-shadowing and MSAA resolve.</summary>
internal sealed class Live3DRenderer : IDisposable
{
    private readonly GlDevice m_device;
    private readonly GltfModelCache m_models;
    private readonly Assets3DCatalog m_catalog;
    private readonly AnimationDriver m_driver = new();
    private readonly Live3DActorDraw m_draw;
    private readonly Dictionary<GltfTexture, uint> m_textures = new();
    private readonly uint m_program;
    private readonly uint m_shadowProgram;
    private readonly uint m_vao;
    private readonly uint m_vbo;
    private readonly uint m_ebo;
    private readonly uint m_white;
    private readonly uint m_flatNormal;
    private readonly uint m_defaultMr;
    private readonly int[] m_readback;
    private readonly int[] m_pointPos = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointColor = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointRadius = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointIntensity = new int[LightingRig.MaxPointLights];
    private readonly int m_sunDir, m_sunColor, m_ambient, m_rimColor, m_rimStrength, m_pointCount;
    private float[] m_vertices = new float[32768];
    private bool m_disposed;

    public Live3DRenderer(GlDevice device, Assets3DCatalog catalog, GltfModelCache models)
    {
        m_device = device;
        m_catalog = catalog;
        m_models = models;
        m_draw = new Live3DActorDraw(models);
        m_readback = new int[GlDevice.Width * GlDevice.Height];
        device.MakeCurrent();
        var gl = device.Gl;
        m_program = device.Compile(device.Header() + VertexSource, device.Header() + FragmentSource);
        m_shadowProgram = device.Compile(device.Header() + ShadowVertex, device.Header() + ShadowFragment);
        m_vao = gl.GenVertexArray();
        m_vbo = gl.GenBuffer();
        m_ebo = gl.GenBuffer();
        m_white = CreateSolid(gl, 255, 255, 255, 255);
        m_flatNormal = CreateSolid(gl, 128, 128, 255, 255);
        m_defaultMr = CreateSolid(gl, 0, 255, 255, 255);
        m_sunDir = gl.GetUniformLocation(m_program, "uSunDir");
        m_sunColor = gl.GetUniformLocation(m_program, "uSunColor");
        m_ambient = gl.GetUniformLocation(m_program, "uAmbient");
        m_rimColor = gl.GetUniformLocation(m_program, "uRimColor");
        m_rimStrength = gl.GetUniformLocation(m_program, "uRimStrength");
        m_pointCount = gl.GetUniformLocation(m_program, "uPointCount");
        for (var i = 0; i < LightingRig.MaxPointLights; i++)
        {
            m_pointPos[i] = gl.GetUniformLocation(m_program, "uPointPos[" + i + "]");
            m_pointColor[i] = gl.GetUniformLocation(m_program, "uPointColor[" + i + "]");
            m_pointRadius[i] = gl.GetUniformLocation(m_program, "uPointRadius[" + i + "]");
            m_pointIntensity[i] = gl.GetUniformLocation(m_program, "uPointIntensity[" + i + "]");
        }
    }

    public int[] Readback => m_readback;

    public int OpaquePixels { get; private set; }

    internal static string FragmentSource => FragmentShader;

    private LightingRig m_lighting;

    public bool TryRender(SceneSnapshot snapshot, Game game, LightingRig lighting = null)
    {
        m_lighting = lighting;
        try
        {
            Render(snapshot, game);
            OpaquePixels = CountOpaque(m_readback);
            return true;
        }
        catch
        {
            OpaquePixels = 0;
            return false;
        }
        finally
        {
            m_lighting = null;
        }
    }

    internal static int CountOpaque(ReadOnlySpan<int> pixels)
    {
        var count = 0;
        for (var i = 0; i < pixels.Length; i++)
        {
            if (((pixels[i] >> 24) & 255) >= 250)
                count++;
        }
        return count;
    }

    private void Render(SceneSnapshot snapshot, Game game)
    {
        m_device.MakeCurrent();
        var gl = m_device.Gl;
        var draws = new List<DrawItem>();
        foreach (var band in Live3DDepth.AssignBands(snapshot.Actors))
        {
            var actor = band.Actor;
            var hero = actor.Kind == ActorKind.Hero ? game.Character.MagicKey : null;
            var binding = m_catalog.TryBind(actor.Kind, actor.Palette, hero);
            if (binding == null)
                continue;
            var model = m_models.TryLoad(binding.Model);
            if (model == null)
                continue;
            var moves = MovesFor(actor, game);
            var driven = m_driver.Drive(actor, moves);
            var previous = driven.WeightFromPrevious > 0 ? AnimationDriver.ClipName(m_driver.PreviousClip(actor.Id)) : null;
            var clay = binding.StonePalettes.Contains(actor.Palette);
            var stoneAmount = clay ? 1f : Live3DDefeat.StoneAmount(actor, snapshot.TickCount);
            draws.Add(new DrawItem(actor, model, binding, driven.Clip, previous, driven.WeightFromPrevious,
                Live3DDefeat.PoseTime(actor, AnimationDriver.NormalizedTime(actor)),
                m_catalog.TintFor(binding, actor.Palette, clay), stoneAmount, band));
        }

        UnbindShadowSampler(gl);
        if (m_device.ShadowFramebuffer != 0)
            DrawShadowMap(gl, draws, snapshot);

        gl.BindFramebuffer(FramebufferTarget.Framebuffer, m_device.DrawFramebuffer);
        gl.Viewport(0, 0, GlDevice.Width, GlDevice.Height);
        gl.ClearColor(0, 0, 0, 0);
        gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        gl.Enable(EnableCap.DepthTest);
        gl.DepthFunc(DepthFunction.Lequal);
        gl.DepthMask(true);
        gl.Disable(EnableCap.Blend);
        gl.Disable(EnableCap.CullFace);
        gl.Disable(EnableCap.SampleAlphaToCoverage);
        gl.Disable(EnableCap.SampleCoverage);
        if (m_device.SampleCount > 1)
            gl.Enable(EnableCap.Multisample);

        gl.UseProgram(m_program);
        SetCommonUniforms(gl, snapshot);
        foreach (var draw in draws)
            DrawActor(gl, draw, snapshot, shadowPass: false);

        UnbindShadowSampler(gl);
        m_device.ReadBgra(m_readback);
    }

    private static void UnbindShadowSampler(GL gl)
    {
        gl.ActiveTexture(TextureUnit.Texture3);
        gl.BindTexture(TextureTarget.Texture2D, 0);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, 0);
    }

    private void DrawShadowMap(GL gl, List<DrawItem> draws, SceneSnapshot snapshot)
    {
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, m_device.ShadowFramebuffer);
        gl.Viewport(0, 0, GlDevice.ShadowSize, GlDevice.ShadowSize);
        gl.Clear(ClearBufferMask.DepthBufferBit);
        gl.Enable(EnableCap.DepthTest);
        gl.DepthFunc(DepthFunction.Lequal);
        gl.Disable(EnableCap.CullFace);
        gl.UseProgram(m_shadowProgram);
        gl.Uniform1(gl.GetUniformLocation(m_shadowProgram, "uScale"), Live3DCameraTuner.Scale);
        foreach (var draw in draws)
            DrawActor(gl, draw, snapshot, shadowPass: true);
    }

    private void DrawActor(GL gl, DrawItem draw, SceneSnapshot snapshot, bool shadowPass)
    {
        var posed = m_draw.Pose(draw.Model, draw.Binding, draw.Actor, draw.Clip, draw.Time, draw.Previous,
            draw.PreviousWeight, snapshot.TickCount, draw.StoneAmount > 0.5f);
        var yaw = ObliqueCamera.ArtisticYaw(draw.Actor.Facing, draw.Model.FacesPlusZ)
            + Live3DMount.ExtraYaw(draw.Actor, snapshot);
        var program = shadowPass ? m_shadowProgram : m_program;
        gl.Uniform3(gl.GetUniformLocation(program, "uActor"), (float)draw.Actor.X, (float)draw.Actor.Z, (float)draw.Actor.Y);
        gl.Uniform1(gl.GetUniformLocation(program, "uYaw"), yaw);
        gl.Uniform1(gl.GetUniformLocation(program, "uGround"), (float)draw.Actor.Ground);
        if (!shadowPass)
        {
            gl.Uniform3(gl.GetUniformLocation(program, "uTint"), draw.Tint[0], draw.Tint[1], draw.Tint[2]);
            gl.Uniform1(gl.GetUniformLocation(program, "uFlash"), draw.Actor.Flash > 0 ? 1f : 0f);
            gl.Uniform1(gl.GetUniformLocation(program, "uStone"), draw.StoneAmount);
            gl.Uniform1(gl.GetUniformLocation(program, "uBandFar"), draw.Band.FarNdc);
            gl.Uniform1(gl.GetUniformLocation(program, "uBandNear"), draw.Band.NearNdc);
        }

        gl.BindVertexArray(m_vao);
        foreach (var primitive in posed)
        {
            if (shadowPass && primitive.Trail)
                continue;
            var count = primitive.Positions.Length / 3;
            EnsureVertices(count * 8);
            for (var i = 0; i < count; i++)
            {
                m_vertices[i * 8] = primitive.Positions[i * 3];
                m_vertices[i * 8 + 1] = primitive.Positions[i * 3 + 1];
                m_vertices[i * 8 + 2] = primitive.Positions[i * 3 + 2];
                m_vertices[i * 8 + 3] = primitive.Normals[i * 3];
                m_vertices[i * 8 + 4] = primitive.Normals[i * 3 + 1];
                m_vertices[i * 8 + 5] = primitive.Normals[i * 3 + 2];
                m_vertices[i * 8 + 6] = primitive.Uvs != null && primitive.Uvs.Length > i * 2 + 1 ? primitive.Uvs[i * 2] : 0;
                m_vertices[i * 8 + 7] = primitive.Uvs != null && primitive.Uvs.Length > i * 2 + 1 ? primitive.Uvs[i * 2 + 1] : 0;
            }
            if (!shadowPass)
            {
                if (primitive.Trail)
                {
                    gl.Enable(EnableCap.Blend);
                    gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                    gl.DepthMask(false);
                    gl.Uniform3(gl.GetUniformLocation(program, "uTint"), 1f, 1f, 1f);
                }
                gl.Uniform4(gl.GetUniformLocation(program, "uBaseColor"),
                    primitive.BaseColor.X, primitive.BaseColor.Y, primitive.BaseColor.Z, primitive.BaseColor.W);
                gl.Uniform1(gl.GetUniformLocation(program, "uHasTexture"), primitive.Texture != null ? 1f : 0f);
                gl.Uniform1(gl.GetUniformLocation(program, "uMetal"), primitive.Metal ? 1f : 0f);
                gl.Uniform1(gl.GetUniformLocation(program, "uTrail"), primitive.Trail ? 1f : 0f);
                gl.Uniform1(gl.GetUniformLocation(program, "uNormalScale"), primitive.NormalScale);
                gl.Uniform1(gl.GetUniformLocation(program, "uMetallicFactor"), primitive.MetallicFactor);
                gl.Uniform1(gl.GetUniformLocation(program, "uRoughnessFactor"), primitive.RoughnessFactor);
                gl.ActiveTexture(TextureUnit.Texture0);
                gl.BindTexture(TextureTarget.Texture2D, Texture(gl, primitive.Texture, m_white));
                gl.Uniform1(gl.GetUniformLocation(program, "uAlbedo"), 0);
                gl.ActiveTexture(TextureUnit.Texture1);
                gl.BindTexture(TextureTarget.Texture2D, Texture(gl, primitive.NormalTexture, m_flatNormal));
                gl.Uniform1(gl.GetUniformLocation(program, "uNormalMap"), 1);
                gl.ActiveTexture(TextureUnit.Texture2);
                gl.BindTexture(TextureTarget.Texture2D, Texture(gl, primitive.MetallicRoughnessTexture, m_defaultMr));
                gl.Uniform1(gl.GetUniformLocation(program, "uMetalRough"), 2);
                gl.ActiveTexture(TextureUnit.Texture3);
                gl.BindTexture(TextureTarget.Texture2D, m_device.ShadowTexture);
                gl.Uniform1(gl.GetUniformLocation(program, "uShadowMap"), 3);
                gl.Uniform1(gl.GetUniformLocation(program, "uHasShadow"), m_device.ShadowFramebuffer != 0 ? 1f : 0f);
            }
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, m_vbo);
            unsafe
            {
                fixed (float* ptr = m_vertices)
                    gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(count * 8 * sizeof(float)), ptr, BufferUsageARB.DynamicDraw);
            }
            gl.EnableVertexAttribArray(0);
            gl.EnableVertexAttribArray(1);
            gl.EnableVertexAttribArray(2);
            unsafe
            {
                gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)0);
                gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)(3 * sizeof(float)));
                gl.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)(6 * sizeof(float)));
            }
            gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, m_ebo);
            unsafe
            {
                fixed (uint* ptr = primitive.Source.Indices)
                    gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(primitive.Source.Indices.Length * sizeof(uint)), ptr, BufferUsageARB.DynamicDraw);
                gl.DrawElements(PrimitiveType.Triangles, (uint)primitive.Source.Indices.Length, DrawElementsType.UnsignedInt, null);
            }
            if (!shadowPass && primitive.Trail)
            {
                gl.DepthMask(true);
                gl.Disable(EnableCap.Blend);
                gl.Uniform3(gl.GetUniformLocation(program, "uTint"), draw.Tint[0], draw.Tint[1], draw.Tint[2]);
            }
        }

        if (!shadowPass && !draw.Actor.Mounted)
            DrawContactBlob(gl, draw.Actor, snapshot, draw.Band);
    }

    private void DrawContactBlob(GL gl, ActorSnapshot actor, SceneSnapshot snapshot, Live3DDepthBand band)
    {
        var height = Math.Max(0, actor.Ground - actor.Y);
        var alpha = (float)(0.70 / (1 + height / 36.0));
        var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Ground, snapshot.CameraX, snapshot.CameraY);
        sx += snapshot.SceneShake.X;
        sy += snapshot.SceneShake.Y;
        var rx = 14.5;
        var ry = 5.0;
        const int segments = 20;
        var verts = new float[(segments + 2) * 8];
        verts[0] = (float)sx;
        verts[1] = (float)sy;
        verts[4] = 1;
        for (var i = 0; i <= segments; i++)
        {
            var a = i * MathF.PI * 2f / segments;
            var o = (i + 1) * 8;
            verts[o] = (float)(sx + Math.Cos(a) * rx);
            verts[o + 1] = (float)(sy + Math.Sin(a) * ry);
            verts[o + 4] = 1;
        }
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
        gl.DepthMask(false);
        gl.Uniform1(gl.GetUniformLocation(m_program, "uBlob"), 1f);
        gl.Uniform1(gl.GetUniformLocation(m_program, "uBandFar"), band.FarNdc);
        gl.Uniform1(gl.GetUniformLocation(m_program, "uBandNear"), band.NearNdc);
        gl.Uniform1(gl.GetUniformLocation(m_program, "uHasTexture"), 0f);
        gl.Uniform1(gl.GetUniformLocation(m_program, "uMetal"), 0f);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, m_vbo);
        unsafe
        {
            fixed (float* ptr = verts)
                gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(verts.Length * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
            gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)0);
            gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)(3 * sizeof(float)));
            gl.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)(6 * sizeof(float)));
        }
        gl.Uniform1(gl.GetUniformLocation(m_program, "uBlobAlpha"), alpha * 0.35f);
        gl.DrawArrays(PrimitiveType.TriangleFan, 0, (uint)(segments + 2));
        for (var i = 0; i <= segments; i++)
        {
            var a = i * MathF.PI * 2f / segments;
            var o = (i + 1) * 8;
            verts[o] = (float)(sx + Math.Cos(a) * rx * 0.62);
            verts[o + 1] = (float)(sy + Math.Sin(a) * ry * 0.62);
        }
        unsafe
        {
            fixed (float* ptr = verts)
                gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(verts.Length * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
        }
        gl.Uniform1(gl.GetUniformLocation(m_program, "uBlobAlpha"), alpha);
        gl.DrawArrays(PrimitiveType.TriangleFan, 0, (uint)(segments + 2));
        gl.Uniform1(gl.GetUniformLocation(m_program, "uBlob"), 0f);
        gl.DepthMask(true);
        gl.Disable(EnableCap.Blend);
    }

    private void SetCommonUniforms(GL gl, SceneSnapshot snapshot)
    {
        gl.Uniform2(gl.GetUniformLocation(m_program, "uCamera"), (float)snapshot.CameraX, (float)snapshot.CameraY);
        gl.Uniform2(gl.GetUniformLocation(m_program, "uShake"), snapshot.SceneShake.X, snapshot.SceneShake.Y);
        gl.Uniform1(gl.GetUniformLocation(m_program, "uPitch"), Live3DCameraTuner.PitchRadians);
        gl.Uniform1(gl.GetUniformLocation(m_program, "uScale"), Live3DCameraTuner.Scale);
        gl.Uniform1(gl.GetUniformLocation(m_program, "uFootY"), Live3DCameraTuner.FootY);
        gl.Uniform1(gl.GetUniformLocation(m_program, "uCameraX"), (float)snapshot.CameraX);
        if (m_lighting != null)
        {
            var stage = m_lighting.Stage;
            gl.Uniform3(m_sunDir, stage.SunX, stage.SunY, -stage.SunZ);
            gl.Uniform3(m_sunColor, stage.SunR, stage.SunG, stage.SunB);
            gl.Uniform3(m_ambient, stage.AmbientR, stage.AmbientG, stage.AmbientB);
            gl.Uniform3(m_rimColor, stage.RimR, stage.RimG, stage.RimB);
            gl.Uniform1(m_rimStrength, stage.RimStrength);
            gl.Uniform1(m_pointCount, m_lighting.PointCount);
            for (var i = 0; i < LightingRig.MaxPointLights; i++)
            {
                var light = i < m_lighting.PointCount ? m_lighting[i] : default;
                gl.Uniform3(m_pointPos[i], light.X, light.Y, light.Z);
                gl.Uniform3(m_pointColor[i], light.R, light.G, light.B);
                gl.Uniform1(m_pointRadius[i], light.Radius);
                gl.Uniform1(m_pointIntensity[i], light.Intensity);
            }
        }
        else
        {
            gl.Uniform3(m_sunDir, Live3DShading.Fallback.SunX, Live3DShading.Fallback.SunY, -Live3DShading.Fallback.SunZ);
            gl.Uniform3(m_sunColor, Live3DShading.Fallback.SunR, Live3DShading.Fallback.SunG, Live3DShading.Fallback.SunB);
            gl.Uniform3(m_ambient, Live3DShading.Fallback.AmbientR, Live3DShading.Fallback.AmbientG, Live3DShading.Fallback.AmbientB);
            gl.Uniform3(m_rimColor, Live3DShading.Fallback.RimR, Live3DShading.Fallback.RimG, Live3DShading.Fallback.RimB);
            gl.Uniform1(m_rimStrength, Live3DShading.Fallback.RimStrength);
            gl.Uniform1(m_pointCount, 0);
        }
        gl.Uniform1(gl.GetUniformLocation(m_program, "uBlob"), 0f);
        gl.Uniform1(gl.GetUniformLocation(m_shadowProgram, "uCameraX"), (float)snapshot.CameraX);
    }

    private uint Texture(GL gl, GltfTexture texture, uint fallback)
    {
        if (texture == null)
            return fallback;
        if (m_textures.TryGetValue(texture, out var id))
            return id;
        id = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, id);
        unsafe
        {
            fixed (byte* ptr = texture.Rgba)
                gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)texture.Width, (uint)texture.Height, 0,
                    PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        }
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
        m_textures[texture] = id;
        return id;
    }

    private static uint CreateSolid(GL gl, byte r, byte g, byte b, byte a)
    {
        var id = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, id);
        Span<byte> pixel = [r, g, b, a];
        unsafe
        {
            fixed (byte* ptr = pixel)
                gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, 1, 1, 0, PixelFormat.Rgba, PixelType.UnsignedByte, ptr);
        }
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        return id;
    }

    private void EnsureVertices(int floats)
    {
        if (m_vertices.Length < floats)
            m_vertices = new float[floats];
    }

    internal static Moves MovesFor(ActorSnapshot actor, Game game)
    {
        if (actor.Kind == ActorKind.Hero)
            return game.Character.Moves;
        foreach (var live in game.Actors)
        {
            if (live.Id == actor.Id)
                return live.Moves;
        }
        return actor.Kind switch
        {
            ActorKind.Heninger => Moves.Heninger,
            ActorKind.Longmoan => Moves.Longmoan,
            ActorKind.Amazon => Moves.Amazon,
            ActorKind.Skeleton => Moves.Skeleton,
            ActorKind.Knight => Moves.Knight,
            ActorKind.BadBrother => Moves.Brother,
            ActorKind.Thief => Moves.Thief,
            ActorKind.Villager => actor.Palette == 0x18 ? Moves.Heninger : Moves.Thief,
            ActorKind.DeathAdder => Moves.DeathAdder,
            ActorKind.Chicken => Moves.Chicken,
            ActorKind.BlueDragon or ActorKind.RedDragon => Moves.BlueDragon,
            _ => null
        };
    }

    public void Dispose()
    {
        if (m_disposed)
            return;
        m_disposed = true;
        try
        {
            m_device.MakeCurrent();
            foreach (var id in m_textures.Values)
                m_device.Gl.DeleteTexture(id);
            m_device.Gl.DeleteTexture(m_white);
            m_device.Gl.DeleteTexture(m_flatNormal);
            m_device.Gl.DeleteTexture(m_defaultMr);
            m_device.Gl.DeleteBuffer(m_vbo);
            m_device.Gl.DeleteBuffer(m_ebo);
            m_device.Gl.DeleteProgram(m_program);
            m_device.Gl.DeleteProgram(m_shadowProgram);
            m_device.Gl.DeleteVertexArray(m_vao);
        }
        catch
        {
            // ignored
        }
    }

    private readonly record struct DrawItem(
        ActorSnapshot Actor, GltfModel Model, Actor3DBinding Binding,
        Live3DClip Clip, string Previous, float PreviousWeight, float Time, float[] Tint, float StoneAmount,
        Live3DDepthBand Band);

    private const string VertexSource = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNrm;
        layout(location = 2) in vec2 aUv;
        uniform vec3 uActor;
        uniform float uYaw;
        uniform float uGround;
        uniform vec2 uCamera;
        uniform vec2 uShake;
        uniform float uBlob;
        uniform float uPitch;
        uniform float uScale;
        uniform float uFootY;
        uniform float uBandFar;
        uniform float uBandNear;
        uniform float uCameraX;
        out vec3 vNrm;
        out vec3 vWorld;
        out vec3 vLocal;
        out vec2 vUv;
        out vec4 vShadow;
        void main() {
            vUv = aUv;
            if (uBlob > 0.5) {
                float sx = aPos.x + uShake.x;
                float sy = aPos.y + uShake.y;
                gl_Position = vec4(sx / 160.0 - 1.0, 1.0 - sy / 112.0, uBandFar, 1.0);
                vNrm = vec3(0.0, 1.0, 0.0);
                vWorld = aPos;
                vLocal = aPos;
                vShadow = vec4(0.0);
                return;
            }
            float c = cos(uYaw);
            float s = sin(uYaw);
            vec3 p = aPos * uScale;
            float x1 = p.x * c + p.z * s;
            float z1 = -p.x * s + p.z * c;
            float cp = cos(uPitch);
            float sp = sin(uPitch);
            float ry = p.y * cp - z1 * sp;
            float rz = p.y * sp + z1 * cp;
            float wx = uActor.x + x1;
            float wz = uActor.y + rz;
            float dz0 = uActor.y - 4096.0;
            float footX = uActor.x - 4096.0 + uCamera.x + 8.0;
            float footY = dz0 - floor(dz0 / 4.0) + (uActor.z + uFootY) - 4096.0 + uCamera.y;
            float sx = footX + x1 + uShake.x;
            float sy = footY - ry + uShake.y;
            float local = clamp((wz - uActor.y) / 56.0, -1.0, 1.0);
            float t = (local + 1.0) * 0.5;
            float ndcZ = mix(uBandFar, uBandNear, t);
            gl_Position = vec4(sx / 160.0 - 1.0, 1.0 - sy / 112.0, ndcZ, 1.0);
            vec3 n1 = vec3(aNrm.x * c + aNrm.z * s, aNrm.y, -aNrm.x * s + aNrm.z * c);
            vec3 n = vec3(n1.x, n1.y * cp - n1.z * sp, n1.y * sp + n1.z * cp);
            vNrm = n;
            vWorld = vec3(wx, ry, wz);
            vLocal = vec3(x1, ry, rz);
            float shadowX = (uActor.x + (aPos.x * c + aPos.z * s) * uScale - 4096.0 + uCameraX) / 180.0;
            float shadowY = ((uActor.y + (-aPos.x * s + aPos.z * c) * uScale) - 4096.0) / 80.0;
            float shadowZ = 1.0 - (aPos.y * uScale) / 60.0;
            vShadow = vec4(shadowX * 0.5 + 0.5, shadowY * 0.5 + 0.5, shadowZ * 0.5 + 0.5, 1.0);
        }
        """;

    private const string FragmentShader = """
        in vec3 vNrm;
        in vec3 vWorld;
        in vec3 vLocal;
        in vec2 vUv;
        in vec4 vShadow;
        uniform vec4 uBaseColor;
        uniform vec3 uTint;
        uniform vec3 uActor;
        uniform vec3 uSunDir;
        uniform vec3 uSunColor;
        uniform vec3 uAmbient;
        uniform vec3 uRimColor;
        uniform float uRimStrength;
        uniform int uPointCount;
        uniform vec3 uPointPos[8];
        uniform vec3 uPointColor[8];
        uniform float uPointRadius[8];
        uniform float uPointIntensity[8];
        uniform float uFlash;
        uniform float uBlob;
        uniform float uBlobAlpha;
        uniform float uHasTexture;
        uniform float uStone;
        uniform float uMetal;
        uniform float uTrail;
        uniform float uNormalScale;
        uniform float uMetallicFactor;
        uniform float uRoughnessFactor;
        uniform float uHasShadow;
        uniform sampler2D uAlbedo;
        uniform sampler2D uNormalMap;
        uniform sampler2D uMetalRough;
        uniform sampler2D uShadowMap;
        out vec4 fragColor;

        vec3 SafeNormalize(vec3 v, vec3 fallback) {
            float len2 = dot(v, v);
            if (len2 < 1e-8) return fallback;
            return v * inversesqrt(len2);
        }

        vec3 PerturbNormal(vec3 N, vec3 p, vec2 uv, vec3 mapSample, float scale) {
            vec3 dp1 = dFdx(p);
            vec3 dp2 = dFdy(p);
            vec2 duv1 = dFdx(uv);
            vec2 duv2 = dFdy(uv);
            vec3 dp2perp = cross(dp2, N);
            vec3 dp1perp = cross(N, dp1);
            vec3 T = dp2perp * duv1.x + dp1perp * duv2.x;
            vec3 B = dp2perp * duv1.y + dp1perp * duv2.y;
            float len2 = max(dot(T, T), dot(B, B));
            if (len2 < 1e-8) return N;
            float invmax = inversesqrt(len2);
            mat3 TBN = mat3(T * invmax, B * invmax, N);
            vec3 n = mapSample * 2.0 - 1.0;
            n.xy *= scale;
            vec3 r = TBN * n;
            if (dot(r, r) < 1e-8) return N;
            return SafeNormalize(r, N);
        }

        float DistributionGGX(float ndoth, float roughness) {
            float a = roughness * roughness;
            float a2 = a * a;
            float d = ndoth * ndoth * (a2 - 1.0) + 1.0;
            return a2 / max(3.14159265 * d * d, 1e-5);
        }

        float GeometrySchlickGGX(float ndotx, float roughness) {
            float r = roughness + 1.0;
            float k = (r * r) / 8.0;
            return ndotx / (ndotx * (1.0 - k) + k);
        }

        vec3 FresnelSchlick(float vdoth, vec3 f0) {
            return f0 + (1.0 - f0) * pow(max(1.0 - vdoth, 0.0), 5.0);
        }

        vec3 FresnelSchlickRoughness(float ndotv, vec3 f0, float roughness) {
            return f0 + (max(vec3(1.0 - roughness), f0) - f0) * pow(1.0 - clamp(ndotv, 0.0, 1.0), 5.0);
        }

        vec3 SampleEnv(vec3 R, vec3 sky, vec3 ground) {
            vec3 specSky = sky * 1.32 + vec3(0.20, 0.22, 0.26);
            vec3 horizon = mix(ground, specSky, 0.52) * 1.12 + vec3(0.10, 0.11, 0.13);
            float up = clamp(R.y, -1.0, 1.0);
            if (up >= 0.0) return mix(horizon, specSky, up);
            return mix(horizon, ground * 0.92, -up);
        }

        vec3 SpecularIbl(vec3 n, vec3 view, vec3 f0, float roughness, vec3 sky, vec3 ground, vec3 irradiance) {
            vec3 R = reflect(-view, n);
            vec3 env = mix(SampleEnv(R, sky, ground), irradiance, roughness);
            return env * FresnelSchlickRoughness(max(dot(n, view), 0.0), f0, roughness);
        }

        vec3 Aces(vec3 x) {
            const float a = 2.51;
            const float b = 0.03;
            const float c = 2.43;
            const float d = 0.59;
            const float e = 0.14;
            return clamp((x * (a * x + b)) / (x * (c * x + d) + e), 0.0, 1.0);
        }

        float ShadowPCF(vec4 coord, float ndotl) {
            if (uHasShadow < 0.5) return 1.0;
            vec3 proj = coord.xyz;
            if (proj.x < 0.0 || proj.x > 1.0 || proj.y < 0.0 || proj.y > 1.0) return 1.0;
            float bias = max(0.0045 * (1.0 - ndotl), 0.0018);
            float shadow = 0.0;
            vec2 texel = vec2(1.0 / 1024.0);
            for (int y = -1; y <= 1; y++) {
                for (int x = -1; x <= 1; x++) {
                    float depth = texture(uShadowMap, proj.xy + vec2(float(x), float(y)) * texel).r;
                    shadow += (proj.z - bias) > depth ? 0.0 : 1.0;
                }
            }
            return mix(0.38, 1.0, shadow / 9.0);
        }

        void main() {
            if (uBlob > 0.5) {
                float a = uBlobAlpha;
                fragColor = vec4(vec3(0.01, 0.008, 0.006) * a, a);
                return;
            }
            if (uTrail > 0.5) {
                float fade = mix(0.06, 0.94, clamp(vUv.y, 0.0, 1.0));
                float edge = smoothstep(0.0, 0.32, vUv.x) * smoothstep(1.0, 0.58, vUv.x);
                float a = uBaseColor.a * fade * max(edge, 0.10);
                fragColor = vec4(uBaseColor.rgb * a, a);
                return;
            }
            vec3 n = SafeNormalize(vNrm, vec3(0.0, 1.0, 0.0));
            vec3 sampled = uHasTexture > 0.5 ? texture(uAlbedo, vUv).rgb : uBaseColor.rgb;
            vec3 albedo = pow(max(sampled * uTint, vec3(0.0)), vec3(2.2));
            if (uStone > 0.001) {
                float g = dot(albedo, vec3(0.30, 0.50, 0.20));
                vec3 stone = mix(vec3(g), vec3(0.26, 0.24, 0.20), 0.45);
                albedo = mix(albedo, stone, clamp(uStone, 0.0, 1.0));
            }
            vec3 nmap = texture(uNormalMap, vUv).rgb;
            n = PerturbNormal(n, vLocal, vUv, nmap, max(uNormalScale, 0.0));
            vec3 mr = texture(uMetalRough, vUv).rgb;
            float roughness = clamp(mr.g * uRoughnessFactor, 0.045, 1.0);
            float metallic = clamp(mr.b * uMetallicFactor, 0.0, 1.0);
            if (uMetal > 0.5) {
                metallic = max(metallic, 0.72);
                roughness = min(roughness, 0.38);
            }
            float hemi = clamp(n.y * 0.5 + 0.5, 0.0, 1.0);
            vec3 sky = uAmbient * vec3(0.72, 0.78, 0.92) + vec3(0.10, 0.12, 0.16);
            vec3 ground = uAmbient * vec3(0.38, 0.30, 0.24) + vec3(0.06, 0.04, 0.03);
            vec3 irradiance = mix(ground, sky, hemi);
            vec3 l = SafeNormalize(uSunDir, vec3(0.0, 0.35, 1.0));
            vec3 view = SafeNormalize(vec3(0.0, 0.18, 1.0), vec3(0.0, 0.0, 1.0));
            float ndotl = max(dot(n, l), 0.0);
            float ndotv = max(dot(n, view), 0.001);
            vec3 h = SafeNormalize(l + view, n);
            float ndoth = max(dot(n, h), 0.0);
            float vdoth = max(dot(view, h), 0.0);
            float D = DistributionGGX(ndoth, roughness);
            float G = GeometrySchlickGGX(ndotv, roughness) * GeometrySchlickGGX(ndotl, roughness);
            vec3 f0 = mix(vec3(0.04), albedo, metallic);
            vec3 F = FresnelSchlick(vdoth, f0);
            vec3 spec = (D * G * F) / max(4.0 * ndotv * ndotl, 0.001);
            vec3 kd = (1.0 - F) * (1.0 - metallic);
            vec3 diffuse = kd * albedo / 3.14159265;
            float shadow = ShadowPCF(vShadow, ndotl);
            vec3 sun = uSunColor * vec3(0.92, 0.82, 0.68);
            vec3 specularIbl = SpecularIbl(n, view, f0, roughness, sky, ground, irradiance);
            vec3 lit = albedo * irradiance * (1.0 - metallic) + specularIbl;
            lit += (diffuse + spec) * sun * ndotl * shadow;
            float ndotvRim = max(dot(n, view), 0.0);
            float rim = pow(max(1.0 - ndotvRim, 0.0), 3.1) * uRimStrength * 0.28;
            lit += uRimColor * rim;
            vec3 fragArcade = vec3(vWorld.x, uActor.z - vWorld.y, vWorld.z);
            for (int i = 0; i < 8; i++) {
                if (i >= uPointCount) break;
                vec3 delta = fragArcade - uPointPos[i];
                float dist = length(delta);
                float radius = max(uPointRadius[i], 1.0);
                if (dist >= radius) continue;
                float atten = 1.0 - dist / radius;
                atten *= atten * uPointIntensity[i] * 0.55;
                vec3 L = dist > 0.0001 ? -delta / dist : vec3(0.0, -1.0, 0.0);
                vec3 Lp = vec3(L.x, -L.y, L.z);
                float pNdotL = max(dot(n, Lp), 0.0);
                vec3 pH = SafeNormalize(Lp + view, n);
                float pD = DistributionGGX(max(dot(n, pH), 0.0), roughness);
                float pG = GeometrySchlickGGX(ndotv, roughness) * GeometrySchlickGGX(pNdotL, roughness);
                vec3 pF = FresnelSchlick(max(dot(view, pH), 0.0), f0);
                vec3 pSpec = (pD * pG * pF) / max(4.0 * ndotv * pNdotL, 0.001);
                vec3 pDiff = (1.0 - pF) * (1.0 - metallic) * albedo / 3.14159265;
                lit += (pDiff + pSpec) * uPointColor[i] * atten * pNdotL;
            }
            if (uFlash > 0.5) lit = mix(lit, vec3(1.0), 0.65);
            if (any(isnan(lit)) || any(isinf(lit))) lit = vec3(0.45, 0.38, 0.32);
            lit = Aces(max(lit, vec3(0.0)) * 0.92);
            lit = pow(max(lit, vec3(0.0)), vec3(1.0 / 2.2));
            if (any(isnan(lit)) || any(isinf(lit))) lit = vec3(0.45, 0.38, 0.32);
            fragColor = vec4(clamp(lit, 0.0, 1.0), 1.0);
        }
        """;

    private const string ShadowVertex = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNrm;
        layout(location = 2) in vec2 aUv;
        uniform vec3 uActor;
        uniform float uYaw;
        uniform float uCameraX;
        uniform float uScale;
        void main() {
            float c = cos(uYaw);
            float s = sin(uYaw);
            vec3 p = aPos * uScale;
            float rx = p.x * c + p.z * s;
            float rz = -p.x * s + p.z * c;
            float wx = uActor.x + rx;
            float wz = uActor.y + rz;
            float sx = wx - 4096.0 + uCameraX;
            float sy = p.y;
            gl_Position = vec4(sx / 180.0, (wz - 4096.0) / 80.0, 1.0 - sy / 60.0, 1.0);
        }
        """;

    private const string ShadowFragment = """
        out vec4 fragColor;
        void main() { fragColor = vec4(1.0); }
        """;
}
