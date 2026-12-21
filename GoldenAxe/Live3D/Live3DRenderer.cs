using System;
using System.Collections.Generic;
using System.Numerics;
using SharpGLTF.Transforms;
using Silk.NET.OpenGL;

namespace GoldenAxe;

/// <summary>GPU-skinned Live 3D pass: sun lighting, rim light, contact blob and a directional shadow map.</summary>
internal sealed class Live3DRenderer : IDisposable
{
    private readonly GlDevice m_device;
    private readonly GltfModelCache m_models;
    private readonly Assets3DCatalog m_catalog;
    private readonly AnimationDriver m_driver = new();
    private readonly Dictionary<string, GpuMesh> m_gpu = new(StringComparer.OrdinalIgnoreCase);
    private readonly uint m_program;
    private readonly uint m_shadowProgram;
    private readonly uint m_vao;
    private readonly int[] m_readback;
    private readonly int[] m_pointPos = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointColor = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointRadius = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointIntensity = new int[LightingRig.MaxPointLights];
    private readonly int m_sunDir, m_sunColor, m_ambient, m_rimColor, m_rimStrength, m_pointCount;
    private bool m_disposed;

    public Live3DRenderer(GlDevice device, Assets3DCatalog catalog, GltfModelCache models)
    {
        m_device = device;
        m_catalog = catalog;
        m_models = models;
        m_readback = new int[GlDevice.Width * GlDevice.Height];
        device.MakeCurrent();
        var gl = device.Gl;
        m_program = device.Compile(device.Header() + VertexSource, device.Header() + FragmentSource);
        m_shadowProgram = device.Compile(device.Header() + ShadowVertex, device.Header() + ShadowFragment);
        m_vao = gl.GenVertexArray();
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
        foreach (var actor in snapshot.Actors)
        {
            var hero = actor.Kind == ActorKind.Hero ? game.Character.MagicKey : null;
            var binding = m_catalog.TryBind(actor.Kind, actor.Palette, hero);
            if (binding == null)
                continue;
            var model = m_models.TryLoad(binding.Model);
            if (model == null)
                continue;
            var moves = MovesFor(actor, game);
            var driven = m_driver.Drive(actor, moves);
            var clip = AnimationDriver.ClipName(driven.Clip);
            var previous = driven.WeightFromPrevious > 0 ? AnimationDriver.ClipName(m_driver.PreviousClip(actor.Id)) : null;
            draws.Add(new DrawItem(actor, model, binding, clip, previous, driven.WeightFromPrevious,
                AnimationDriver.NormalizedTime(actor), m_catalog.TintFor(binding, actor.Palette)));
        }

        if (m_device.ShadowFramebuffer != 0)
            DrawShadowMap(gl, draws, snapshot);

        gl.BindFramebuffer(FramebufferTarget.Framebuffer, m_device.Framebuffer);
        gl.Viewport(0, 0, GlDevice.Width, GlDevice.Height);
        gl.ClearColor(0, 0, 0, 0);
        gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        gl.Enable(EnableCap.DepthTest);
        gl.DepthFunc(DepthFunction.Lequal);
        gl.DepthMask(true);
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        gl.Disable(EnableCap.CullFace);

        gl.UseProgram(m_program);
        SetCommonUniforms(gl, snapshot);
        foreach (var draw in draws)
            DrawActor(gl, draw, snapshot, shadowPass: false);

        m_device.ReadBgra(m_readback);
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
        foreach (var draw in draws)
            DrawActor(gl, draw, snapshot, shadowPass: true);
    }

