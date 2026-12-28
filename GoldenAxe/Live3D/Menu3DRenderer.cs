using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;

namespace GoldenAxe;

/// <summary>Live 3D title emblem: Cook-Torrance PBR, sky reflections, ACES, and a scripted entrance.</summary>
internal sealed class Menu3DRenderer : IDisposable
{
    internal const string EmblemPath = "ui/golden_axe_emblem_3d.glb";
    private readonly GlDevice m_device;
    private readonly GltfModelCache m_models;
    private readonly Live3DTextures m_textures;
    private readonly Dictionary<GltfPrimitive, GpuMesh> m_meshes = new();
    private readonly int[] m_readback;
    private readonly uint m_program;
    private GltfModel m_emblem;
    private bool m_disposed;

    public Menu3DRenderer(GlDevice device, GltfModelCache models)
    {
        m_device = device;
        m_models = models;
        device.MakeCurrent();
        m_textures = new Live3DTextures(device);
        m_readback = new int[GlDevice.Width * GlDevice.Height];
        m_program = device.Compile(device.Header() + VertexSource, device.Header() + FragmentSource);
        m_emblem = models.TryLoad(EmblemPath);
        if (m_emblem != null)
        {
            foreach (var primitive in m_emblem.Primitives)
            {
                Mesh(device.Gl, primitive);
                m_textures.Warm(primitive);
            }
        }
    }

    public bool Available => m_emblem != null && m_emblem.Primitives.Count > 0;
    public int[] Readback => m_readback;
    public int OpaquePixels { get; private set; }

    public bool TryRender(int titleTick, double brightness)
    {
        if (!Available)
            return false;
        try
        {
            Render(titleTick, brightness);
            OpaquePixels = CountOpaque(m_readback);
            return OpaquePixels > 200;
        }
        catch
        {
            OpaquePixels = 0;
            return false;
        }
    }

    private unsafe void Render(int titleTick, double brightness)
    {
        m_device.MakeCurrent();
        var gl = m_device.Gl;
        gl.Disable(EnableCap.ScissorTest);
        gl.Disable(EnableCap.StencilTest);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, m_device.DrawFramebuffer);
        gl.Viewport(0, 0, GlDevice.Width, GlDevice.Height);
        gl.ColorMask(true, true, true, true);
        gl.ClearColor(0, 0, 0, 0);
        gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        gl.Enable(EnableCap.DepthTest);
        gl.DepthFunc(DepthFunction.Lequal);
        gl.DepthMask(true);
        gl.Disable(EnableCap.Blend);
        gl.Disable(EnableCap.CullFace);
        if (!m_device.IsGles && m_device.SampleCount > 1)
            gl.Enable(EnableCap.Multisample);

