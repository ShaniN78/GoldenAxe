using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;

namespace GoldenAxe;

/// <summary>Uploads the Turtle Village HeightMap world and draws sky, terrain, surf and kit props.</summary>
internal sealed class Stage2EnvironmentRenderer : IDisposable
{
    private readonly GlDevice m_device;
    private readonly GltfModelCache m_models;
    private readonly Live3DTextures m_textures;
    private readonly Dictionary<GltfPrimitive, GpuMesh> m_meshes = new();
    private readonly Stage2Instance[] m_visible = new Stage2Instance[Stage2Environment3D.MaxInstances];
    private readonly uint m_program;
    private readonly uint m_skyProgram;
    private readonly uint m_waterProgram;
    private readonly uint m_skyVao;
    private readonly int[] m_pointPos = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointColor = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointRadius = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointIntensity = new int[LightingRig.MaxPointLights];
    private readonly Locs m_locs;
    private readonly int m_skyAmbient, m_skyScroll, m_skyBoss;
    private readonly int m_waterCamera, m_waterShake, m_waterTime, m_waterFloor, m_waterBoss, m_waterSurf;
    private GpuMesh m_plateau, m_shell, m_earth, m_village, m_paving, m_scenic, m_ledge, m_cliff, m_diagCliff, m_diagLip, m_step, m_rim, m_lower, m_water, m_barnacles;
    private readonly int m_waterAlbedo;
    private int m_visibleCount;
    private double m_progress;
    private float m_boss;
    private float m_surf;
    private int m_tick;
    private bool m_loaded;
    private bool m_disposed;

    public Stage2EnvironmentRenderer(GlDevice device, GltfModelCache models, Live3DTextures textures)
    {
        m_device = device;
        m_models = models;
        m_textures = textures;
        device.MakeCurrent();
        var gl = device.Gl;
        m_program = device.Compile(device.Header() + Stage1EnvironmentRenderer.VertexSource,
            device.Header() + Stage1EnvironmentRenderer.FragmentSource);
        m_skyProgram = device.Compile(device.Header() + SkyVertex, device.Header() + SkyFragment);
        m_waterProgram = device.Compile(device.Header() + WaterVertex, device.Header() + WaterFragment);
        m_skyVao = gl.GenVertexArray();
        m_locs = Locs.Capture(gl, m_program);
        m_skyAmbient = gl.GetUniformLocation(m_skyProgram, "uAmbient");
        m_skyScroll = gl.GetUniformLocation(m_skyProgram, "uScroll");
        m_skyBoss = gl.GetUniformLocation(m_skyProgram, "uBoss");
        m_waterCamera = gl.GetUniformLocation(m_waterProgram, "uCamera");
        m_waterShake = gl.GetUniformLocation(m_waterProgram, "uShake");
        m_waterTime = gl.GetUniformLocation(m_waterProgram, "uTime");
        m_waterFloor = gl.GetUniformLocation(m_waterProgram, "uFloorY");
        m_waterBoss = gl.GetUniformLocation(m_waterProgram, "uBoss");
        m_waterSurf = gl.GetUniformLocation(m_waterProgram, "uSurf");
        m_waterAlbedo = gl.GetUniformLocation(m_waterProgram, "uAlbedo");
        for (var i = 0; i < LightingRig.MaxPointLights; i++)
        {
            m_pointPos[i] = gl.GetUniformLocation(m_program, "uPointPos[" + i + "]");
            m_pointColor[i] = gl.GetUniformLocation(m_program, "uPointColor[" + i + "]");
            m_pointRadius[i] = gl.GetUniformLocation(m_program, "uPointRadius[" + i + "]");
            m_pointIntensity[i] = gl.GetUniformLocation(m_program, "uPointIntensity[" + i + "]");
        }
    }

