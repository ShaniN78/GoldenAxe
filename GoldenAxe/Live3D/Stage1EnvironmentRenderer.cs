using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenGL;

namespace GoldenAxe;

/// <summary>Uploads Stage 1 kit meshes once and draws the opaque world plus blended flame cards.</summary>
internal sealed class Stage1EnvironmentRenderer : IDisposable
{
    private readonly GlDevice m_device;
    private readonly GltfModelCache m_models;
    private readonly Live3DTextures m_textures;
    private readonly Dictionary<GltfPrimitive, GpuMesh> m_meshes = new();
    private readonly Stage1Instance[] m_visible = new Stage1Instance[Stage1Environment3D.MaxInstances];
    private GpuMesh m_cliffTop;
    private GpuMesh m_cliffFaces;
    private readonly uint m_program;
    private readonly uint m_skyProgram;
    private readonly uint m_skyVao;
    private readonly uint m_boneUbo;
    private readonly float[] m_boneFloats = new float[MaxChestBones * 16];
    private RuneChestAnimator m_chestPose;
    private GltfModel m_chestModel;
    private const int MaxChestBones = 8;
    private readonly int[] m_pointPos = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointColor = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointRadius = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointIntensity = new int[LightingRig.MaxPointLights];
    private readonly EnvLocs m_locs;
    private readonly int m_skyMood, m_skyAmbient, m_skyScroll;
    private readonly HashSet<int> m_drawnPickups = [];
    private readonly HashSet<int> m_drawnCampfires = [];
    private readonly Dictionary<GltfModel, (float MinY, float MaxY)> m_pickupBounds = [];
    private readonly Dictionary<GltfModel, (float MinY, float MaxY)> m_chestBounds = [];
    private readonly Dictionary<GltfModel, (float MinX, float MaxX, float MinY, float MaxY, float MinZ, float MaxZ)> m_campfireBounds = [];
    private int m_visibleCount;
    private double m_progress;
    private bool m_loaded;
    private bool m_disposed;
    internal float WorldFloorY { get; set; } = Stage1Environment3D.FloorY;

    public Stage1EnvironmentRenderer(GlDevice device, GltfModelCache models, Live3DTextures textures)
    {
        m_device = device;
        m_models = models;
        m_textures = textures;
        device.MakeCurrent();
        var gl = device.Gl;
        m_program = device.Compile(device.Header() + VertexSource, device.Header() + FragmentSource);
        m_skyProgram = device.Compile(device.Header() + SkyVertex, device.Header() + SkyFragment);
        m_skyVao = gl.GenVertexArray();
        m_locs = EnvLocs.Capture(gl, m_program);
        m_boneUbo = gl.GenBuffer();
        gl.BindBuffer(BufferTargetARB.UniformBuffer, m_boneUbo);
        unsafe
        {
            gl.BufferData(BufferTargetARB.UniformBuffer, (nuint)(MaxChestBones * 16 * sizeof(float)), null, BufferUsageARB.DynamicDraw);
        }
        var boneBlock = gl.GetUniformBlockIndex(m_program, "BoneBlock");
        if (boneBlock != uint.MaxValue)
            gl.UniformBlockBinding(m_program, boneBlock, 1);
        m_skyMood = gl.GetUniformLocation(m_skyProgram, "uMood");
        m_skyAmbient = gl.GetUniformLocation(m_skyProgram, "uAmbient");
        m_skyScroll = gl.GetUniformLocation(m_skyProgram, "uScroll");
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
        var skinned = IsRiggedChest(model);
        foreach (var primitive in model.Primitives)
        {
            Mesh(m_device.Gl, primitive, skinned);
            m_textures.Warm(primitive);
        }
    }

    private static bool IsRiggedChest(GltfModel model) =>
        model != null && model.Skinned &&
        string.Equals(model.Path, RunePuzzleDirector.ModelPath, StringComparison.OrdinalIgnoreCase);

    public bool BeginWorld(SceneSnapshot snapshot)
    {
        if (!m_loaded)
        {
            if (m_models.TryLoad(Stage1Environment3D.ModelPath(Stage1PropKind.WildernessGround)) == null ||
                m_models.TryLoad(Stage1Environment3D.ModelPath(Stage1PropKind.VillageGround)) == null)
                return false;
            m_cliffTop = UploadMesh(m_device.Gl, Stage1CliffMesh.Top);
            m_cliffFaces = UploadMesh(m_device.Gl, Stage1CliffMesh.Faces);
            m_textures.Get(ArcadeFloorMaps.BridgeAlbedo, true);
            m_textures.Get(ArcadeFloorMaps.BridgeNormal, false);
            m_textures.Get(ArcadeFloorMaps.BridgeRoughness, false);
            m_textures.Get(ArcadeFloorMaps.CliffAlbedo, true);
            m_textures.Get(ArcadeFloorMaps.CliffNormal, false);
            m_textures.Get(ArcadeFloorMaps.CliffRoughness, false);
            m_loaded = true;
        }
        m_progress = 4096.0 - snapshot.CameraX - 7.0;
        m_visibleCount = Stage1Environment3D.CollectVisible(m_progress, m_visible);
        return true;
    }

    public void DrawSky(SceneSnapshot snapshot, Game game)
    {
        var gl = m_device.Gl;
        var mood = Stage1Environment3D.MoodFor(game) ?? Stage1Environment3D.WildernessMood;
        var village = Math.Clamp(((float)(game?.Progress ?? snapshot.CameraX) - 4680f) / 280f, 0f, 1f);
        gl.UseProgram(m_skyProgram);
        gl.Uniform1(m_skyMood, village);
        gl.Uniform1(m_skyScroll, (float)(m_progress - 4096.0) / ArcadeData.Width);
        gl.Uniform3(m_skyAmbient, mood.AmbientR, mood.AmbientG, mood.AmbientB);
        gl.Disable(EnableCap.DepthTest);
        gl.DepthMask(false);
        gl.BindVertexArray(m_skyVao);
        gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        gl.DepthMask(true);
        gl.Enable(EnableCap.DepthTest);
    }