        var pose = Pose(titleTick);
        var view = Matrix4x4.CreateLookAt(new Vector3(0.08f, 0.12f, 8.2f), new Vector3(0, 0.02f, 0), Vector3.UnitY);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 5.6f, GlDevice.Width / (float)GlDevice.Height, 0.1f, 40f);
        var model = Matrix4x4.CreateScale(pose.Scale) *
                    Matrix4x4.CreateFromYawPitchRoll(pose.Yaw, pose.Pitch, pose.Roll) *
                    Matrix4x4.CreateTranslation(0, pose.Lift, pose.Depth);
        var mvp = model * view * proj;
        Matrix4x4.Invert(model, out var invModel);
        var normalMatrix = Matrix4x4.Transpose(invModel);

        gl.UseProgram(m_program);
        gl.UniformMatrix4(gl.GetUniformLocation(m_program, "uMvp"), 1, false, (float*)&mvp);
        gl.UniformMatrix4(gl.GetUniformLocation(m_program, "uModel"), 1, false, (float*)&model);
        gl.UniformMatrix4(gl.GetUniformLocation(m_program, "uNormal"), 1, false, (float*)&normalMatrix);
        gl.Uniform3(gl.GetUniformLocation(m_program, "uEye"), 0.08f, 0.12f, 8.2f);
        gl.Uniform3(gl.GetUniformLocation(m_program, "uKeyDir"), 0.38f, 0.82f, 0.42f);
        gl.Uniform3(gl.GetUniformLocation(m_program, "uKeyColor"), 1.55f, 1.28f, 0.78f);
        gl.Uniform3(gl.GetUniformLocation(m_program, "uRimDir"), -0.55f, 0.18f, -0.72f);
        gl.Uniform3(gl.GetUniformLocation(m_program, "uRimColor"), 0.28f, 0.48f, 0.95f);
        gl.Uniform1(gl.GetUniformLocation(m_program, "uSweep"), pose.Sweep);
        gl.Uniform1(gl.GetUniformLocation(m_program, "uBrightness"), (float)Math.Clamp(brightness, 0, 1));

        foreach (var primitive in m_emblem.Primitives)
        {
            var mesh = Mesh(gl, primitive);
            gl.Uniform4(gl.GetUniformLocation(m_program, "uBaseColor"), primitive.BaseColor.X, primitive.BaseColor.Y, primitive.BaseColor.Z, primitive.BaseColor.W);
            gl.Uniform1(gl.GetUniformLocation(m_program, "uMetallicFactor"), primitive.MetallicFactor);
            gl.Uniform1(gl.GetUniformLocation(m_program, "uRoughnessFactor"), primitive.RoughnessFactor);
            gl.Uniform1(gl.GetUniformLocation(m_program, "uNormalScale"), primitive.NormalScale);
            gl.ActiveTexture(TextureUnit.Texture0);
            gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(primitive.BaseColorTexture ?? GltfTexture.White, true));
            gl.Uniform1(gl.GetUniformLocation(m_program, "uAlbedo"), 0);
            gl.ActiveTexture(TextureUnit.Texture1);
            gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(primitive.NormalTexture ?? GltfTexture.FlatNormal, false));
            gl.Uniform1(gl.GetUniformLocation(m_program, "uNormalMap"), 1);
            gl.ActiveTexture(TextureUnit.Texture2);
            gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(primitive.MetallicRoughnessTexture ?? GltfTexture.DefaultMetalRough, false));
            gl.Uniform1(gl.GetUniformLocation(m_program, "uMetalRough"), 2);
            gl.BindVertexArray(mesh.Vao);
            gl.DrawElements(PrimitiveType.Triangles, (uint)mesh.IndexCount, DrawElementsType.UnsignedInt, null);
        }

        m_device.ReadBgra(m_readback);
    }

    internal static (float Scale, float Yaw, float Pitch, float Roll, float Lift, float Depth, float Sweep) Pose(int titleTick)
    {
        var t = Math.Clamp(titleTick / 90f, 0f, 1f);
        var ease = 1f - MathF.Pow(1f - t, 3f);
        var settled = titleTick >= 90;
        var idle = settled ? titleTick - 90 : 0;
        var yaw = settled
            ? 0.10f * MathF.Sin(idle * 0.035f)
            : MathHelper.Lerp(MathF.PI * 1.15f, 0f, ease);
        var pitch = settled
            ? 0.08f + 0.03f * MathF.Sin(idle * 0.028f)
            : MathHelper.Lerp(0.55f, 0.08f, ease);
        var roll = settled ? 0.02f * MathF.Sin(idle * 0.02f) : MathHelper.Lerp(-0.35f, 0f, ease);
        var scale = settled ? 0.78f : MathHelper.Lerp(0.18f, 0.78f, ease);
        var lift = settled ? -0.18f + 0.04f * MathF.Sin(idle * 0.045f) : MathHelper.Lerp(-0.55f, -0.18f, ease);
        var depth = settled ? 0f : MathHelper.Lerp(-7.5f, 0f, ease);
        var sweep = ((titleTick * 7) % 420) - 40;
        return (scale, yaw, pitch, roll, lift, depth, sweep);
    }

    private static int CountOpaque(int[] pixels)
    {
        var count = 0;
        foreach (var pixel in pixels)
        {
            if (((pixel >> 24) & 255) >= 16)
                count++;
        }
        return count;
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
        m_device.MakeCurrent();
        var gl = m_device.Gl;
        foreach (var mesh in m_meshes.Values)
        {
            gl.DeleteVertexArray(mesh.Vao);
            gl.DeleteBuffer(mesh.Vbo);
            gl.DeleteBuffer(mesh.Ebo);
        }
        m_meshes.Clear();
        gl.DeleteProgram(m_program);
        m_textures.Dispose();
    }

    private readonly record struct GpuMesh(uint Vao, uint Vbo, uint Ebo, int IndexCount);

    private static class MathHelper
    {
        public static float Lerp(float a, float b, float t) => a + (b - a) * t;
    }

    private const string VertexSource = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNrm;
        layout(location = 2) in vec2 aUv;
        uniform mat4 uMvp;
        uniform mat4 uModel;
        uniform mat4 uNormal;
        out vec3 vNrm;
        out vec3 vWorld;
        out vec2 vUv;
        void main() {
            vec4 world = uModel * vec4(aPos, 1.0);
            vWorld = world.xyz;
            vNrm = mat3(uNormal) * aNrm;
            vUv = aUv;
            gl_Position = uMvp * vec4(aPos, 1.0);
        }
        """;

    private const string FragmentSource = """
        in vec3 vNrm;
        in vec3 vWorld;
        in vec2 vUv;
        uniform vec4 uBaseColor;
        uniform float uMetallicFactor;
        uniform float uRoughnessFactor;
        uniform float uNormalScale;
        uniform sampler2D uAlbedo;
        uniform sampler2D uNormalMap;
        uniform sampler2D uMetalRough;
        uniform vec3 uEye;
        uniform vec3 uKeyDir;
        uniform vec3 uKeyColor;
        uniform vec3 uRimDir;
        uniform vec3 uRimColor;
        uniform float uSweep;
        uniform float uBrightness;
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
            return SafeNormalize(TBN * n, N);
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

        vec3 SampleEnv(vec3 R) {
            vec3 sky = vec3(0.18, 0.28, 0.52);
            vec3 horizon = vec3(0.42, 0.38, 0.34);
            vec3 ground = vec3(0.10, 0.08, 0.07);
            float up = clamp(R.y, -1.0, 1.0);
            if (up >= 0.0) return mix(horizon, sky, up);
            return mix(horizon, ground, -up);
        }

        vec3 Aces(vec3 x) {
            return clamp((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14), 0.0, 1.0);
        }

        void main() {
            vec3 n = SafeNormalize(vNrm, vec3(0.0, 1.0, 0.0));
            vec3 albedo = texture(uAlbedo, vUv).rgb * uBaseColor.rgb;
            n = PerturbNormal(n, vWorld, vUv, texture(uNormalMap, vUv).rgb, max(uNormalScale, 0.0));
            vec3 mr = texture(uMetalRough, vUv).rgb;
            float roughness = clamp(mr.g * uRoughnessFactor, 0.045, 1.0);
            float metallic = clamp(mr.b * uMetallicFactor, 0.0, 1.0);
            vec3 view = SafeNormalize(uEye - vWorld, vec3(0.0, 0.0, 1.0));
            vec3 key = SafeNormalize(uKeyDir, vec3(0.0, 1.0, 0.0));
            vec3 rim = SafeNormalize(uRimDir, vec3(0.0, 0.0, -1.0));
            float ndotl = max(dot(n, key), 0.0);
            float ndotv = max(dot(n, view), 0.001);
            vec3 h = SafeNormalize(key + view, n);
            float D = DistributionGGX(max(dot(n, h), 0.0), roughness);
            float G = GeometrySchlickGGX(ndotv, roughness) * GeometrySchlickGGX(ndotl, roughness);
            vec3 f0 = mix(vec3(0.04), albedo, metallic);
            vec3 F = FresnelSchlick(max(dot(view, h), 0.0), f0);
            vec3 spec = (D * G * F) / max(4.0 * ndotv * ndotl, 0.001);
            vec3 kd = (1.0 - F) * (1.0 - metallic);
            vec3 irradiance = mix(vec3(0.10, 0.08, 0.06), vec3(0.22, 0.28, 0.42), n.y * 0.5 + 0.5);
            vec3 R = reflect(-view, n);
            vec3 ibl = SampleEnv(R) * FresnelSchlick(ndotv, f0) * mix(1.0, 0.25, roughness);
            vec3 lit = albedo * irradiance * (1.0 - metallic) + ibl;
            lit += (kd * albedo / 3.14159265 + spec) * uKeyColor * ndotl;
            float rimN = pow(max(1.0 - ndotv, 0.0), 2.6) * max(dot(n, rim), 0.0);
            lit += uRimColor * rimN * 0.85;
            float sweep = 1.0 - smoothstep(0.0, 28.0, abs((vWorld.x * 70.0 + vWorld.y * 22.0) - uSweep));
            lit += vec3(1.0, 0.92, 0.62) * sweep * (0.35 + 0.65 * metallic);
            lit *= max(uBrightness, 0.0);
            lit = Aces(max(lit, vec3(0.0)));
            lit = pow(max(lit, vec3(0.0)), vec3(1.0 / 2.2));
            fragColor = vec4(clamp(lit, 0.0, 1.0), 1.0);
        }
        """;
}