    private void DrawActor(GL gl, DrawItem draw, SceneSnapshot snapshot, bool shadowPass)
    {
        var instance = draw.Model.Template.CreateInstance();
        GltfModelCache.Pose(instance, draw.Model, draw.Clip, draw.Time, draw.Previous, draw.PreviousWeight);
        IReadOnlyList<Matrix4x4> bones = Array.Empty<Matrix4x4>();
        for (var d = 0; d < instance.Count; d++)
        {
            if (instance[d].Transform is SkinnedTransform skin)
            {
                bones = skin.SkinMatrices;
                break;
            }
        }

        var yaw = ObliqueCamera.ArtisticYaw(draw.Actor.Facing);
        var program = shadowPass ? m_shadowProgram : m_program;
        gl.Uniform3(gl.GetUniformLocation(program, "uActor"), (float)draw.Actor.X, (float)draw.Actor.Z, (float)draw.Actor.Y);
        gl.Uniform1(gl.GetUniformLocation(program, "uFacing"), draw.Actor.Facing < 0 ? -1f : 1f);
        gl.Uniform1(gl.GetUniformLocation(program, "uYaw"), yaw);
        gl.Uniform1(gl.GetUniformLocation(program, "uGround"), (float)draw.Actor.Ground);
        gl.Uniform3(gl.GetUniformLocation(program, "uTint"), draw.Tint[0], draw.Tint[1], draw.Tint[2]);
        gl.Uniform1(gl.GetUniformLocation(program, "uFlash"), draw.Actor.Flash > 0 ? 1f : 0f);

        var mesh = Gpu(draw.Model);
        gl.BindVertexArray(m_vao);
        for (var p = 0; p < draw.Model.Primitives.Count; p++)
        {
            var primitive = draw.Model.Primitives[p];
            var posed = mesh.Pose(p, primitive, bones);
            gl.Uniform4(gl.GetUniformLocation(program, "uBaseColor"),
                primitive.BaseColor.X, primitive.BaseColor.Y, primitive.BaseColor.Z, primitive.BaseColor.W);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, posed.Vbo);
            unsafe
            {
                gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(posed.Vertices.Length * sizeof(float)), posed.Vertices, BufferUsageARB.DynamicDraw);
            }
            gl.EnableVertexAttribArray(0);
            gl.EnableVertexAttribArray(1);
            unsafe
            {
                gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 6 * sizeof(float), (void*)0);
                gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 6 * sizeof(float), (void*)(3 * sizeof(float)));
            }
            gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, posed.Ebo);
            unsafe
            {
                gl.DrawElements(PrimitiveType.Triangles, (uint)primitive.Indices.Length, DrawElementsType.UnsignedInt, null);
            }
        }

        if (!shadowPass)
            DrawContactBlob(gl, draw.Actor, snapshot);
    }

    private void DrawContactBlob(GL gl, ActorSnapshot actor, SceneSnapshot snapshot)
    {
        var height = Math.Max(0, actor.Ground - actor.Y);
        var alpha = (float)(0.38 / (1 + height / 36.0));
        var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Ground, snapshot.CameraX, snapshot.CameraY);
        sx += snapshot.SceneShake.X;
        sy += snapshot.SceneShake.Y;
        var rx = 10.0;
        var ry = 3.2;
        float[] verts =
        [
            (float)(sx - rx), (float)sy, 0, 0, 1, 0,
            (float)(sx + rx), (float)sy, 0, 0, 1, 0,
            (float)sx, (float)(sy - ry), 0, 0, 1, 0,
            (float)(sx - rx), (float)sy, 0, 0, 1, 0,
            (float)(sx + rx), (float)sy, 0, 0, 1, 0,
            (float)sx, (float)(sy + ry), 0, 0, 1, 0
        ];
        gl.Uniform1(gl.GetUniformLocation(m_program, "uBlob"), 1f);
        gl.Uniform1(gl.GetUniformLocation(m_program, "uBlobAlpha"), alpha);
        var vbo = gl.GenBuffer();
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
        unsafe
        {
            fixed (float* ptr = verts)
                gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(verts.Length * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
            gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 6 * sizeof(float), (void*)0);
            gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 6 * sizeof(float), (void*)(3 * sizeof(float)));
        }
        gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
        gl.DeleteBuffer(vbo);
        gl.Uniform1(gl.GetUniformLocation(m_program, "uBlob"), 0f);
    }

    private void SetCommonUniforms(GL gl, SceneSnapshot snapshot)
    {
        gl.Uniform2(gl.GetUniformLocation(m_program, "uCamera"), (float)snapshot.CameraX, (float)snapshot.CameraY);
        gl.Uniform2(gl.GetUniformLocation(m_program, "uShake"), snapshot.SceneShake.X, snapshot.SceneShake.Y);
        if (m_lighting != null)
        {
            var stage = m_lighting.Stage;
            gl.Uniform3(m_sunDir, stage.SunX, stage.SunY, stage.SunZ);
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
            gl.Uniform3(m_sunDir, -0.35f, 0.82f, 0.45f);
            gl.Uniform3(m_sunColor, 1.05f, 0.96f, 0.82f);
            gl.Uniform3(m_ambient, 0.38f, 0.40f, 0.46f);
            gl.Uniform3(m_rimColor, 1f, 1f, 1f);
            gl.Uniform1(m_rimStrength, 0.28f);
            gl.Uniform1(m_pointCount, 0);
        }
        gl.Uniform1(gl.GetUniformLocation(m_program, "uBlob"), 0f);
        gl.Uniform1(gl.GetUniformLocation(m_shadowProgram, "uCameraX"), (float)snapshot.CameraX);
    }

    private GpuMesh Gpu(GltfModel model)
    {
        if (m_gpu.TryGetValue(model.Path, out var mesh))
            return mesh;
        mesh = new GpuMesh(m_device.Gl, model);
        m_gpu[model.Path] = mesh;
        return mesh;
    }

    private static Moves MovesFor(ActorSnapshot actor, Game game)
    {
        if (actor.Kind == ActorKind.Hero)
            return game.Character.Moves;
        foreach (var live in game.Actors)
        {
            if (live.Id == actor.Id)
                return live.Moves;
        }
        return actor.Kind == ActorKind.Heninger ? Moves.Heninger : null;
    }

    public void Dispose()
    {
        if (m_disposed)
            return;
        m_disposed = true;
        try
        {
            m_device.MakeCurrent();
            foreach (var mesh in m_gpu.Values)
                mesh.Dispose();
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
        string Clip, string Previous, float PreviousWeight, float Time, float[] Tint);

    private sealed class GpuMesh : IDisposable
    {
        private readonly GL m_gl;
        private readonly Posed[] m_posed;

        public GpuMesh(GL gl, GltfModel model)
        {
            m_gl = gl;
            m_posed = new Posed[model.Primitives.Count];
            for (var i = 0; i < model.Primitives.Count; i++)
            {
                var primitive = model.Primitives[i];
                var ebo = gl.GenBuffer();
                gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, ebo);
                unsafe
                {
                    fixed (uint* ptr = primitive.Indices)
                        gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(primitive.Indices.Length * sizeof(uint)), ptr, BufferUsageARB.StaticDraw);
                }
                m_posed[i] = new Posed
                {
                    Vbo = gl.GenBuffer(),
                    Ebo = ebo,
                    Positions = new float[primitive.Positions.Length],
                    Normals = new float[primitive.Normals.Length],
                    Vertices = new float[primitive.Positions.Length / 3 * 6]
                };
            }
        }

        public Posed Pose(int index, GltfPrimitive primitive, IReadOnlyList<Matrix4x4> bones)
        {
            var posed = m_posed[index];
            GltfModelCache.Skin(primitive, bones, posed.Positions, posed.Normals);
            var count = primitive.Positions.Length / 3;
            for (var i = 0; i < count; i++)
            {
                posed.Vertices[i * 6] = posed.Positions[i * 3];
                posed.Vertices[i * 6 + 1] = posed.Positions[i * 3 + 1];
                posed.Vertices[i * 6 + 2] = posed.Positions[i * 3 + 2];
                posed.Vertices[i * 6 + 3] = posed.Normals[i * 3];
                posed.Vertices[i * 6 + 4] = posed.Normals[i * 3 + 1];
                posed.Vertices[i * 6 + 5] = posed.Normals[i * 3 + 2];
            }
            return posed;
        }

        public void Dispose()
        {
            foreach (var posed in m_posed)
            {
                m_gl.DeleteBuffer(posed.Vbo);
                m_gl.DeleteBuffer(posed.Ebo);
            }
        }

        internal sealed class Posed
        {
            public uint Vbo, Ebo;
            public float[] Positions, Normals, Vertices;
        }
    }

    private const string VertexSource = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNrm;
        uniform vec3 uActor;
        uniform float uFacing;
        uniform float uYaw;
        uniform float uGround;
        uniform vec2 uCamera;
        uniform vec2 uShake;
        uniform float uBlob;
        out vec3 vNrm;
        out vec3 vWorld;
        void main() {
            if (uBlob > 0.5) {
                float sx = aPos.x + uShake.x;
                float sy = aPos.y + uShake.y;
                gl_Position = vec4(sx / 160.0 - 1.0, 1.0 - sy / 112.0, 0.15, 1.0);
                vNrm = vec3(0.0, 1.0, 0.0);
                vWorld = aPos;
                return;
            }
            float c = cos(uYaw);
            float s = sin(uYaw);
            float rx = aPos.x * c + aPos.z * s;
            float rz = -aPos.x * s + aPos.z * c;
            float wx = uActor.x + rx * uFacing;
            float wz = uActor.y + rz;
            float wy = uActor.z - aPos.y;
            float dz = wz - 4096.0;
            float sx = wx - 4096.0 + uCamera.x + 8.0 + uShake.x;
            float sy = dz - floor(dz / 4.0) + wy - 4096.0 + uCamera.y + uShake.y;
            float depth = wz + 0.15 * max(0.0, uGround - uActor.z);
            float ndcZ = clamp((depth - 3840.0) / 1408.0, 0.0, 1.0) * 2.0 - 1.0;
            gl_Position = vec4(sx / 160.0 - 1.0, 1.0 - sy / 112.0, ndcZ, 1.0);
            vec3 n = vec3(aNrm.x * c + aNrm.z * s, aNrm.y, -aNrm.x * s + aNrm.z * c);
            n.x *= uFacing;
            vNrm = n;
            vWorld = vec3(wx, aPos.y, wz);
        }
        """;

    private const string FragmentSource = """
        in vec3 vNrm;
        in vec3 vWorld;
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
        out vec4 fragColor;
        void main() {
            if (uBlob > 0.5) {
                fragColor = vec4(0.02, 0.02, 0.03, uBlobAlpha);
                return;
            }
            vec3 n = normalize(vNrm);
            vec3 l = normalize(uSunDir);
            float ndotl = max(dot(n, l), 0.0);
            float rim = pow(1.0 - max(n.z, 0.0), 2.2) * uRimStrength;
            vec3 albedo = uBaseColor.rgb * uTint;
            vec3 lit = albedo * (uAmbient + uSunColor * ndotl) + uRimColor * rim;
            vec3 fragArcade = vec3(vWorld.x, uActor.z - vWorld.y, vWorld.z);
            for (int i = 0; i < 8; i++) {
                if (i >= uPointCount) break;
                vec3 delta = fragArcade - uPointPos[i];
                float dist = length(delta);
                float radius = max(uPointRadius[i], 1.0);
                if (dist >= radius) continue;
                float atten = 1.0 - dist / radius;
                atten *= atten * uPointIntensity[i];
                vec3 L = dist > 0.0001 ? -delta / dist : vec3(0.0, -1.0, 0.0);
                float ndot = max(dot(n, vec3(L.x, -L.y, L.z)), 0.18);
                lit += albedo * uPointColor[i] * (atten * ndot);
            }
            if (uFlash > 0.5) lit = mix(lit, vec3(1.0), 0.65);
            fragColor = vec4(lit, 1.0);
        }
        """;

    private const string ShadowVertex = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNrm;
        uniform vec3 uActor;
        uniform float uFacing;
        uniform float uYaw;
        uniform float uCameraX;
        void main() {
            float c = cos(uYaw);
            float s = sin(uYaw);
            float rx = aPos.x * c + aPos.z * s;
            float rz = -aPos.x * s + aPos.z * c;
            float wx = uActor.x + rx * uFacing;
            float wz = uActor.y + rz;
            float sx = wx - 4096.0 + uCameraX;
            float sy = aPos.y;
            gl_Position = vec4(sx / 180.0, (wz - 4096.0) / 80.0, 1.0 - sy / 60.0, 1.0);
        }
        """;

    private const string ShadowFragment = """
        out vec4 fragColor;
        void main() { fragColor = vec4(1.0); }
        """;
}
