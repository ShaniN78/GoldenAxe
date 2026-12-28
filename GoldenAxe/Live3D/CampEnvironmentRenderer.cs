using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;

namespace GoldenAxe;

/// <summary>Uploads the night-camp kit and draws the opaque clearing, framing props and starry sky.</summary>
internal sealed class CampEnvironmentRenderer : IDisposable
{
    private readonly GlDevice m_device;
    private readonly GltfModelCache m_models;
    private readonly Live3DTextures m_textures;
    private readonly Dictionary<GltfPrimitive, GpuMesh> m_meshes = new();
    private readonly CampInstance[] m_visible = new CampInstance[CampEnvironment3D.MaxInstances];
    private readonly uint m_program;
    private readonly uint m_skyProgram;
    private readonly uint m_skyVao;
    private readonly int[] m_pointPos = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointColor = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointRadius = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointIntensity = new int[LightingRig.MaxPointLights];
    private readonly EnvLocs m_locs;
    private readonly int m_skyAmbient;
    private int m_visibleCount;
    private float m_floorY = Stage1Environment3D.FloorY;
    private bool m_loaded;
    private bool m_disposed;

    public CampEnvironmentRenderer(GlDevice device, GltfModelCache models, Live3DTextures textures)
    {
        m_device = device;
        m_models = models;
        m_textures = textures;
        device.MakeCurrent();
        var gl = device.Gl;
        m_program = device.Compile(device.Header() + Stage1EnvironmentRenderer.VertexSource,
            device.Header() + Stage1EnvironmentRenderer.FragmentSource);
        m_skyProgram = device.Compile(device.Header() + SkyVertex, device.Header() + SkyFragment);
        m_skyVao = gl.GenVertexArray();
        m_locs = EnvLocs.Capture(gl, m_program);
        m_skyAmbient = gl.GetUniformLocation(m_skyProgram, "uAmbient");
        for (var i = 0; i < LightingRig.MaxPointLights; i++)
        {
            m_pointPos[i] = gl.GetUniformLocation(m_program, "uPointPos[" + i + "]");
            m_pointColor[i] = gl.GetUniformLocation(m_program, "uPointColor[" + i + "]");
            m_pointRadius[i] = gl.GetUniformLocation(m_program, "uPointRadius[" + i + "]");
            m_pointIntensity[i] = gl.GetUniformLocation(m_program, "uPointIntensity[" + i + "]");
        }
    }

    public bool Loaded => m_loaded;

    public float FloorY => m_floorY;

    public void WarmModel(GltfModel model)
    {
        foreach (var primitive in model.Primitives)
        {
            Mesh(m_device.Gl, primitive);
            m_textures.Warm(primitive);
        }
    }

    public bool BeginWorld(SceneSnapshot snapshot, Game game)
    {
        if (!m_loaded)
        {
            if (m_models.TryLoad(CampEnvironment3D.GroundModel) == null ||
                m_models.TryLoad(CampEnvironment3D.BedrollModel) == null ||
                m_models.TryLoad(CampEnvironment3D.FallenLogModel) == null)
                return false;
            m_loaded = true;
        }
        m_floorY = game != null ? CampEnvironment3D.FloorY(game)
            : snapshot?.Campfires.Count > 0 ? (float)snapshot.Campfires[0].Ground
            : Stage1Environment3D.FloorY;
        m_visibleCount = game != null
            ? CampEnvironment3D.CollectVisible(game, m_visible)
            : 0;
        return m_visibleCount > 0;
    }

    public void DrawSky(SceneSnapshot snapshot, LightingRig lighting)
    {
        var gl = m_device.Gl;
        var mood = lighting?.Stage ?? CampEnvironment3D.NightMood;
        gl.UseProgram(m_skyProgram);
        gl.Uniform3(m_skyAmbient, mood.AmbientR, mood.AmbientG, mood.AmbientB);
        gl.Disable(EnableCap.DepthTest);
        gl.DepthMask(false);
        gl.BindVertexArray(m_skyVao);
        gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        gl.DepthMask(true);
        gl.Enable(EnableCap.DepthTest);
    }

