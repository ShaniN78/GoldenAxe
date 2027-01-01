using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;

namespace GoldenAxe;

/// <summary>Draws the psychedelic stealth bomber GLB, ground shadow, bombs, contrails and exhaust.</summary>
internal sealed class Airstrike3DRenderer : IDisposable
{
    private readonly GlDevice m_device;
    private readonly GltfModelCache m_models;
    private readonly Live3DTextures m_textures;
    private readonly Dictionary<GltfPrimitive, GpuMesh> m_meshes = [];
    private readonly uint m_program;
    private readonly GpuMesh m_bomb;
    private readonly GpuMesh m_quad;
    private readonly GpuMesh m_billboard;
    private readonly GpuMesh m_shadow;
    private readonly Locs m_locs;
    private bool m_disposed;
    internal bool Drew { get; private set; }

    public Airstrike3DRenderer(GlDevice device, GltfModelCache models, Live3DTextures textures)
    {
        m_device = device;
        m_models = models;
        m_textures = textures;
        device.MakeCurrent();
        var gl = device.Gl;
        m_program = device.Compile(device.Header() + VertexSource, device.Header() + FragmentSource);
        m_locs = Locs.Capture(gl, m_program);
        m_bomb = Upload(gl, BuildBomb());
        m_quad = Upload(gl, BuildQuad());
        m_billboard = Upload(gl, BuildBillboard());
        m_shadow = Upload(gl, BuildShadow());
    }

    public void Warm()
    {
        var model = m_models.TryLoad(Airstrike.ModelPath);
        if (model == null)
            return;
        foreach (var primitive in model.Primitives)
        {
            Mesh(m_device.Gl, primitive);
            m_textures.Warm(primitive);
        }
    }

    public bool CanDraw => m_models.TryLoad(Airstrike.ModelPath) != null;

    public void DrawShadow(SceneSnapshot snapshot, Game game, float floorY)
    {
        Drew = false;
        if (game?.Airstrike is not { Active: true } strike)
            return;
        Begin(snapshot, floorY);
        var gl = m_device.Gl;
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        gl.DepthMask(false);
        gl.Uniform1(m_locs.UseTexture, 0f);
        gl.Uniform4(m_locs.Tint, 0.02f, 0.02f, 0.04f, 0.62f);
        gl.Uniform1(m_locs.Emissive, 0f);
        gl.Uniform1(m_locs.Yaw, MathF.PI * 0.5f);
        SetPose(strike.ShadowX, strike.ShadowZ, strike.ShadowY - 0.4, strike.Bank * 0.35, ShadowScale());
        gl.BindVertexArray(m_shadow.Vao);
        unsafe { gl.DrawElements(PrimitiveType.Triangles, (uint)m_shadow.IndexCount, DrawElementsType.UnsignedInt, null); }
        gl.DepthMask(true);
        gl.Disable(EnableCap.Blend);
    }

    public void DrawCraft(SceneSnapshot snapshot, Game game, LightingRig lighting, float floorY)
    {
        if (game?.Airstrike is not { Active: true } strike)
            return;
        var model = m_models.TryLoad(Airstrike.ModelPath);
        if (model == null)
            return;
        Begin(snapshot, floorY);
        ApplyLights(lighting);
        var gl = m_device.Gl;
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);

        DrawContrails(strike);
        DrawExhaust(strike);

        gl.Uniform1(m_locs.UseTexture, 1f);
        gl.Uniform4(m_locs.Tint, 1f, 1f, 1f, 1f);
        gl.Uniform1(m_locs.Emissive, 0.08f);
        gl.Uniform1(m_locs.Yaw, MathF.PI * 0.5f);
        SetPose(strike.X, strike.Z, strike.Y, strike.Bank, CraftScale());
        foreach (var primitive in model.Primitives)
        {
            if (primitive.Indices.Length < 3)
                continue;
            BindAlbedo(primitive);
            var mesh = Mesh(gl, primitive);
            gl.BindVertexArray(mesh.Vao);
            unsafe { gl.DrawElements(PrimitiveType.Triangles, (uint)mesh.IndexCount, DrawElementsType.UnsignedInt, null); }
        }