    public bool Loaded => m_loaded;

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
            if (m_models.TryLoad(Stage2Environment3D.HutSmallModel) == null ||
                m_models.TryLoad(Stage2Environment3D.RootsTreeModel) == null ||
                m_models.TryLoad(Stage2Environment3D.SignModel) == null ||
                m_models.TryLoad(Stage2CliffDressing.HangingModel) == null ||
                m_models.TryLoad(Stage2CliffDressing.WallModel) == null)
                return false;
            var gl = m_device.Gl;
            m_plateau = UploadMesh(gl, Stage2TerrainMesh.PlateauTop);
            m_shell = UploadMesh(gl, Stage2TerrainMesh.TurtleShellTop);
            m_earth = UploadMesh(gl, Stage2TerrainMesh.TurtleEarth);
            m_village = UploadMesh(gl, Stage2TerrainMesh.VillageTop);
            m_paving = UploadMesh(gl, Stage2TerrainMesh.VillagePaving);
            m_scenic = UploadMesh(gl, Stage2TerrainMesh.ScenicBack);
            m_ledge = UploadMesh(gl, Stage2TerrainMesh.BlockedLedge);
            m_cliff = UploadMesh(gl, Stage2TerrainMesh.CliffFaces);
            m_diagCliff = UploadMesh(gl, Stage2TerrainMesh.DiagonalCliff);
            m_diagLip = UploadMesh(gl, Stage2TerrainMesh.DiagonalLip);
            m_step = UploadMesh(gl, Stage2TerrainMesh.StepFaces);
            m_rim = UploadMesh(gl, Stage2TerrainMesh.TurtleRim);
            m_lower = UploadMesh(gl, Stage2TerrainMesh.LowerShell);
            m_water = UploadMesh(gl, Stage2TerrainMesh.Water);
            m_barnacles = UploadMesh(gl, Stage2TerrainMesh.Barnacles);
            m_textures.Get(Stage2TerrainTextures.PlateauAlbedo, true);
            m_textures.Get(Stage2TerrainTextures.PlateauNormal, false);
            m_loaded = true;
        }
        m_progress = 4096.0 - snapshot.CameraX - 7.0;
        m_visibleCount = Stage2Environment3D.CollectVisible(m_progress, m_visible);
        m_boss = Stage2Environment3D.BossBlend(game);
        m_surf = game != null && game.Progress >= TurtleVillageSurf.StartProgress ? 1f : 0.35f;
        m_tick = snapshot.TickCount;
        return Stage2TerrainMesh.HasGeometry;
    }

    public void DrawSky(SceneSnapshot snapshot, Game game)
    {
        var gl = m_device.Gl;
        var mood = Stage2Environment3D.MoodFor(game) ?? Stage2Environment3D.DayMood;
        gl.UseProgram(m_skyProgram);
        gl.Uniform1(m_skyBoss, m_boss);
        gl.Uniform1(m_skyScroll, (float)(m_progress - 4096.0) / ArcadeData.Width);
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
        gl.Uniform1(m_locs.Yaw, 0f);
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform1(m_locs.ArcadeFloor, 0f);
        gl.Uniform1(m_locs.FloorY, Stage2Environment3D.FloorY);
        gl.Uniform1(m_locs.CampFlatten, 0f);
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);

        if (!foreground)
        {
            DrawTerrain(gl);
            DrawWater(gl, snapshot);
            DrawCliffProps(gl);
            DrawTextured(gl, m_barnacles, Stage2TerrainTextures.LedgeAlbedo, Stage2TerrainTextures.LedgeNormal, Stage2TerrainTextures.LedgeRoughness, 1f, 1f, 1f);
        }

        for (var i = 0; i < m_visibleCount; i++)
        {
            if (Stage2Environment3D.IsForeground(m_visible[i]) != foreground)
                continue;
            DrawInstance(gl, m_visible[i]);
        }
    }

    private void DrawTerrain(GL gl)
    {
        DrawTextured(gl, m_plateau, Stage2TerrainTextures.PlateauAlbedo, Stage2TerrainTextures.PlateauNormal, Stage2TerrainTextures.PlateauRoughness, 1f, 1f, 1f);
        DrawTextured(gl, m_scenic, Stage2TerrainTextures.PlateauAlbedo, Stage2TerrainTextures.PlateauNormal, Stage2TerrainTextures.PlateauRoughness, 0.96f, 0.94f, 0.90f);
        DrawTextured(gl, m_village, Stage2TerrainTextures.VillageAlbedo, Stage2TerrainTextures.VillageNormal, Stage2TerrainTextures.VillageRoughness, 1f, 1f, 1f);
        DrawTextured(gl, m_earth, Stage2TerrainTextures.VillageAlbedo, Stage2TerrainTextures.VillageNormal, Stage2TerrainTextures.VillageRoughness, 0.96f, 0.90f, 0.78f);
        DrawTextured(gl, m_paving, Stage2TerrainTextures.LedgeAlbedo, Stage2TerrainTextures.LedgeNormal, Stage2TerrainTextures.LedgeRoughness, 1f, 1f, 1f);
        DrawTextured(gl, m_shell, Stage2TerrainTextures.ShellAlbedo, Stage2TerrainTextures.ShellNormal, Stage2TerrainTextures.ShellRoughness, 1f, 1f, 1f);
        DrawTextured(gl, m_rim, Stage2TerrainTextures.RimAlbedo, Stage2TerrainTextures.RimNormal, Stage2TerrainTextures.RimRoughness, 1.02f, 1.02f, 1.00f);
        DrawTextured(gl, m_ledge, Stage2TerrainTextures.LedgeAlbedo, Stage2TerrainTextures.LedgeNormal, Stage2TerrainTextures.LedgeRoughness, 1f, 1f, 1f);
        DrawTextured(gl, m_cliff, Stage2TerrainTextures.CliffAlbedo, Stage2TerrainTextures.CliffNormal, Stage2TerrainTextures.CliffRoughness, 1f, 1f, 1f);
        DrawTextured(gl, m_diagCliff, Stage2TerrainTextures.CliffAlbedo, Stage2TerrainTextures.CliffNormal, Stage2TerrainTextures.CliffRoughness, 1f, 0.98f, 0.94f);
        DrawTextured(gl, m_step, Stage2TerrainTextures.CliffAlbedo, Stage2TerrainTextures.CliffNormal, Stage2TerrainTextures.CliffRoughness, 1.02f, 0.98f, 0.92f);
        DrawTextured(gl, m_lower, Stage2TerrainTextures.LowerShellAlbedo, Stage2TerrainTextures.LowerShellNormal, Stage2TerrainTextures.LowerShellRoughness, 1f, 1f, 1f);
    }

    private void DrawTextured(GL gl, GpuMesh mesh, GltfTexture albedo, GltfTexture normal, GltfTexture roughness, float r, float g, float b)
    {
        if (mesh.IndexCount <= 0)
            return;
        gl.Uniform1(m_locs.Cliff, 1f);
        gl.Uniform1(m_locs.Yaw, 0f);
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform1(m_locs.Backdrop, 0f);
        gl.Uniform3(m_locs.Instance, 0f, 0f, 0f);
        gl.Uniform1(m_locs.Scale, 1f);
        gl.Uniform1(m_locs.ScaleZ, 1f);
        gl.Uniform1(m_locs.HasTexture, 1f);
        gl.Uniform1(m_locs.HasEmissive, 0f);
        gl.Uniform1(m_locs.ArcadeFloor, 1f);
        gl.Uniform4(m_locs.BaseColor, r, g, b, 1f);
        gl.Uniform1(m_locs.NormalScale, 0.85f);
        gl.Uniform1(m_locs.MetallicFactor, 0f);
        gl.Uniform1(m_locs.RoughnessFactor, 1f);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(albedo, true));
        gl.Uniform1(m_locs.Albedo, 0);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(normal, false));
        gl.Uniform1(m_locs.NormalMap, 1);
        gl.ActiveTexture(TextureUnit.Texture2);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(roughness, false));
        gl.Uniform1(m_locs.MetalRough, 2);
        gl.BindVertexArray(mesh.Vao);
        unsafe
        {
            gl.DrawElements(PrimitiveType.Triangles, (uint)mesh.IndexCount, DrawElementsType.UnsignedInt, null);
        }
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Uniform1(m_locs.ArcadeFloor, 0f);
        gl.Uniform4(m_locs.BaseColor, 1f, 1f, 1f, 1f);
        gl.Uniform1(m_locs.HasTexture, 0f);
    }

    private void DrawWater(GL gl, SceneSnapshot snapshot)
    {
        if (m_water.IndexCount <= 0)
            return;
        gl.UseProgram(m_waterProgram);
        gl.Uniform2(m_waterCamera, (float)snapshot.CameraX, (float)snapshot.CameraY);
        gl.Uniform2(m_waterShake, snapshot.SceneShake.X, snapshot.SceneShake.Y);
        gl.Uniform1(m_waterTime, (m_tick % 36000) / 60f);
        gl.Uniform1(m_waterFloor, Stage2Environment3D.FloorY);
        gl.Uniform1(m_waterBoss, m_boss);
        gl.Uniform1(m_waterSurf, m_surf);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(Stage2TerrainTextures.WaterAlbedo, true));
        gl.Uniform1(m_waterAlbedo, 0);
        gl.BindVertexArray(m_water.Vao);
        unsafe
        {
            gl.DrawElements(PrimitiveType.Triangles, (uint)m_water.IndexCount, DrawElementsType.UnsignedInt, null);
        }
        gl.UseProgram(m_program);
    }

    private void DrawCliffProps(GL gl)
    {
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Uniform1(m_locs.ScaleZ, 1f);
        gl.Uniform1(m_locs.ClipEnable, 1f);
        foreach (var prop in Stage2CliffDressing.Instances)
        {
            if (prop.ClipMaxX < m_progress - 20 || prop.ClipMinX > m_progress + ArcadeData.Width + 20)
                continue;
            var model = m_models.TryLoad(prop.Model);
            if (model == null)
                continue;
            var hang = prop.Model == Stage2CliffDressing.HangingModel ? 3.8f :
                prop.Model == Stage2CliffDressing.EndModel ? 1.6f : 2.15f;
            var originY = prop.Y + hang * Stage2Environment3D.ArcadeUnitsPerMeter * prop.Scale;
            var halfDepth = (prop.Model == Stage2CliffDressing.HangingModel ? 0.42f : 0.28f) *
                Stage2Environment3D.ArcadeUnitsPerMeter * prop.Scale;
            var nx = MathF.Sin(prop.Yaw);
            var nz = MathF.Cos(prop.Yaw);
            gl.Uniform3(m_locs.Instance, prop.X - nx * halfDepth, prop.Z - nz * halfDepth, originY);
            gl.Uniform1(m_locs.Yaw, prop.Yaw);
            gl.Uniform1(m_locs.Scale, Stage2Environment3D.ArcadeUnitsPerMeter * prop.Scale);
            gl.Uniform4(m_locs.ClipXz, prop.ClipMinX, prop.ClipMaxX, prop.ClipMinZ, prop.ClipMaxZ);
            foreach (var primitive in model.Primitives)
            {
                if (primitive.AlphaBlend)
                    continue;
                BindMaterial(gl, primitive);
                var mesh = Mesh(gl, primitive);
                gl.BindVertexArray(mesh.Vao);
                unsafe
                {
                    gl.DrawElements(PrimitiveType.Triangles, (uint)mesh.IndexCount, DrawElementsType.UnsignedInt, null);
                }
            }
        }
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform1(m_locs.Yaw, 0f);
    }

    private void DrawInstance(GL gl, in Stage2Instance instance)
    {
        var model = m_models.TryLoad(Stage2Environment3D.ModelPath(instance.Kind));
        if (model == null)
            return;
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Uniform1(m_locs.Yaw, Stage2Environment3D.PropYaw(instance));
        gl.Uniform1(m_locs.Backdrop, 0f);
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform3(m_locs.Instance, instance.X, instance.Z, instance.Y);
        gl.Uniform1(m_locs.Scale, Stage2Environment3D.ArcadeUnitsPerMeter * instance.Scale);
        gl.Uniform1(m_locs.ScaleZ, 1f);
        var autumn = Stage2Environment3D.IsFoliage(instance.Kind) ? m_boss : 0f;
        foreach (var primitive in model.Primitives)
        {
            if (primitive.AlphaBlend || primitive.Indices.Length < 3)
                continue;
            BindMaterial(gl, primitive);
            if (autumn > 0.01f)
            {
                gl.Uniform4(m_locs.BaseColor,
                    primitive.BaseColor.X * (1f + 0.28f * autumn),
                    primitive.BaseColor.Y * (1f + 0.10f * autumn),
                    primitive.BaseColor.Z * (1f - 0.38f * autumn),
                    primitive.BaseColor.W);
            }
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
        gl.Uniform1(m_locs.FloorY, Stage2Environment3D.FloorY);
        Live3DRenderer.SetShadowTransform(gl, m_locs.WorldToShadow, snapshot, lighting);
        gl.Uniform2(m_locs.Camera, (float)snapshot.CameraX, (float)snapshot.CameraY);
        gl.Uniform2(m_locs.Shake, snapshot.SceneShake.X, snapshot.SceneShake.Y);
        var stage = lighting?.Stage ?? Stage2Environment3D.DayMood;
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

    private GpuMesh UploadMesh(GL gl, Stage2TerrainMesh.Mesh mesh)
    {
        if (mesh.Indices.Length == 0)
            return default;
        var count = mesh.Positions.Length / 3;
        var packed = new float[count * 8];
        for (var i = 0; i < count; i++)
        {
            packed[i * 8] = mesh.Positions[i * 3];
            packed[i * 8 + 1] = mesh.Positions[i * 3 + 1];
            packed[i * 8 + 2] = mesh.Positions[i * 3 + 2];
            packed[i * 8 + 3] = mesh.Normals[i * 3];
            packed[i * 8 + 4] = mesh.Normals[i * 3 + 1];
            packed[i * 8 + 5] = mesh.Normals[i * 3 + 2];
            packed[i * 8 + 6] = mesh.Uvs[i * 2];
            packed[i * 8 + 7] = mesh.Uvs[i * 2 + 1];
        }
        return UploadPacked(gl, packed, mesh.Indices);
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
        var mesh = UploadPacked(gl, packed, primitive.Indices);
        m_meshes[primitive] = mesh;
        return mesh;
    }

    private static GpuMesh UploadPacked(GL gl, float[] packed, uint[] indices)
    {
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
            fixed (uint* ptr = indices)
                gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(indices.Length * sizeof(uint)), ptr, BufferUsageARB.StaticDraw);
        }
        return new GpuMesh(vao, vbo, ebo, indices.Length);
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
            foreach (var mesh in new[] { m_plateau, m_shell, m_earth, m_village, m_paving, m_scenic, m_ledge, m_cliff, m_diagCliff, m_diagLip, m_step, m_rim, m_lower, m_water, m_barnacles })
            {
                if (mesh.Vao == 0)
                    continue;
                m_device.Gl.DeleteBuffer(mesh.Vbo);
                m_device.Gl.DeleteBuffer(mesh.Ebo);
                m_device.Gl.DeleteVertexArray(mesh.Vao);
            }
            m_device.Gl.DeleteProgram(m_program);
            m_device.Gl.DeleteProgram(m_skyProgram);
            m_device.Gl.DeleteProgram(m_waterProgram);
            m_device.Gl.DeleteVertexArray(m_skyVao);
        }
        catch
        {
            // ignored
        }
    }

    private readonly record struct GpuMesh(uint Vao, uint Vbo, uint Ebo, int IndexCount);

    private readonly struct Locs
    {
        public readonly int WorldAlpha, Time, WorldToShadow, Backdrop;
        public readonly int Instance, Scale, ScaleZ, Camera, Shake, Cliff, CliffBias, Yaw, ClipEnable, ClipXz, FloorY, CampFlatten;
        public readonly int BaseColor, HasTexture, NormalScale, MetallicFactor, RoughnessFactor;
        public readonly int EmissiveFactor, EmissiveStrength, HasEmissive, HasEmissiveMap, AlphaBlend;
        public readonly int Albedo, NormalMap, MetalRough, ShadowMap, HasShadow, EmissiveMap, ArcadeFloor;
        public readonly int SunDir, SunColor, Ambient, RimColor, RimStrength, PointCount;

        private Locs(GL gl, uint program)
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
            FloorY = gl.GetUniformLocation(program, "uFloorY");
            ClipEnable = gl.GetUniformLocation(program, "uClipEnable");
            CampFlatten = gl.GetUniformLocation(program, "uCampFlatten");
            ClipXz = gl.GetUniformLocation(program, "uClipXz");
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
            ArcadeFloor = gl.GetUniformLocation(program, "uArcadeFloor");
            SunDir = gl.GetUniformLocation(program, "uSunDir");
            SunColor = gl.GetUniformLocation(program, "uSunColor");
            Ambient = gl.GetUniformLocation(program, "uAmbient");
            RimColor = gl.GetUniformLocation(program, "uRimColor");
            RimStrength = gl.GetUniformLocation(program, "uRimStrength");
            PointCount = gl.GetUniformLocation(program, "uPointCount");
        }

        public static Locs Capture(GL gl, uint program) => new(gl, program);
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
        uniform float uScroll;
        uniform float uBoss;
        uniform vec3 uAmbient;
        out vec4 fragColor;
        void main() {
            float y = clamp(vUv.y, 0.0, 1.0);
            vec3 zenithDay = vec3(0.518, 0.647, 1.000);
            vec3 horizonDay = vec3(0.70, 0.80, 0.98);
            vec3 zenithBoss = vec3(0.78, 0.62, 0.28);
            vec3 horizonBoss = vec3(0.96, 0.78, 0.42);
            vec3 zenith = mix(zenithDay, zenithBoss, uBoss);
            vec3 horizon = mix(horizonDay, horizonBoss, uBoss);
            vec3 sky = mix(horizon, zenith, smoothstep(0.42, 1.02, y));
            sky *= 0.90 + 0.16 * length(uAmbient);
            fragColor = vec4(sky, 0.0);
        }
        """;

    private const string WaterVertex = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNrm;
        layout(location = 2) in vec2 aUv;
        uniform vec2 uCamera;
        uniform vec2 uShake;
        uniform float uTime;
        uniform float uFloorY;
        out vec3 vWorld;
        out vec2 vUv;
        void main() {
            float wave = sin(aPos.x * 0.035 + uTime * 1.7) * 2.4 + cos(aPos.z * 0.041 + uTime * 1.3) * 1.8;
            float arcadeX = aPos.x;
            float arcadeZ = aPos.z;
            float arcadeY = uFloorY - (aPos.y + wave);
            float dz0 = arcadeZ - 4096.0;
            float sx = arcadeX - 4096.0 + uCamera.x + 8.0 + uShake.x;
            float sy = dz0 - floor(dz0 / 4.0) + arcadeY - 4096.0 + uCamera.y + uShake.y;
            float t = clamp((arcadeZ - 3840.0) / 1408.0, 0.0, 1.0);
            gl_Position = vec4(sx / 160.0 - 1.0, 1.0 - sy / 112.0, 1.0 - t * 2.0, 1.0);
            vWorld = vec3(arcadeX, aPos.y + wave, arcadeZ);
            vUv = aUv;
        }
        """;

    private const string WaterFragment = """
        in vec3 vWorld;
        in vec2 vUv;
        uniform float uTime;
        uniform float uBoss;
        uniform float uSurf;
        uniform sampler2D uAlbedo;
        out vec4 fragColor;
        void main() {
            vec2 uv = vUv + vec2(uTime * 0.035, uTime * 0.022);
            vec3 tex = texture(uAlbedo, uv).rgb;
            float swell = 0.5 + 0.5 * sin(vWorld.x * 0.028 + vWorld.z * 0.05 + uTime * 1.6);
            vec3 deep = mix(vec3(0.05, 0.03, 0.20), vec3(0.12, 0.06, 0.16), uBoss);
            vec3 crest = mix(vec3(0.16, 0.10, 0.42), vec3(0.24, 0.14, 0.24), uBoss);
            vec3 water = mix(deep, crest, swell) * (0.62 + 0.78 * tex);
            float foamLine = smoothstep(4296.0, 4348.0, vWorld.z) * (1.0 - smoothstep(4460.0, 4540.0, vWorld.z));
            float foam = foamLine * uSurf * (0.50 + 0.50 * sin(vWorld.x * 0.07 - uTime * 3.4 + tex.b * 4.0));
            water = mix(water, vec3(0.88, 0.92, 0.96), clamp(foam, 0.0, 0.90));
            fragColor = vec4(water, 0.0);
        }
        """;
}