    public void Draw(SceneSnapshot snapshot, LightingRig lighting, bool foreground)
    {
        var gl = m_device.Gl;
        gl.UseProgram(m_program);
        if (!foreground)
            SetUniforms(gl, snapshot, lighting);
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Uniform1(m_locs.CliffBias, 0f);
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform1(m_locs.FloorY, m_floorY);
        gl.Uniform1(m_locs.CampFlatten, 1f);
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);

        for (var i = 0; i < m_visibleCount; i++)
        {
            var front = m_visible[i].Kind != CampPropKind.Ground && IsForeground(m_visible[i], snapshot);
            if (front != foreground)
                continue;
            DrawInstance(gl, m_visible[i]);
        }
    }

    private static bool IsForeground(in CampInstance instance, SceneSnapshot snapshot)
    {
        var lane = snapshot?.Campfires.Count > 0 ? snapshot.Campfires[0].Z : 4240.0;
        return instance.Z >= lane + 36.0;
    }

    private void DrawInstance(GL gl, in CampInstance instance)
    {
        var model = m_models.TryLoad(CampEnvironment3D.ModelPath(instance.Kind));
        if (model == null)
            return;
        gl.Uniform1(m_locs.Yaw, instance.Yaw);
        gl.Uniform1(m_locs.Backdrop, instance.Kind == CampPropKind.Ground ? 1f : 0f);
        gl.Uniform3(m_locs.Instance, instance.X, instance.Z, instance.Y);
        gl.Uniform1(m_locs.Scale, CampEnvironment3D.ArcadeUnitsPerMeter * instance.Scale);
        gl.Uniform1(m_locs.ScaleZ, 1f);
        foreach (var primitive in model.Primitives)
        {
            if (primitive.AlphaBlend || primitive.Indices.Length < 3)
                continue;
            BindMaterial(gl, primitive);
            if (instance.Kind == CampPropKind.Ground)
                gl.Uniform4(m_locs.BaseColor, 0.52f, 0.50f, 0.58f, 1f);
            var mesh = Mesh(gl, primitive);
            gl.BindVertexArray(mesh.Vao);
            unsafe
            {
                gl.DrawElements(PrimitiveType.Triangles, (uint)mesh.IndexCount, DrawElementsType.UnsignedInt, null);
            }
        }
        gl.Uniform4(m_locs.BaseColor, 1f, 1f, 1f, 1f);
        gl.Uniform1(m_locs.Yaw, 0f);
    }

    private void BindMaterial(GL gl, GltfPrimitive primitive)
    {
        gl.Uniform4(m_locs.BaseColor, primitive.BaseColor.X, primitive.BaseColor.Y, primitive.BaseColor.Z, primitive.BaseColor.W);
        gl.Uniform1(m_locs.HasTexture, primitive.BaseColorTexture != null ? 1f : 0f);
        gl.Uniform1(m_locs.NormalScale, primitive.NormalScale);
        gl.Uniform1(m_locs.MetallicFactor, primitive.MetallicFactor);
        gl.Uniform1(m_locs.RoughnessFactor, primitive.RoughnessFactor);
        gl.Uniform3(m_locs.EmissiveFactor, primitive.EmissiveFactor.X, primitive.EmissiveFactor.Y, primitive.EmissiveFactor.Z);
        gl.Uniform1(m_locs.EmissiveStrength, primitive.EmissiveStrength);
        gl.Uniform1(m_locs.HasEmissive, primitive.EmissiveTexture != null || primitive.EmissiveFactor.LengthSquared() > 0f ? 1f : 0f);
        gl.Uniform1(m_locs.AlphaBlend, primitive.AlphaBlend ? 1f : 0f);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(primitive.BaseColorTexture ?? GltfTexture.White, true));
        gl.Uniform1(m_locs.Albedo, 0);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(primitive.NormalTexture ?? GltfTexture.FlatNormal, false));
        gl.Uniform1(m_locs.NormalMap, 1);
        gl.ActiveTexture(TextureUnit.Texture2);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(primitive.MetallicRoughnessTexture ?? GltfTexture.DefaultMetalRough, false));
        gl.Uniform1(m_locs.MetalRough, 2);
        gl.ActiveTexture(TextureUnit.Texture3);
        gl.BindTexture(TextureTarget.Texture2D, m_device.ShadowTexture);
        gl.Uniform1(m_locs.ShadowMap, 3);
        gl.ActiveTexture(TextureUnit.Texture4);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(primitive.EmissiveTexture ?? GltfTexture.Black, true));
        gl.Uniform1(m_locs.EmissiveMap, 4);
        gl.Uniform1(m_locs.HasEmissiveMap, primitive.EmissiveTexture != null ? 1f : 0f);
    }

    private void SetUniforms(GL gl, SceneSnapshot snapshot, LightingRig lighting)
    {
        gl.Uniform1(m_locs.WorldAlpha, 0f);
        gl.Uniform1(m_locs.HasShadow, m_device.ShadowFramebuffer != 0 && m_device.Quality != Live3DQuality.Low ? 1f : 0f);
        gl.Uniform1(m_locs.Time, (snapshot.TickCount % 36000) / 60f);
        gl.Uniform1(m_locs.FloorY, m_floorY);
        gl.Uniform1(m_locs.CampFlatten, 1f);
        Live3DRenderer.SetShadowTransform(gl, m_locs.WorldToShadow, snapshot, lighting);
        gl.Uniform2(m_locs.Camera, (float)snapshot.CameraX, (float)snapshot.CameraY);
        gl.Uniform2(m_locs.Shake, snapshot.SceneShake.X, snapshot.SceneShake.Y);
        var stage = lighting?.Stage ?? CampEnvironment3D.NightMood;
        gl.Uniform3(m_locs.SunDir, stage.SunX, stage.SunY, -stage.SunZ);
        gl.Uniform3(m_locs.SunColor, stage.SunR, stage.SunG, stage.SunB);
        gl.Uniform3(m_locs.Ambient, stage.AmbientR, stage.AmbientG, stage.AmbientB);
        gl.Uniform3(m_locs.RimColor, stage.RimR, stage.RimG, stage.RimB);
        gl.Uniform1(m_locs.RimStrength, stage.RimStrength);
        if (lighting != null)
        {
            gl.Uniform1(m_locs.PointCount, lighting.PointCount);
            for (var i = 0; i < lighting.PointCount; i++)
            {
                var light = lighting[i];
                gl.Uniform3(m_pointPos[i], light.X, light.Y, light.Z);
                gl.Uniform3(m_pointColor[i], light.R, light.G, light.B);
                gl.Uniform1(m_pointRadius[i], light.Radius);
                gl.Uniform1(m_pointIntensity[i], light.Intensity);
            }
        }
        else
            gl.Uniform1(m_locs.PointCount, 0);
    }

    private GpuMesh Mesh(GL gl, GltfPrimitive primitive)
    {
        if (m_meshes.TryGetValue(primitive, out var cached))
            return cached;
        var count = primitive.Positions.Length / 3;
        var packed = new float[count * 8];
        for (var i = 0; i < count; i++)
        {
            packed[i * 8] = primitive.Positions[i * 3];
            packed[i * 8 + 1] = primitive.Positions[i * 3 + 1];
            packed[i * 8 + 2] = primitive.Positions[i * 3 + 2];
            packed[i * 8 + 3] = primitive.Normals[i * 3];
            packed[i * 8 + 4] = primitive.Normals[i * 3 + 1];
            packed[i * 8 + 5] = primitive.Normals[i * 3 + 2];
            packed[i * 8 + 6] = primitive.Uvs != null && primitive.Uvs.Length > i * 2 + 1 ? primitive.Uvs[i * 2] : 0;
            packed[i * 8 + 7] = primitive.Uvs != null && primitive.Uvs.Length > i * 2 + 1 ? primitive.Uvs[i * 2 + 1] : 0;
        }
        var vao = gl.GenVertexArray();
        var vbo = gl.GenBuffer();
        var ebo = gl.GenBuffer();
        gl.BindVertexArray(vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
        unsafe
        {
            fixed (float* ptr = packed)
                gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(packed.Length * sizeof(float)), ptr, BufferUsageARB.StaticDraw);
            gl.EnableVertexAttribArray(0);
            gl.EnableVertexAttribArray(1);
            gl.EnableVertexAttribArray(2);
            gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)0);
            gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)(3 * sizeof(float)));
            gl.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)(6 * sizeof(float)));
        }
        gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, ebo);
        unsafe
        {
            fixed (uint* ptr = primitive.Indices)
                gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(primitive.Indices.Length * sizeof(uint)), ptr, BufferUsageARB.StaticDraw);
        }
        var mesh = new GpuMesh(vao, vbo, ebo, primitive.Indices.Length);
        m_meshes[primitive] = mesh;
        return mesh;
    }

    public void Dispose()
    {
        if (m_disposed)
            return;
        m_disposed = true;
        try
        {
            m_device.MakeCurrent();
            foreach (var mesh in m_meshes.Values)
            {
                m_device.Gl.DeleteBuffer(mesh.Vbo);
                m_device.Gl.DeleteBuffer(mesh.Ebo);
                m_device.Gl.DeleteVertexArray(mesh.Vao);
            }
            m_device.Gl.DeleteProgram(m_program);
            m_device.Gl.DeleteProgram(m_skyProgram);
            m_device.Gl.DeleteVertexArray(m_skyVao);
        }
        catch
        {
            // ignored
        }
    }

    private readonly record struct GpuMesh(uint Vao, uint Vbo, uint Ebo, int IndexCount);

    private readonly struct EnvLocs
    {
        public readonly int WorldAlpha, Time, WorldToShadow, Backdrop;
        public readonly int Instance, Scale, ScaleZ, Camera, Shake, Cliff, CliffBias, Yaw, ClipEnable, FloorY, CampFlatten;
        public readonly int BaseColor, HasTexture, NormalScale, MetallicFactor, RoughnessFactor;
        public readonly int EmissiveFactor, EmissiveStrength, HasEmissive, HasEmissiveMap, AlphaBlend;
        public readonly int Albedo, NormalMap, MetalRough, ShadowMap, HasShadow, EmissiveMap;
        public readonly int SunDir, SunColor, Ambient, RimColor, RimStrength, PointCount;

        private EnvLocs(GL gl, uint program)
        {
            WorldAlpha = gl.GetUniformLocation(program, "uWorldAlpha");
            Backdrop = gl.GetUniformLocation(program, "uBackdrop");
            Time = gl.GetUniformLocation(program, "uTime");
            WorldToShadow = gl.GetUniformLocation(program, "uWorldToShadow");
            Instance = gl.GetUniformLocation(program, "uInstance");
            Scale = gl.GetUniformLocation(program, "uScale");
            ScaleZ = gl.GetUniformLocation(program, "uScaleZ");
            Camera = gl.GetUniformLocation(program, "uCamera");
            Shake = gl.GetUniformLocation(program, "uShake");
            Cliff = gl.GetUniformLocation(program, "uCliff");
            CliffBias = gl.GetUniformLocation(program, "uCliffBias");
            Yaw = gl.GetUniformLocation(program, "uYaw");
            ClipEnable = gl.GetUniformLocation(program, "uClipEnable");
            FloorY = gl.GetUniformLocation(program, "uFloorY");
            CampFlatten = gl.GetUniformLocation(program, "uCampFlatten");
            BaseColor = gl.GetUniformLocation(program, "uBaseColor");
            HasTexture = gl.GetUniformLocation(program, "uHasTexture");
            NormalScale = gl.GetUniformLocation(program, "uNormalScale");
            MetallicFactor = gl.GetUniformLocation(program, "uMetallicFactor");
            RoughnessFactor = gl.GetUniformLocation(program, "uRoughnessFactor");
            EmissiveFactor = gl.GetUniformLocation(program, "uEmissiveFactor");
            EmissiveStrength = gl.GetUniformLocation(program, "uEmissiveStrength");
            HasEmissive = gl.GetUniformLocation(program, "uHasEmissive");
            HasEmissiveMap = gl.GetUniformLocation(program, "uHasEmissiveMap");
            AlphaBlend = gl.GetUniformLocation(program, "uAlphaBlend");
            Albedo = gl.GetUniformLocation(program, "uAlbedo");
            NormalMap = gl.GetUniformLocation(program, "uNormalMap");
            MetalRough = gl.GetUniformLocation(program, "uMetalRough");
            ShadowMap = gl.GetUniformLocation(program, "uShadowMap");
            HasShadow = gl.GetUniformLocation(program, "uHasShadow");
            EmissiveMap = gl.GetUniformLocation(program, "uEmissiveMap");
            SunDir = gl.GetUniformLocation(program, "uSunDir");
            SunColor = gl.GetUniformLocation(program, "uSunColor");
            Ambient = gl.GetUniformLocation(program, "uAmbient");
            RimColor = gl.GetUniformLocation(program, "uRimColor");
            RimStrength = gl.GetUniformLocation(program, "uRimStrength");
            PointCount = gl.GetUniformLocation(program, "uPointCount");
        }

        public static EnvLocs Capture(GL gl, uint program) => new(gl, program);
    }

    private const string SkyVertex = """
        out vec2 vUv;
        void main() {
            vec2 p = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
            vUv = p;
            gl_Position = vec4(p * 2.0 - 1.0, 0.999, 1.0);
        }
        """;

    private const string SkyFragment = """
        in vec2 vUv;
        uniform vec3 uAmbient;
        out vec4 fragColor;
        float Hash(vec2 p) {
            return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
        }
        void main() {
            float y = clamp(vUv.y, 0.0, 1.0);
            vec3 zenith = vec3(0.015, 0.03, 0.08);
            vec3 horizon = vec3(0.07, 0.10, 0.20);
            vec3 sky = mix(horizon, zenith, smoothstep(0.42, 1.02, y));
            vec2 starCell = floor(vUv * vec2(220.0, 140.0));
            float star = step(0.992, Hash(starCell)) * smoothstep(0.48, 0.78, y);
            sky += vec3(0.75, 0.82, 1.0) * star * (0.35 + 0.65 * Hash(starCell + 3.1));
            float ridge = 0.50 + 0.045 * sin(vUv.x * 9.0) + 0.022 * sin(vUv.x * 23.0 + 1.4)
                              + 0.010 * sin(vUv.x * 61.0);
            float hills = 0.455 + 0.030 * sin(vUv.x * 13.0 + 0.6) + 0.016 * sin(vUv.x * 37.0);
            vec3 rock = vec3(0.035, 0.045, 0.07);
            sky = mix(mix(rock, horizon, 0.35), sky, smoothstep(ridge - 0.004, ridge + 0.004, y));
            sky = mix(rock, sky, smoothstep(hills - 0.004, hills + 0.004, y));
            float moon = max(0.0, 1.0 - length((vUv - vec2(0.78, 0.86)) * vec2(7.2, 9.4)));
            sky += vec3(0.72, 0.80, 1.0) * moon * moon * 0.55;
            sky *= 0.78 + 0.40 * length(uAmbient);
            fragColor = vec4(sky, 0.0);
        }
        """;
}