        gl.Uniform1(m_locs.Yaw, 0f);
        DrawBombs(strike);
        DrawBlasts(strike);
        Drew = true;
    }

    private void DrawBombs(Airstrike strike)
    {
        var gl = m_device.Gl;
        gl.Uniform1(m_locs.UseTexture, 0f);
        gl.Uniform1(m_locs.Emissive, 0.15f);
        foreach (var bomb in strike.Bombs)
        {
            if (!bomb.Falling)
                continue;
            gl.Uniform1(m_locs.Emissive, 0.12f);
            gl.Uniform4(m_locs.Tint, 0.22f, 0.18f, 0.12f, 1f);
            SetPose(bomb.X, bomb.Z, bomb.Y, 0, 16f + strike.Level * 1.8f);
            gl.BindVertexArray(m_bomb.Vao);
            unsafe { gl.DrawElements(PrimitiveType.Triangles, (uint)m_bomb.IndexCount, DrawElementsType.UnsignedInt, null); }
            gl.Uniform1(m_locs.Emissive, 0.85f);
            gl.Uniform4(m_locs.Tint, 1f, 0.55f, 0.12f, 1f);
            SetPose(bomb.X, bomb.Z, bomb.Y + 7, 0, 5.5f + strike.Level);
            unsafe { gl.DrawElements(PrimitiveType.Triangles, (uint)m_bomb.IndexCount, DrawElementsType.UnsignedInt, null); }
        }
    }

    private void DrawBlasts(Airstrike strike)
    {
        var gl = m_device.Gl;
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);
        gl.Disable(EnableCap.DepthTest);
        gl.DepthMask(false);
        gl.Uniform1(m_locs.UseTexture, 0f);
        gl.Uniform1(m_locs.Emissive, 1f);
        foreach (var bomb in strike.Bombs)
        {
            if (!bomb.Exploding)
                continue;
            var life = 1f - bomb.ExplosionAge / (float)Airstrike.ExplosionLifetime;
            var scale = (9f + bomb.ExplosionAge * 1.15f) * bomb.BlastScale;
            gl.Uniform4(m_locs.Tint, 1f, 0.38f, 0.06f, 0.9f * life);
            SetPose(bomb.X, bomb.Z, bomb.Ground - 8, 0, scale);
            gl.BindVertexArray(m_billboard.Vao);
            unsafe { gl.DrawElements(PrimitiveType.Triangles, (uint)m_billboard.IndexCount, DrawElementsType.UnsignedInt, null); }
            gl.Uniform4(m_locs.Tint, 1f, 0.88f, 0.28f, 0.8f * life);
            SetPose(bomb.X, bomb.Z, bomb.Ground - 11, 0, scale * 0.48f);
            unsafe { gl.DrawElements(PrimitiveType.Triangles, (uint)m_billboard.IndexCount, DrawElementsType.UnsignedInt, null); }
            var ring = scale * (1.15f + bomb.ExplosionAge * 0.08f);
            gl.Uniform4(m_locs.Tint, 1f, 0.28f, 0.72f, 0.55f * life);
            for (var i = 0; i < 14; i++)
            {
                var a = i * MathF.PI * 2f / 14f;
                SetPose(bomb.X + MathF.Cos(a) * ring, bomb.Z + MathF.Sin(a) * ring * 0.45f, bomb.Ground - 1.2, 0, 3.4f + bomb.ExplosionAge * 0.12f);
                gl.BindVertexArray(m_quad.Vao);
                unsafe { gl.DrawElements(PrimitiveType.Triangles, (uint)m_quad.IndexCount, DrawElementsType.UnsignedInt, null); }
            }
        }
        gl.DepthMask(true);
        gl.Enable(EnableCap.DepthTest);
        gl.Disable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
    }

    private void DrawContrails(Airstrike strike)
    {
        var gl = m_device.Gl;
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        gl.DepthMask(false);
        gl.Uniform1(m_locs.UseTexture, 0f);
        gl.Uniform1(m_locs.Emissive, 0.4f);
        var span = Airstrike.ModelWingspanMeters * CraftScale() * 0.48f;
        for (var i = 1; i <= 8; i++)
        {
            var fade = 1f - i / 9f;
            gl.Uniform4(m_locs.Tint, 0.75f, 0.9f, 1f, 0.28f * fade);
            SetPose(strike.X - 10 - i * 7, strike.Z - span, strike.Y + 1, 0, 3.2f - i * 0.15f);
            gl.BindVertexArray(m_quad.Vao);
            unsafe { gl.DrawElements(PrimitiveType.Triangles, (uint)m_quad.IndexCount, DrawElementsType.UnsignedInt, null); }
            gl.Uniform4(m_locs.Tint, 0.95f, 0.55f, 1f, 0.22f * fade);
            SetPose(strike.X - 10 - i * 7, strike.Z + span, strike.Y + 1, 0, 3.2f - i * 0.15f);
            unsafe { gl.DrawElements(PrimitiveType.Triangles, (uint)m_quad.IndexCount, DrawElementsType.UnsignedInt, null); }
        }
        gl.DepthMask(true);
        gl.Disable(EnableCap.Blend);
    }

    private void DrawExhaust(Airstrike strike)
    {
        var gl = m_device.Gl;
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.One);
        gl.DepthMask(false);
        gl.Uniform1(m_locs.UseTexture, 0f);
        gl.Uniform1(m_locs.Emissive, 1f);
        var pulse = 0.7f + 0.3f * MathF.Sin(strike.Tick * 0.7f);
        // Twin exhausts sit on the trailing edge after the banner-facing yaw.
        gl.Uniform4(m_locs.Tint, 0.25f, 0.95f, 1f, 0.7f * pulse);
        SetPose(strike.X - 8, strike.Z - 6, strike.Y + 2, 0, 5.5f);
        gl.BindVertexArray(m_quad.Vao);
        unsafe { gl.DrawElements(PrimitiveType.Triangles, (uint)m_quad.IndexCount, DrawElementsType.UnsignedInt, null); }
        gl.Uniform4(m_locs.Tint, 1f, 0.2f, 0.85f, 0.7f * pulse);
        SetPose(strike.X - 8, strike.Z + 6, strike.Y + 2, 0, 5.5f);
        unsafe { gl.DrawElements(PrimitiveType.Triangles, (uint)m_quad.IndexCount, DrawElementsType.UnsignedInt, null); }
        gl.DepthMask(true);
        gl.Disable(EnableCap.Blend);
    }

    private void Begin(SceneSnapshot snapshot, float floorY)
    {
        var gl = m_device.Gl;
        gl.UseProgram(m_program);
        gl.Uniform2(m_locs.Camera, (float)snapshot.CameraX, (float)snapshot.CameraY);
        gl.Uniform2(m_locs.Shake, snapshot.SceneShake.X, snapshot.SceneShake.Y);
        gl.Uniform1(m_locs.FloorY, floorY);
        gl.Uniform1(m_locs.Yaw, 0f);
        gl.Uniform1(m_locs.Pitch, Airstrike.CameraPitchRadians);
        gl.Enable(EnableCap.DepthTest);
        gl.DepthFunc(DepthFunction.Lequal);
    }

    private void ApplyLights(LightingRig lighting)
    {
        var gl = m_device.Gl;
        var stage = lighting?.Stage ?? StageLighting.Default;
        gl.Uniform3(m_locs.SunDir, stage.SunX, stage.SunY, -stage.SunZ);
        gl.Uniform3(m_locs.SunColor, stage.SunR, stage.SunG, stage.SunB);
        gl.Uniform3(m_locs.Ambient, stage.AmbientR, stage.AmbientG, stage.AmbientB);
    }

    private void SetPose(double x, double z, double y, double bank, float scale)
    {
        var gl = m_device.Gl;
        gl.Uniform3(m_locs.Instance, (float)x, (float)z, (float)y);
        gl.Uniform1(m_locs.Scale, scale);
        gl.Uniform1(m_locs.Bank, (float)bank);
    }

    private void BindAlbedo(GltfPrimitive primitive)
    {
        var gl = m_device.Gl;
        gl.Uniform1(m_locs.UseTexture, 1f);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(primitive.BaseColorTexture ?? GltfTexture.White, true));
        gl.Uniform1(m_locs.Albedo, 0);
        gl.Uniform4(m_locs.BaseColor, primitive.BaseColor.X, primitive.BaseColor.Y, primitive.BaseColor.Z, primitive.BaseColor.W);
    }

    private static float CraftScale() =>
        ArcadeData.Width * Airstrike.ViewportWidthFraction / Airstrike.ModelWingspanMeters;

    private static float ShadowScale() => CraftScale() * 1.08f;

    private GpuMesh Mesh(GL gl, GltfPrimitive primitive)
    {
        if (m_meshes.TryGetValue(primitive, out var cached))
            return cached;
        var mesh = Upload(gl, primitive);
        m_meshes[primitive] = mesh;
        return mesh;
    }

    private static unsafe GpuMesh Upload(GL gl, GltfPrimitive primitive)
    {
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
        fixed (float* ptr = packed)
            gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(packed.Length * sizeof(float)), ptr, BufferUsageARB.StaticDraw);
        gl.EnableVertexAttribArray(0);
        gl.EnableVertexAttribArray(1);
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)0);
        gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)(3 * sizeof(float)));
        gl.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)(6 * sizeof(float)));
        gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, ebo);
        fixed (uint* ptr = primitive.Indices)
            gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(primitive.Indices.Length * sizeof(uint)), ptr, BufferUsageARB.StaticDraw);
        return new GpuMesh(vao, vbo, ebo, primitive.Indices.Length);
    }

    private static GpuMesh Upload(GL gl, MeshData mesh)
    {
        var primitive = new GltfPrimitive
        {
            Positions = mesh.Positions,
            Normals = mesh.Normals,
            Uvs = mesh.Uvs,
            Indices = mesh.Indices
        };
        return Upload(gl, primitive);
    }

    private static MeshData BuildBomb()
    {
        var positions = new List<float>();
        var normals = new List<float>();
        var uvs = new List<float>();
        var indices = new List<uint>();
        void Vert(float x, float y, float z, float nx, float ny, float nz)
        {
            positions.Add(x); positions.Add(y); positions.Add(z);
            normals.Add(nx); normals.Add(ny); normals.Add(nz);
            uvs.Add(0); uvs.Add(0);
        }
        // Body along -Y (arcade down is +Y after the world transform subtracts model Y).
        const int sides = 8;
        for (var i = 0; i < sides; i++)
        {
            var a0 = i * MathF.PI * 2 / sides;
            var a1 = (i + 1) * MathF.PI * 2 / sides;
            var x0 = MathF.Cos(a0) * 0.18f;
            var z0 = MathF.Sin(a0) * 0.18f;
            var x1 = MathF.Cos(a1) * 0.18f;
            var z1 = MathF.Sin(a1) * 0.18f;
            var b = (uint)(positions.Count / 3);
            Vert(x0, 0.55f, z0, x0, 0, z0);
            Vert(x1, 0.55f, z1, x1, 0, z1);
            Vert(x1 * 0.35f, -0.15f, z1 * 0.35f, x1, -0.4f, z1);
            Vert(x0 * 0.35f, -0.15f, z0 * 0.35f, x0, -0.4f, z0);
            indices.Add(b); indices.Add(b + 1); indices.Add(b + 2);
            indices.Add(b); indices.Add(b + 2); indices.Add(b + 3);
        }
        // Four fins.
        for (var i = 0; i < 4; i++)
        {
            var a = i * MathF.PI * 0.5f;
            var cx = MathF.Cos(a);
            var cz = MathF.Sin(a);
            var b = (uint)(positions.Count / 3);
            Vert(cx * 0.12f, 0.42f, cz * 0.12f, cz, 0, -cx);
            Vert(cx * 0.38f, 0.42f, cz * 0.38f, cz, 0, -cx);
            Vert(cx * 0.12f, 0.62f, cz * 0.12f, cz, 0, -cx);
            indices.Add(b); indices.Add(b + 1); indices.Add(b + 2);
        }
        return new MeshData(positions.ToArray(), normals.ToArray(), uvs.ToArray(), indices.ToArray());
    }

    private static MeshData BuildQuad()
    {
        float[] p = [-0.5f, 0, -0.5f, 0.5f, 0, -0.5f, 0.5f, 0, 0.5f, -0.5f, 0, 0.5f];
        float[] n = [0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0];
        float[] uv = [0, 0, 1, 0, 1, 1, 0, 1];
        uint[] idx = [0, 1, 2, 0, 2, 3];
        return new MeshData(p, n, uv, idx);
    }

    private static MeshData BuildBillboard()
    {
        // Camera-facing card in model XY so blasts read as fireballs, not floor tiles.
        float[] p = [-0.5f, -0.15f, 0, 0.5f, -0.15f, 0, 0.5f, 0.95f, 0, -0.5f, 0.95f, 0];
        float[] n = [0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1];
        float[] uv = [0, 0, 1, 0, 1, 1, 0, 1];
        uint[] idx = [0, 1, 2, 0, 2, 3];
        return new MeshData(p, n, uv, idx);
    }

    private static MeshData BuildShadow()
    {
        // Flying-wing silhouette in model XZ, flattened on Y.
        float[] outline =
        [
            1.45f, 0f,
            0.55f, 1.15f,
            -0.15f, 3.0f,
            -1.35f, 2.55f,
            -0.85f, 0.55f,
            -1.45f, 0f,
            -0.85f, -0.55f,
            -1.35f, -2.55f,
            -0.15f, -3.0f,
            0.55f, -1.15f
        ];
        var positions = new List<float>();
        var normals = new List<float>();
        var uvs = new List<float>();
        var indices = new List<uint>();
        positions.Add(0); positions.Add(0); positions.Add(0);
        normals.Add(0); normals.Add(1); normals.Add(0);
        uvs.Add(0.5f); uvs.Add(0.5f);
        var n = outline.Length / 2;
        for (var i = 0; i < n; i++)
        {
            positions.Add(outline[i * 2]);
            positions.Add(0);
            positions.Add(outline[i * 2 + 1]);
            normals.Add(0); normals.Add(1); normals.Add(0);
            uvs.Add(0); uvs.Add(0);
        }
        for (var i = 0; i < n; i++)
        {
            indices.Add(0);
            indices.Add((uint)(1 + i));
            indices.Add((uint)(1 + (i + 1) % n));
        }
        return new MeshData(positions.ToArray(), normals.ToArray(), uvs.ToArray(), indices.ToArray());
    }

    public void Dispose()
    {
        if (m_disposed)
            return;
        m_disposed = true;
        try
        {
            m_device.MakeCurrent();
            var gl = m_device.Gl;
            foreach (var mesh in m_meshes.Values)
            {
                gl.DeleteBuffer(mesh.Vbo);
                gl.DeleteBuffer(mesh.Ebo);
                gl.DeleteVertexArray(mesh.Vao);
            }
            Delete(gl, m_bomb);
            Delete(gl, m_quad);
            Delete(gl, m_billboard);
            Delete(gl, m_shadow);
            gl.DeleteProgram(m_program);
        }
        catch
        {
            // Context already lost.
        }
    }

    private static void Delete(GL gl, GpuMesh mesh)
    {
        if (mesh.Vao == 0)
            return;
        gl.DeleteBuffer(mesh.Vbo);
        gl.DeleteBuffer(mesh.Ebo);
        gl.DeleteVertexArray(mesh.Vao);
    }

    private readonly record struct GpuMesh(uint Vao, uint Vbo, uint Ebo, int IndexCount);
    private readonly record struct MeshData(float[] Positions, float[] Normals, float[] Uvs, uint[] Indices);

    private readonly struct Locs
    {
        public readonly int Instance, Scale, Yaw, Pitch, Bank, Camera, Shake, FloorY;
        public readonly int Tint, BaseColor, UseTexture, Albedo, Emissive;
        public readonly int SunDir, SunColor, Ambient;

        private Locs(GL gl, uint program)
        {
            Instance = gl.GetUniformLocation(program, "uInstance");
            Scale = gl.GetUniformLocation(program, "uScale");
            Yaw = gl.GetUniformLocation(program, "uYaw");
            Pitch = gl.GetUniformLocation(program, "uPitch");
            Bank = gl.GetUniformLocation(program, "uBank");
            Camera = gl.GetUniformLocation(program, "uCamera");
            Shake = gl.GetUniformLocation(program, "uShake");
            FloorY = gl.GetUniformLocation(program, "uFloorY");
            Tint = gl.GetUniformLocation(program, "uTint");
            BaseColor = gl.GetUniformLocation(program, "uBaseColor");
            UseTexture = gl.GetUniformLocation(program, "uUseTexture");
            Albedo = gl.GetUniformLocation(program, "uAlbedo");
            Emissive = gl.GetUniformLocation(program, "uEmissive");
            SunDir = gl.GetUniformLocation(program, "uSunDir");
            SunColor = gl.GetUniformLocation(program, "uSunColor");
            Ambient = gl.GetUniformLocation(program, "uAmbient");
        }

        public static Locs Capture(GL gl, uint program) => new(gl, program);
    }

    private const string VertexSource = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNrm;
        layout(location = 2) in vec2 aUv;
        uniform vec3 uInstance;
        uniform float uScale;
        uniform float uYaw;
        uniform float uPitch;
        uniform float uBank;
        uniform vec2 uCamera;
        uniform vec2 uShake;
        uniform float uFloorY;
        out vec3 vNrm;
        out vec2 vUv;
        void main() {
            float cy = cos(uYaw);
            float sy = sin(uYaw);
            float lx = aPos.x * cy + aPos.z * sy;
            float lz = -aPos.x * sy + aPos.z * cy;
            float cp = cos(uPitch);
            float sp = sin(uPitch);
            float py = aPos.y * cp - lz * sp;
            float pz = aPos.y * sp + lz * cp;
            float cb = cos(uBank);
            float sb = sin(uBank);
            float bx = lx * cb - py * sb;
            float by = lx * sb + py * cb;
            float mx = bx * uScale;
            float my = by * uScale;
            float mz = pz * uScale;
            float arcadeX = uInstance.x + mx;
            float arcadeZ = uInstance.y + mz;
            float arcadeY = uInstance.z - my;
            float dz0 = arcadeZ - 4096.0;
            float sx = arcadeX - 4096.0 + uCamera.x + 8.0 + uShake.x;
            float syScreen = dz0 - floor(dz0 / 4.0) + arcadeY - 4096.0 + uCamera.y + uShake.y;
            float t = clamp((arcadeZ - 3840.0) / 1408.0, 0.0, 1.0);
            float ndcZ = 1.0 - t * 2.0;
            gl_Position = vec4(sx / 160.0 - 1.0, 1.0 - syScreen / 112.0, ndcZ, 1.0);
            float ny = aNrm.y * cp - (-aNrm.x * sy + aNrm.z * cy) * sp;
            float nz = aNrm.y * sp + (-aNrm.x * sy + aNrm.z * cy) * cp;
            vNrm = vec3(aNrm.x * cy + aNrm.z * sy, ny, nz);
            vUv = aUv;
        }
        """;

    private const string FragmentSource = """
        in vec3 vNrm;
        in vec2 vUv;
        uniform vec4 uTint;
        uniform vec4 uBaseColor;
        uniform float uUseTexture;
        uniform sampler2D uAlbedo;
        uniform float uEmissive;
        uniform vec3 uSunDir;
        uniform vec3 uSunColor;
        uniform vec3 uAmbient;
        out vec4 fragColor;
        void main() {
            vec4 albedo = uUseTexture > 0.5 ? texture(uAlbedo, vUv) * uBaseColor : vec4(1.0);
            albedo *= uTint;
            if (albedo.a < 0.08)
                discard;
            vec3 n = normalize(vNrm);
            float ndl = max(dot(n, normalize(uSunDir)), 0.0);
            vec3 lit = albedo.rgb * (uAmbient + uSunColor * ndl + vec3(uEmissive));
            fragColor = vec4(lit, albedo.a);
        }
        """;
}