    public void Draw(SceneSnapshot snapshot, LightingRig lighting, bool blendPass, bool foreground = false)
    {
        var gl = m_device.Gl;
        gl.UseProgram(m_program);
        // Uniforms remain attached to the program across actor and pickup draws.
        if (!blendPass && !foreground)
            SetUniforms(gl, snapshot, lighting, true);
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Uniform1(m_locs.CliffBias, 0f);
        gl.Uniform1(m_locs.Yaw, 0f);
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform1(m_locs.ArcadeFloor, 0f);
        gl.Uniform1(m_locs.FloorY, WorldFloorY);
        gl.Uniform1(m_locs.CampFlatten, 0f);
        gl.Uniform1(m_locs.Skin, 0f);
        if (blendPass)
        {
            gl.ColorMask(true, true, true, false);
            gl.Enable(EnableCap.Blend);
            gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            gl.DepthMask(false);
        }
        else
        {
            gl.Disable(EnableCap.Blend);
            gl.DepthMask(true);
        }

        for (var i = 0; i < m_visibleCount; i++)
        {
            var front = m_visible[i].Kind is Stage1PropKind.Fence || m_visible[i].Z >= Stage1Environment3D.LaneZ + 28f;
            if (front != foreground)
                continue;
            DrawInstance(gl, m_visible[i], blendPass);
        }

        if (!blendPass && !foreground)
            DrawCliff(gl);

        if (blendPass)
        {
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.ColorMask(true, true, true, true);
        }
    }

    internal void BindWorldUniforms(SceneSnapshot snapshot, LightingRig lighting, bool opaqueWorld)
    {
        var gl = m_device.Gl;
        gl.UseProgram(m_program);
        SetUniforms(gl, snapshot, lighting, opaqueWorld);
    }

    public void DrawPickups(SceneSnapshot snapshot, LightingRig lighting, bool stage1)
    {
        m_drawnPickups.Clear();
        m_drawnCampfires.Clear();
        if (snapshot.Pickups.Count == 0 && snapshot.Campfires.Count == 0 && snapshot.Chest == null)
            return;
        var gl = m_device.Gl;
        gl.UseProgram(m_program);
        if (!stage1)
            SetUniforms(gl, snapshot, lighting, false);
        gl.Uniform1(m_locs.Backdrop, 0f);
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Uniform1(m_locs.Skin, 0f);
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);
        foreach (var pickup in snapshot.Pickups)
            DrawPickup(gl, pickup);
        foreach (var fire in snapshot.Campfires)
            DrawCampfire(gl, fire, snapshot.TickCount);
        if (snapshot.Chest is { } chest)
            DrawRuneChest(gl, chest);
    }

    internal bool CanDrawPickup(ActorKind kind)
    {
        if (!Stage1Environment3D.IsPickup(kind))
            return false;
        var path = Stage1Environment3D.PickupModel(kind);
        if (!m_models.IsLoaded(path))
            return false;
        foreach (var primitive in m_models.TryLoad(path).Primitives)
            if (!primitive.AlphaBlend && primitive.Indices.Length >= 3)
                return true;
        return false;
    }

    internal bool DrewPickup(int id) => m_drawnPickups.Contains(id);

    internal bool CanDrawCampfire()
    {
        if (!m_models.IsLoaded(CampScene3D.CampfireModel) && m_models.TryLoad(CampScene3D.CampfireModel) == null)
            return false;
        foreach (var primitive in m_models.TryLoad(CampScene3D.CampfireModel).Primitives)
            if (!primitive.AlphaBlend && primitive.Indices.Length >= 3)
                return true;
        return false;
    }

    internal bool DrewCampfire(int id) => m_drawnCampfires.Contains(id);

    private void DrawInstance(GL gl, in Stage1Instance instance, bool blendPass)
    {
        var model = m_models.TryLoad(Stage1Environment3D.ModelPath(instance.Kind));
        if (model == null)
            return;
        gl.Uniform1(m_locs.Yaw, Stage1Environment3D.PropYaw(instance));
        var ground = instance.Kind is Stage1PropKind.WildernessGround or Stage1PropKind.VillageGround or Stage1PropKind.Ledge;
        gl.Uniform1(m_locs.Backdrop, instance.Kind is Stage1PropKind.WildernessGround or Stage1PropKind.VillageGround ? 1f : 0f);
        gl.Uniform1(m_locs.ArcadeFloor, ground && ArcadeFloorMaps.Stage1Ready ? 1f : 0f);
        gl.Uniform3(m_locs.Instance, instance.X, instance.Z, instance.Y);
        gl.Uniform1(m_locs.Scale, Stage1Environment3D.ArcadeUnitsPerMeter * instance.Scale);
        gl.Uniform1(m_locs.ScaleZ, instance.ScaleZ);
        foreach (var primitive in model.Primitives)
        {
            if (primitive.AlphaBlend != blendPass)
                continue;
            BindMaterial(gl, primitive);
            var mesh = Mesh(gl, primitive, skinned: false);
            gl.BindVertexArray(mesh.Vao);
            unsafe
            {
                gl.DrawElements(PrimitiveType.Triangles, (uint)mesh.IndexCount, DrawElementsType.UnsignedInt, null);
            }
        }
        gl.Uniform1(m_locs.ArcadeFloor, 0f);
    }

    private void BindFloorMaps(GL gl, GltfTexture albedo, GltfTexture normal, GltfTexture roughness)
    {
        gl.Uniform1(m_locs.HasTexture, 1f);
        gl.Uniform1(m_locs.NormalScale, 0.85f);
        gl.Uniform1(m_locs.MetallicFactor, 0f);
        gl.Uniform1(m_locs.RoughnessFactor, 1f);
        gl.Uniform1(m_locs.HasEmissive, 0f);
        gl.Uniform1(m_locs.ArcadeFloor, 1f);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(albedo, true));
        gl.Uniform1(m_locs.Albedo, 0);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(normal, false));
        gl.Uniform1(m_locs.NormalMap, 1);
        gl.ActiveTexture(TextureUnit.Texture2);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(roughness, false));
        gl.Uniform1(m_locs.MetalRough, 2);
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

    private void SetUniforms(GL gl, SceneSnapshot snapshot, LightingRig lighting, bool stage1)
    {
        gl.Uniform1(m_locs.Skin, 0f);
        gl.Uniform1(m_locs.WorldAlpha, stage1 ? 0f : 1f);
        gl.Uniform1(m_locs.HasShadow, stage1 && m_device.ShadowFramebuffer != 0 && m_device.Quality != Live3DQuality.Low ? 1f : 0f);
        gl.Uniform1(m_locs.Time, (snapshot.TickCount % 36000) / 60f);
        gl.Uniform1(m_locs.FloorY, WorldFloorY);
        Live3DRenderer.SetShadowTransform(gl, m_locs.WorldToShadow, snapshot, lighting);
        gl.Uniform2(m_locs.Camera, (float)snapshot.CameraX, (float)snapshot.CameraY);
        gl.Uniform2(m_locs.Shake, snapshot.SceneShake.X, snapshot.SceneShake.Y);
        if (lighting != null)
        {
            var stage = lighting.Stage;
            gl.Uniform3(m_locs.SunDir, stage.SunX, stage.SunY, -stage.SunZ);
            gl.Uniform3(m_locs.SunColor, stage.SunR, stage.SunG, stage.SunB);
            gl.Uniform3(m_locs.Ambient, stage.AmbientR, stage.AmbientG, stage.AmbientB);
            gl.Uniform3(m_locs.RimColor, stage.RimR, stage.RimG, stage.RimB);
            gl.Uniform1(m_locs.RimStrength, stage.RimStrength);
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
        {
            var stage = Live3DShading.Fallback;
            gl.Uniform3(m_locs.SunDir, stage.SunX, stage.SunY, -stage.SunZ);
            gl.Uniform3(m_locs.SunColor, stage.SunR, stage.SunG, stage.SunB);
            gl.Uniform3(m_locs.Ambient, stage.AmbientR, stage.AmbientG, stage.AmbientB);
            gl.Uniform3(m_locs.RimColor, stage.RimR, stage.RimG, stage.RimB);
            gl.Uniform1(m_locs.RimStrength, stage.RimStrength);
            gl.Uniform1(m_locs.PointCount, 0);
        }
    }

    private void DrawCliff(GL gl)
    {
        gl.Uniform1(m_locs.Backdrop, 0f);
        if (m_cliffTop.IndexCount <= 0 && m_cliffFaces.IndexCount <= 0)
            return;
        var village = m_models.TryLoad("environment/stage1/stage1_ground_village.glb");
        GltfPrimitive topMat = village?.Primitives.Count > 0 ? village.Primitives[0] : null;
        GltfPrimitive faceMat = village != null && village.Primitives.Count > 1 ? village.Primitives[1] : topMat;
        gl.Uniform1(m_locs.Cliff, 1f);
        gl.Uniform1(m_locs.Yaw, 0f);
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform3(m_locs.Instance, 0f, 0f, 0f);
        gl.Uniform1(m_locs.Scale, 1f);
        gl.Uniform1(m_locs.ScaleZ, 1f);
        if (m_cliffTop.IndexCount > 0)
        {
            if (ArcadeFloorMaps.Stage1Ready)
                BindFloorMaps(gl, ArcadeFloorMaps.BridgeAlbedo, ArcadeFloorMaps.BridgeNormal, ArcadeFloorMaps.BridgeRoughness);
            else if (topMat != null)
                BindMaterial(gl, topMat);
            gl.Uniform4(m_locs.BaseColor, 1.05f, 1.00f, 0.92f, 1f);
            gl.BindVertexArray(m_cliffTop.Vao);
            unsafe
            {
                gl.DrawElements(PrimitiveType.Triangles, (uint)m_cliffTop.IndexCount, DrawElementsType.UnsignedInt, null);
            }
        }
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Uniform1(m_locs.ArcadeFloor, 0f);
        var drewRocks = DrawCliffRocks(gl);
        if (m_cliffFaces.IndexCount > 0)
        {
            gl.Uniform1(m_locs.Cliff, 1f);
            gl.Uniform1(m_locs.Yaw, 0f);
            gl.Uniform1(m_locs.ClipEnable, 0f);
            gl.Uniform1(m_locs.CliffBias, drewRocks ? -4f : 0f);
            if (ArcadeFloorMaps.Stage1Ready)
                BindFloorMaps(gl, ArcadeFloorMaps.CliffAlbedo, ArcadeFloorMaps.CliffNormal, ArcadeFloorMaps.CliffRoughness);
            else if (faceMat != null)
                BindMaterial(gl, faceMat);
            gl.Uniform1(m_locs.HasTexture, ArcadeFloorMaps.Stage1Ready || faceMat != null ? 1f : 0f);
            gl.Uniform4(m_locs.BaseColor, drewRocks ? 0.42f : 0.62f, drewRocks ? 0.36f : 0.58f, drewRocks ? 0.30f : 0.52f, 1f);
            gl.BindVertexArray(m_cliffFaces.Vao);
            unsafe
            {
                gl.DrawElements(PrimitiveType.Triangles, (uint)m_cliffFaces.IndexCount, DrawElementsType.UnsignedInt, null);
            }
            gl.Uniform1(m_locs.Cliff, 0f);
            gl.Uniform1(m_locs.CliffBias, 0f);
        }
        gl.Uniform1(m_locs.Yaw, 0f);
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform1(m_locs.ArcadeFloor, 0f);
        gl.Uniform4(m_locs.BaseColor, 1f, 1f, 1f, 1f);
    }

    private bool DrawCliffRocks(GL gl)
    {
        var wall = m_models.TryLoad(Stage1CliffRocks.WallModel);
        var end = m_models.TryLoad(Stage1CliffRocks.EndModel);
        if (wall == null || end == null)
            return false;
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Uniform1(m_locs.Scale, Stage1Environment3D.ArcadeUnitsPerMeter);
        gl.Uniform1(m_locs.ScaleZ, 1f);
        gl.Uniform1(m_locs.ClipEnable, 1f);
        foreach (var rock in Stage1CliffRocks.Instances)
        {
            if (rock.ClipMaxX < m_progress - 10 || rock.ClipMinX > m_progress + ArcadeData.Width + 10)
                continue;
            var model = rock.Model == Stage1CliffRocks.EndModel ? end : wall;
            gl.Uniform3(m_locs.Instance, rock.X, rock.Z, rock.Y);
            gl.Uniform1(m_locs.Yaw, rock.Yaw);
            gl.Uniform4(m_locs.ClipXz, rock.ClipMinX, rock.ClipMaxX, rock.ClipMinZ, rock.ClipMaxZ);
            foreach (var primitive in model.Primitives)
            {
                if (primitive.AlphaBlend)
                    continue;
                BindMaterial(gl, primitive);
                gl.Uniform3(m_locs.EmissiveFactor, 0f, 0f, 0f);
                gl.Uniform1(m_locs.HasEmissive, 0f);
                var mesh = Mesh(gl, primitive, skinned: false);
                gl.BindVertexArray(mesh.Vao);
                unsafe
                {
                    gl.DrawElements(PrimitiveType.Triangles, (uint)mesh.IndexCount, DrawElementsType.UnsignedInt, null);
                }
            }
        }
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform1(m_locs.Yaw, 0f);
        return true;
    }

    internal bool CanDrawRuneChest()
    {
        var model = m_models.IsLoaded(RunePuzzleDirector.ModelPath)
            ? m_models.TryLoad(RunePuzzleDirector.ModelPath)
            : m_models.TryLoad(RunePuzzleDirector.ModelPath);
        if (model == null || !model.Skinned)
            return false;
        foreach (var primitive in model.Primitives)
            if (!primitive.AlphaBlend && primitive.Indices.Length >= 3)
                return true;
        return false;
    }

    private void DrawRuneChest(GL gl, RuneChestSnapshot chest)
    {
        var model = m_models.TryLoad(RunePuzzleDirector.ModelPath);
        if (model == null || !model.Skinned)
            return;
        if (!ReferenceEquals(m_chestModel, model) || m_chestPose == null)
        {
            m_chestModel = model;
            m_chestPose = new RuneChestAnimator(model);
        }
        m_chestPose.Apply(chest.Clip ?? RunePuzzleDirector.ClosedClip, chest.ClipTime);
        if (!m_chestBounds.TryGetValue(model, out var bounds))
        {
            MeshBounds(model, out var min, out var max);
            m_chestBounds[model] = bounds = (min, max);
        }
        var (minY, maxY) = bounds;
        var meshHeight = Math.Max(0.05f, maxY - minY);
        var scale = RunePuzzleDirector.HeightArcade / meshHeight;
        var sitY = chest.Ground > 3840 && chest.Ground < 5248 ? chest.Ground : Stage1Environment3D.FloorY;
        var originY = (float)(sitY - Stage1Environment3D.PickupDepthBias * RunePuzzleDirector.RenderScale) + minY * scale;
        var pulse = chest.Solved ? 0.22f : 0.55f + 0.25f * MathF.Sin(chest.Tick * 0.12f);
        if (chest.Birthday && !chest.Solved)
            pulse += 0.2f;
        if (chest.Burst)
        {
            var t = chest.OpenTicks / (float)RunePuzzleDirector.OpenDurationTicks;
            pulse = 0.85f + 0.45f * (1f - t);
        }
        UploadChestBones(gl, m_chestPose.Bones());
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Uniform1(m_locs.Backdrop, 0f);
        gl.Uniform1(m_locs.ArcadeFloor, 0f);
        gl.Uniform1(m_locs.Yaw, 0.35f);
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform1(m_locs.Skin, 1f);
        gl.Uniform3(m_locs.Instance, (float)chest.X, (float)chest.Z, originY);
        gl.Uniform1(m_locs.Scale, scale);
        gl.Uniform1(m_locs.ScaleZ, 1f);
        foreach (var primitive in model.Primitives)
        {
            if (primitive.AlphaBlend || primitive.Indices.Length < 3)
                continue;
            BindMaterial(gl, primitive);
            gl.Uniform1(m_locs.HasEmissive, 1f);
            gl.Uniform3(m_locs.EmissiveFactor, 0.18f * pulse, 0.12f * pulse, 0.03f * pulse);
            gl.Uniform1(m_locs.EmissiveStrength, chest.Burst ? 0.85f : chest.Solved ? 0.22f : 0.35f);
            var mesh = Mesh(gl, primitive, skinned: true);
            gl.BindVertexArray(mesh.Vao);
            unsafe
            {
                gl.DrawElements(PrimitiveType.Triangles, (uint)mesh.IndexCount, DrawElementsType.UnsignedInt, null);
            }
        }
        gl.Uniform1(m_locs.Skin, 0f);
        gl.Uniform1(m_locs.Yaw, 0f);
    }

    private void UploadChestBones(GL gl, IReadOnlyList<Matrix4x4> bones)
    {
        var count = Math.Min(MaxChestBones, bones?.Count ?? 0);
        for (var i = 0; i < MaxChestBones; i++)
        {
            var o = i * 16;
            if (i < count)
            {
                var m = bones[i];
                m_boneFloats[o] = m.M11; m_boneFloats[o + 1] = m.M12; m_boneFloats[o + 2] = m.M13; m_boneFloats[o + 3] = m.M14;
                m_boneFloats[o + 4] = m.M21; m_boneFloats[o + 5] = m.M22; m_boneFloats[o + 6] = m.M23; m_boneFloats[o + 7] = m.M24;
                m_boneFloats[o + 8] = m.M31; m_boneFloats[o + 9] = m.M32; m_boneFloats[o + 10] = m.M33; m_boneFloats[o + 11] = m.M34;
                m_boneFloats[o + 12] = m.M41; m_boneFloats[o + 13] = m.M42; m_boneFloats[o + 14] = m.M43; m_boneFloats[o + 15] = m.M44;
            }
            else
            {
                m_boneFloats[o] = 1; m_boneFloats[o + 1] = 0; m_boneFloats[o + 2] = 0; m_boneFloats[o + 3] = 0;
                m_boneFloats[o + 4] = 0; m_boneFloats[o + 5] = 1; m_boneFloats[o + 6] = 0; m_boneFloats[o + 7] = 0;
                m_boneFloats[o + 8] = 0; m_boneFloats[o + 9] = 0; m_boneFloats[o + 10] = 1; m_boneFloats[o + 11] = 0;
                m_boneFloats[o + 12] = 0; m_boneFloats[o + 13] = 0; m_boneFloats[o + 14] = 0; m_boneFloats[o + 15] = 1;
            }
        }
        gl.BindBuffer(BufferTargetARB.UniformBuffer, m_boneUbo);
        unsafe
        {
            fixed (float* ptr = m_boneFloats)
                gl.BufferSubData(BufferTargetARB.UniformBuffer, 0, (nuint)(m_boneFloats.Length * sizeof(float)), ptr);
        }
        gl.BindBufferBase(BufferTargetARB.UniformBuffer, 1, m_boneUbo);
    }

    private void DrawPickup(GL gl, PickupSnapshot actor)
    {
        var model = m_models.TryLoad(Stage1Environment3D.PickupModel(actor.Kind));
        if (model == null)
            return;
        if (!m_pickupBounds.TryGetValue(model, out var bounds))
        {
            MeshBounds(model, out var min, out var max);
            m_pickupBounds[model] = bounds = (min, max);
        }
        var (minY, maxY) = bounds;
        var meshHeight = Math.Max(0.05f, maxY - minY);
        var scale = Stage1Environment3D.PickupHeight(actor.Kind) / meshHeight;
        var ground = actor.Ground;
        var sitY = Math.Min(actor.Y, ground > 3840 && ground < 5248 ? ground : Stage1Environment3D.FloorY);
        var originY = (float)(sitY - Stage1Environment3D.PickupDepthBias) + minY * scale;
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Uniform1(m_locs.Yaw, 0f);
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform3(m_locs.Instance, (float)actor.X, (float)actor.Z, originY);
        gl.Uniform1(m_locs.Scale, scale);
        gl.Uniform1(m_locs.ScaleZ, 1f);
        foreach (var primitive in model.Primitives)
        {
            if (primitive.AlphaBlend || primitive.Indices.Length < 3)
                continue;
            m_drawnPickups.Add(actor.Id);
            BindMaterial(gl, primitive);
            if (actor.Kind != ActorKind.Food)
            {
                gl.Uniform1(m_locs.HasEmissive, 1f);
                gl.Uniform3(m_locs.EmissiveFactor, 0.12f, 0.28f, 0.72f);
                gl.Uniform1(m_locs.EmissiveStrength, 0.85f);
            }
            var mesh = Mesh(gl, primitive, skinned: false);
            gl.BindVertexArray(mesh.Vao);
            unsafe
            {
                gl.DrawElements(PrimitiveType.Triangles, (uint)mesh.IndexCount, DrawElementsType.UnsignedInt, null);
            }
        }
    }

    private void DrawCampfire(GL gl, CampfireSnapshot fire, int tick)
    {
        var model = m_models.TryLoad(CampScene3D.CampfireModel);
        if (model == null)
            return;
        if (!m_campfireBounds.TryGetValue(model, out var bounds))
        {
            FullMeshBounds(model, out bounds);
            m_campfireBounds[model] = bounds;
        }
        var meshHeight = Math.Max(0.05f, bounds.MaxY - bounds.MinY);
        var scale = CampScene3D.CampfireHeightArcade / meshHeight;
        var sitY = fire.Ground > 3840 && fire.Ground < 5248 ? fire.Ground : fire.Y;
        var originY = (float)(sitY - CampScene3D.CampfireDepthBias) + bounds.MinY * scale;
        var flicker = 0.78f + 0.22f * MathF.Sin(tick * 0.37f + fire.Id * 1.7f);
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Uniform1(m_locs.Yaw, 0.35f);
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform3(m_locs.Instance, (float)fire.X, (float)fire.Z, originY);
        gl.Uniform1(m_locs.Scale, scale);
        gl.Uniform1(m_locs.ScaleZ, 1f);
        foreach (var primitive in model.Primitives)
        {
            if (primitive.AlphaBlend || primitive.Indices.Length < 3)
                continue;
            m_drawnCampfires.Add(fire.Id);
            BindMaterial(gl, primitive);
            gl.Uniform1(m_locs.HasEmissive, 1f);
            gl.Uniform3(m_locs.EmissiveFactor, 0.22f * flicker, 0.09f * flicker, 0.02f * flicker);
            gl.Uniform1(m_locs.EmissiveStrength, 0.95f * flicker);
            var mesh = Mesh(gl, primitive, skinned: false);
            gl.BindVertexArray(mesh.Vao);
            unsafe
            {
                gl.DrawElements(PrimitiveType.Triangles, (uint)mesh.IndexCount, DrawElementsType.UnsignedInt, null);
            }
        }
        gl.Uniform1(m_locs.Yaw, 0f);
    }

    private static void FullMeshBounds(GltfModel model,
        out (float MinX, float MaxX, float MinY, float MaxY, float MinZ, float MaxZ) bounds)
    {
        var minX = float.PositiveInfinity;
        var maxX = float.NegativeInfinity;
        var minY = float.PositiveInfinity;
        var maxY = float.NegativeInfinity;
        var minZ = float.PositiveInfinity;
        var maxZ = float.NegativeInfinity;
        foreach (var primitive in model.Primitives)
        {
            for (var i = 0; i < primitive.Positions.Length; i += 3)
            {
                minX = Math.Min(minX, primitive.Positions[i]);
                maxX = Math.Max(maxX, primitive.Positions[i]);
                minY = Math.Min(minY, primitive.Positions[i + 1]);
                maxY = Math.Max(maxY, primitive.Positions[i + 1]);
                minZ = Math.Min(minZ, primitive.Positions[i + 2]);
                maxZ = Math.Max(maxZ, primitive.Positions[i + 2]);
            }
        }
        if (float.IsInfinity(minY))
        {
            minX = minY = minZ = 0;
            maxX = maxY = maxZ = 1;
        }
        bounds = (minX, maxX, minY, maxY, minZ, maxZ);
    }

    private static void MeshBounds(GltfModel model, out float minY, out float maxY)
    {
        minY = float.PositiveInfinity;
        maxY = float.NegativeInfinity;
        foreach (var primitive in model.Primitives)
        {
            for (var i = 1; i < primitive.Positions.Length; i += 3)
            {
                minY = Math.Min(minY, primitive.Positions[i]);
                maxY = Math.Max(maxY, primitive.Positions[i]);
            }
        }
        if (float.IsInfinity(minY))
        {
            minY = 0;
            maxY = 1;
        }
    }

    private GpuMesh UploadMesh(GL gl, Stage1CliffMesh.Mesh mesh)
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
            fixed (uint* ptr = mesh.Indices)
                gl.BufferData(BufferTargetARB.ElementArrayBuffer, (nuint)(mesh.Indices.Length * sizeof(uint)), ptr, BufferUsageARB.StaticDraw);
        }
        return new GpuMesh(vao, vbo, ebo, mesh.Indices.Length);
    }

    private GpuMesh Mesh(GL gl, GltfPrimitive primitive, bool skinned)
    {
        if (m_meshes.TryGetValue(primitive, out var cached))
            return cached;
        var count = primitive.Positions.Length / 3;
        var stride = skinned ? 16 : 8;
        var packed = new float[count * stride];
        for (var i = 0; i < count; i++)
        {
            packed[i * stride] = primitive.Positions[i * 3];
            packed[i * stride + 1] = primitive.Positions[i * 3 + 1];
            packed[i * stride + 2] = primitive.Positions[i * 3 + 2];
            packed[i * stride + 3] = primitive.Normals[i * 3];
            packed[i * stride + 4] = primitive.Normals[i * 3 + 1];
            packed[i * stride + 5] = primitive.Normals[i * 3 + 2];
            packed[i * stride + 6] = primitive.Uvs != null && primitive.Uvs.Length > i * 2 + 1 ? primitive.Uvs[i * 2] : 0;
            packed[i * stride + 7] = primitive.Uvs != null && primitive.Uvs.Length > i * 2 + 1 ? primitive.Uvs[i * 2 + 1] : 0;
            if (!skinned)
                continue;
            packed[i * stride + 8] = primitive.Joints != null ? primitive.Joints[i * 4] : 0;
            packed[i * stride + 9] = primitive.Joints != null ? primitive.Joints[i * 4 + 1] : 0;
            packed[i * stride + 10] = primitive.Joints != null ? primitive.Joints[i * 4 + 2] : 0;
            packed[i * stride + 11] = primitive.Joints != null ? primitive.Joints[i * 4 + 3] : 0;
            packed[i * stride + 12] = primitive.Weights != null ? primitive.Weights[i * 4] : 1;
            packed[i * stride + 13] = primitive.Weights != null ? primitive.Weights[i * 4 + 1] : 0;
            packed[i * stride + 14] = primitive.Weights != null ? primitive.Weights[i * 4 + 2] : 0;
            packed[i * stride + 15] = primitive.Weights != null ? primitive.Weights[i * 4 + 3] : 0;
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
            gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, (uint)(stride * sizeof(float)), (void*)0);
            gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, (uint)(stride * sizeof(float)), (void*)(3 * sizeof(float)));
            gl.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, (uint)(stride * sizeof(float)), (void*)(6 * sizeof(float)));
            if (skinned)
            {
                gl.EnableVertexAttribArray(3);
                gl.EnableVertexAttribArray(4);
                gl.VertexAttribPointer(3, 4, VertexAttribPointerType.Float, false, (uint)(stride * sizeof(float)), (void*)(8 * sizeof(float)));
                gl.VertexAttribPointer(4, 4, VertexAttribPointerType.Float, false, (uint)(stride * sizeof(float)), (void*)(12 * sizeof(float)));
            }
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
            m_device.Gl.DeleteBuffer(m_boneUbo);
            if (m_cliffTop.Vao != 0)
            {
                m_device.Gl.DeleteBuffer(m_cliffTop.Vbo);
                m_device.Gl.DeleteBuffer(m_cliffTop.Ebo);
                m_device.Gl.DeleteVertexArray(m_cliffTop.Vao);
            }
            if (m_cliffFaces.Vao != 0)
            {
                m_device.Gl.DeleteBuffer(m_cliffFaces.Vbo);
                m_device.Gl.DeleteBuffer(m_cliffFaces.Ebo);
                m_device.Gl.DeleteVertexArray(m_cliffFaces.Vao);
            }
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
        public readonly int Instance, Scale, ScaleZ, Camera, Shake, Cliff, CliffBias, Yaw, ClipEnable, ClipXz, FloorY, CampFlatten, Skin;
        public readonly int BaseColor, HasTexture, NormalScale, MetallicFactor, RoughnessFactor;
        public readonly int EmissiveFactor, EmissiveStrength, HasEmissive, HasEmissiveMap, AlphaBlend;
        public readonly int Albedo, NormalMap, MetalRough, ShadowMap, HasShadow, EmissiveMap, ArcadeFloor;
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
            FloorY = gl.GetUniformLocation(program, "uFloorY");
            ClipEnable = gl.GetUniformLocation(program, "uClipEnable");
            CampFlatten = gl.GetUniformLocation(program, "uCampFlatten");
            Skin = gl.GetUniformLocation(program, "uSkin");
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

        public static EnvLocs Capture(GL gl, uint program) => new(gl, program);
    }

    internal const string VertexSource = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNrm;
        layout(location = 2) in vec2 aUv;
        layout(location = 3) in vec4 aJoints;
        layout(location = 4) in vec4 aWeights;
        uniform vec3 uInstance;
        uniform float uScale;
        uniform float uScaleZ;
        uniform vec2 uCamera;
        uniform vec2 uShake;
        uniform mat4 uWorldToShadow;
        uniform float uTime;
        uniform float uAlphaBlend;
        uniform float uCliff;
        uniform float uCliffBias;
        uniform float uBackdrop;
        uniform float uYaw;
        uniform float uFloorY;
        uniform float uCampFlatten;
        uniform float uSkin;
        layout(std140) uniform BoneBlock {
            mat4 uBones[8];
        };
        out vec3 vNrm;
        out vec3 vWorld;
        out vec3 vLocal;
        out vec2 vUv;
        out vec4 vShadow;
        void main() {
            vUv = aUv;
            vec3 pos = aPos;
            vec3 nrm = aNrm;
            if (uSkin > 0.5) {
                mat4 m = aWeights.x * uBones[int(aJoints.x)]
                       + aWeights.y * uBones[int(aJoints.y)]
                       + aWeights.z * uBones[int(aJoints.z)]
                       + aWeights.w * uBones[int(aJoints.w)];
                pos = (m * vec4(aPos, 1.0)).xyz;
                nrm = mat3(m) * aNrm;
            }
            float c = cos(uYaw);
            float s = sin(uYaw);
            float lx = pos.x * c + pos.z * s;
            float lz = -pos.x * s + pos.z * c;
            float mx = lx * uScale;
            float my = pos.y * uScale;
            // Lower only the distant rim of the ground kit. Keep the walk surface and ledges fixed.
            if (uBackdrop > 0.5 && my > 8.0)
                my = 8.0 + (my - 8.0) * 0.49;
            if (uCampFlatten > 0.5 && uBackdrop > 0.5)
            {
                // Keep the dirt nearly flat in the clearing, and shorten the back wall so night sky reads.
                if (my < 12.0)
                    my = min(my, 5.4);
                else
                    my = 8.0 + (my - 8.0) * 0.22;
            }
            float mz = lz * uScale * uScaleZ;
            if (uAlphaBlend > 0.5) {
                float phase = uTime * 5.3 + uInstance.x * 0.17 + my * 0.12;
                mx += (sin(phase) + 0.4 * sin(phase * 2.13)) * min(abs(my) * 0.055, 2.0);
                my *= 1.0 + 0.045 * sin(phase * 1.47);
            }
            float arcadeX = uInstance.x + mx;
            float arcadeZ = uInstance.y + mz;
            float arcadeY = uInstance.z - my;
            if (uCliff > 0.5) {
                arcadeX = pos.x;
                arcadeZ = pos.z + uCliffBias;
                arcadeY = uFloorY - pos.y;
                my = pos.y;
            }
            float dz0 = arcadeZ - 4096.0;
            float sx = arcadeX - 4096.0 + uCamera.x + 8.0 + uShake.x;
            float sy = dz0 - floor(dz0 / 4.0) + arcadeY - 4096.0 + uCamera.y + uShake.y;
            float t = clamp((arcadeZ - 3840.0) / 1408.0, 0.0, 1.0);
            float ndcZ = 1.0 - t * 2.0;
            gl_Position = vec4(sx / 160.0 - 1.0, 1.0 - sy / 112.0, ndcZ, 1.0);
            vNrm = vec3(nrm.x * c + nrm.z * s, nrm.y, -nrm.x * s + nrm.z * c);
            vWorld = vec3(arcadeX, uFloorY - arcadeY, arcadeZ);
            vLocal = vec3(mx, my, mz);
            vShadow = uWorldToShadow * vec4(vWorld, 1.0);
        }
        """;

    internal const string FragmentSource = """
        in vec3 vNrm;
        in vec3 vWorld;
        in vec3 vLocal;
        in vec2 vUv;
        in vec4 vShadow;
        uniform vec4 uBaseColor;
        uniform float uWorldAlpha;
        uniform float uTime;
        uniform vec3 uSunDir;
        uniform vec3 uSunColor;
        uniform vec3 uAmbient;
        uniform vec3 uRimColor;
        uniform float uRimStrength;
        uniform int uPointCount;
        uniform vec3 uPointPos[12];
        uniform vec3 uPointColor[12];
        uniform float uPointRadius[12];
        uniform float uPointIntensity[12];
        uniform float uHasTexture;
        uniform float uNormalScale;
        uniform float uMetallicFactor;
        uniform float uRoughnessFactor;
        uniform vec3 uEmissiveFactor;
        uniform float uEmissiveStrength;
        uniform float uHasEmissive;
        uniform float uHasEmissiveMap;
        uniform float uAlphaBlend;
        uniform float uHasShadow;
        uniform float uClipEnable;
        uniform float uArcadeFloor;
        uniform vec4 uClipXz;
        uniform sampler2D uAlbedo;
        uniform sampler2D uNormalMap;
        uniform sampler2D uMetalRough;
        uniform sampler2D uShadowMap;
        uniform sampler2D uEmissiveMap;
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
            vec2 texel = 1.0 / vec2(textureSize(uShadowMap, 0));
            for (int y = -1; y <= 1; y++) {
                for (int x = -1; x <= 1; x++) {
                    float depth = texture(uShadowMap, proj.xy + vec2(float(x), float(y)) * texel).r;
                    shadow += (proj.z - bias) > depth ? 0.0 : 1.0;
                }
            }
            return mix(0.32, 1.0, shadow / 9.0);
        }

        void main() {
            if (uClipEnable > 0.5 && (vWorld.x < uClipXz.x || vWorld.x > uClipXz.y || vWorld.z < uClipXz.z || vWorld.z > uClipXz.w))
                discard;
            vec4 albedoSample = uHasTexture > 0.5 ? texture(uAlbedo, vUv) : vec4(1.0);
            float alpha = albedoSample.a * uBaseColor.a;
            if (uAlphaBlend > 0.5 && alpha < 0.08) discard;
            vec3 n = SafeNormalize(vNrm, vec3(0.0, 1.0, 0.0));
            vec3 albedo = albedoSample.rgb * uBaseColor.rgb;
            vec3 nmap = texture(uNormalMap, vUv).rgb;
            n = PerturbNormal(n, vLocal, vUv, nmap, max(uNormalScale, 0.0));
            vec3 mr = texture(uMetalRough, vUv).rgb;
            float roughness = clamp(mr.g * uRoughnessFactor, 0.045, 1.0);
            float metallic = clamp(mr.b * uMetallicFactor, 0.0, 1.0);
            float hemi = clamp(n.y * 0.5 + 0.5, 0.0, 1.0);
            vec3 skyAmbient = uAmbient * vec3(0.78, 0.88, 1.10) + vec3(0.16, 0.20, 0.28);
            vec3 groundAmbient = uAmbient * vec3(0.64, 0.48, 0.32) + vec3(0.12, 0.08, 0.05);
            vec3 irradiance = mix(groundAmbient, skyAmbient, hemi);
            vec3 l = SafeNormalize(uSunDir, vec3(0.0, 0.35, 1.0));
            vec3 view = SafeNormalize(vec3(0.0, 0.18, 1.0), vec3(0.0, 0.0, 1.0));
            float ndotl = max(dot(n, l), 0.0);
            float ndotv = max(dot(n, view), 0.001);
            vec3 h = SafeNormalize(l + view, n);
            float D = DistributionGGX(max(dot(n, h), 0.0), roughness);
            float G = GeometrySchlickGGX(ndotv, roughness) * GeometrySchlickGGX(ndotl, roughness);
            vec3 f0 = mix(vec3(0.04), albedo, metallic);
            vec3 F = FresnelSchlick(max(dot(view, h), 0.0), f0);
            vec3 spec = (D * G * F) / max(4.0 * ndotv * ndotl, 0.001);
            vec3 kd = (1.0 - F) * (1.0 - metallic);
            vec3 diffuse = kd * albedo / 3.14159265;
            float shadow = ShadowPCF(vShadow, ndotl);
            vec3 sun = uSunColor * vec3(1.00, 0.96, 0.90);
            vec3 lit = albedo * irradiance * (1.0 - metallic);
            lit += (diffuse + spec) * sun * ndotl * shadow;
            float rim = pow(max(1.0 - ndotv, 0.0), 3.1) * uRimStrength * 0.22;
            lit += uRimColor * rim;
            vec3 fragArcade = vec3(vWorld.x, 4864.0 - vWorld.y, vWorld.z);
            for (int i = 0; i < 12; i++) {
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
            vec3 emissive = vec3(0.0);
            if (uHasEmissive > 0.5) {
                vec3 emitSample = uHasEmissiveMap > 0.5 ? texture(uEmissiveMap, vUv).rgb : vec3(1.0);
                emissive = emitSample * uEmissiveFactor * max(uEmissiveStrength, 0.0);
            }
            if (uAlphaBlend > 0.5) {
                float phase = uTime * 7.0 + vWorld.x * 0.24 + vWorld.y * 0.16;
                emissive *= 1.08 + 0.16 * sin(phase) + 0.09 * sin(phase * 2.19);
            }
            lit += emissive;
            if (any(isnan(lit)) || any(isinf(lit))) lit = vec3(0.45, 0.38, 0.32);
            if (uArcadeFloor > 0.5) {
                // Keep the hand-painted arcade floor colours. Normals still shade dirt grain, shell cracks and cobbles.
                vec3 painted = pow(clamp(albedo, vec3(0.0), vec3(1.0)), vec3(1.0 / 2.2));
                float relief = clamp(ndotl * shadow, 0.0, 1.0);
                float facing = clamp(n.y * 0.5 + 0.5, 0.0, 1.0);
                float shade = mix(0.92, 1.14, relief) * mix(0.94, 1.04, facing);
                float warmth = smoothstep(0.12, 0.80, uSunColor.r - uSunColor.b);
                vec3 mood = mix(vec3(1.0), vec3(1.12, 0.92, 0.78), warmth);
                lit = painted * shade * mood;
            } else {
                lit = Aces(max(lit, vec3(0.0)) * 0.92);
                lit = pow(max(lit, vec3(0.0)), vec3(1.0 / 2.2));
            }
            float haze = (1.0 - smoothstep(4090.0, 4200.0, vWorld.z)) * 0.17;
            vec3 air = mix(vec3(0.65, 0.75, 0.86), vec3(0.93, 0.61, 0.42), smoothstep(0.7, 1.4, uSunColor.r - uSunColor.b));
            lit = mix(lit, air, haze * (1.0 - uWorldAlpha));
            float outA = uAlphaBlend > 0.5 ? clamp(alpha, 0.0, 1.0) : uWorldAlpha;
            fragColor = vec4(clamp(lit, 0.0, 1.0), outA);
        }
        """;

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
        uniform float uMood;
        uniform float uScroll;
        uniform vec3 uAmbient;
        out vec4 fragColor;
        void main() {
            float y = clamp(vUv.y, 0.0, 1.0);
            vec3 zenithWild = vec3(0.26, 0.52, 0.94);
            vec3 horizonWild = vec3(0.64, 0.76, 0.94);
            vec3 zenithFire = vec3(0.46, 0.30, 0.56);
            vec3 horizonFire = vec3(0.98, 0.64, 0.38);
            vec3 zenith = mix(zenithWild, zenithFire, uMood);
            vec3 horizon = mix(horizonWild, horizonFire, uMood);
            vec3 sky = mix(horizon, zenith, smoothstep(0.76, 1.02, y));
            // Two silhouettes drift at different speeds as the camera follows the party.
            float farX = vUv.x + uScroll * 0.075;
            float nearX = vUv.x + uScroll * 0.19;
            float ridge = 0.854 + 0.035 * sin(farX * 11.0) + 0.017 * sin(farX * 29.0 + 1.7)
                              + 0.008 * sin(farX * 81.0);
            float foothills = 0.815 + 0.025 * sin(nearX * 14.0) + 0.013 * sin(nearX * 43.0 + 0.3);
            vec3 rock = mix(vec3(0.15, 0.25, 0.33), vec3(0.26, 0.13, 0.15), uMood);
            sky = mix(mix(rock, horizon, 0.54), sky, smoothstep(ridge - 0.003, ridge + 0.003, y));
            sky = mix(rock, sky, smoothstep(foothills - 0.003, foothills + 0.003, y));
            float glow = max(0.0, 1.0 - length((vUv - vec2(0.81 - uScroll * 0.022, 0.92)) * vec2(4.4, 6.4)));
            sky += vec3(1.0, 0.68, 0.32) * glow * glow * (0.17 + 0.17 * uMood);
            sky *= 0.86 + 0.22 * length(uAmbient);
            fragColor = vec4(sky, 0.0);
        }
        """;
}
