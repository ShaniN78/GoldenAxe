using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;

namespace GoldenAxe;

/// <summary>Uploads the Stage 3 HeightMap world and draws sky, terrain, sea, kit props, eye and doors.</summary>
internal sealed class Stage3EnvironmentRenderer : IDisposable
{
    private readonly GlDevice m_device;
    private readonly GltfModelCache m_models;
    private readonly Live3DTextures m_textures;
    private readonly Dictionary<GltfPrimitive, GpuMesh> m_meshes = new();
    private readonly Stage3Instance[] m_visible = new Stage3Instance[Stage3Environment3D.MaxInstances];
    private readonly uint m_program;
    private readonly uint m_skyProgram;
    private readonly uint m_waterProgram;
    private readonly uint m_skyVao;
    private readonly int[] m_pointPos = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointColor = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointRadius = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointIntensity = new int[LightingRig.MaxPointLights];
    private readonly Locs m_locs;
    private readonly int m_skyAmbient, m_skyScroll, m_skyBoss, m_skyTown, m_skyCloud;
    private readonly int m_waterCamera, m_waterShake, m_waterTime, m_waterFloor, m_waterBoss;
    private GpuMesh m_dirt, m_openingDirt, m_neck, m_bridge, m_town, m_scenic, m_ledge, m_cliff, m_step, m_rim, m_parapet, m_water, m_stilts, m_towers, m_dressing, m_tavern, m_wood, m_roof, m_tavernDoor, m_tavernTrim, m_barrels, m_alley, m_alleyWall, m_edge, m_rightWall, m_eye, m_lid, m_door, m_hide, m_steps, m_ramp;
    private readonly int m_waterAlbedo;
    private int m_visibleCount;
    private double m_progress;
    private float m_boss;
    private float m_blink;
    private float m_townDoor;
    private float m_bossDoor;
    private int m_tick;
    private bool m_loaded;
    private bool m_disposed;

    public Stage3EnvironmentRenderer(GlDevice device, GltfModelCache models, Live3DTextures textures)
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
        m_skyTown = gl.GetUniformLocation(m_skyProgram, "uTown");
        m_skyCloud = gl.GetUniformLocation(m_skyProgram, "uCloud");
        m_waterCamera = gl.GetUniformLocation(m_waterProgram, "uCamera");
        m_waterShake = gl.GetUniformLocation(m_waterProgram, "uShake");
        m_waterTime = gl.GetUniformLocation(m_waterProgram, "uTime");
        m_waterFloor = gl.GetUniformLocation(m_waterProgram, "uFloorY");
        m_waterBoss = gl.GetUniformLocation(m_waterProgram, "uBoss");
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
            if (m_models.TryLoad(Stage3Environment3D.ShelterModel) == null ||
                m_models.TryLoad(Stage3Environment3D.PalisadeModel) == null ||
                m_models.TryLoad(Stage3Environment3D.CreatureHeadModel) == null ||
                m_models.TryLoad(Stage3Environment3D.BrokenBridgeModel) == null ||
                m_models.TryLoad(Stage3Environment3D.StoneGatehouseModel) == null)
                return false;
            var gl = m_device.Gl;
            m_dirt = UploadMesh(gl, Stage3TerrainMesh.DirtTop);
            m_openingDirt = UploadMesh(gl, Stage3TerrainMesh.OpeningDirt);
            m_neck = UploadMesh(gl, Stage3TerrainMesh.NeckTop);
            m_bridge = UploadMesh(gl, Stage3TerrainMesh.BridgeTop);
            m_town = UploadMesh(gl, Stage3TerrainMesh.TownTop);
            m_scenic = UploadMesh(gl, Stage3TerrainMesh.ScenicBack);
            m_ledge = UploadMesh(gl, Stage3TerrainMesh.BlockedLedge);
            m_cliff = UploadMesh(gl, Stage3TerrainMesh.CliffFaces);
            m_step = UploadMesh(gl, Stage3TerrainMesh.StepFaces);
            m_rim = UploadMesh(gl, Stage3TerrainMesh.ShellRim);
            m_parapet = UploadMesh(gl, Stage3TerrainMesh.TownParapet);
            m_water = UploadMesh(gl, Stage3TerrainMesh.Water);
            m_stilts = UploadMesh(gl, Stage3TerrainMesh.BridgeStilts);
            m_towers = UploadMesh(gl, Stage3TerrainMesh.CastleTowers);
            m_dressing = UploadMesh(gl, Stage3TerrainMesh.TownDressing);
            m_tavern = UploadMesh(gl, Stage3TerrainMesh.TavernBody);
            m_wood = UploadMesh(gl, Stage3TerrainMesh.TownWood);
            m_roof = UploadMesh(gl, Stage3TerrainMesh.TavernRoof);
            m_tavernDoor = UploadMesh(gl, Stage3TerrainMesh.TavernDoor);
            m_tavernTrim = UploadMesh(gl, Stage3TerrainMesh.TavernTrim);
            m_barrels = UploadMesh(gl, Stage3TerrainMesh.Barrels);
            m_alley = UploadMesh(gl, Stage3TerrainMesh.AlleyCurb);
            m_alleyWall = UploadMesh(gl, Stage3TerrainMesh.AlleyWall);
            m_edge = UploadMesh(gl, Stage3TerrainMesh.RightEdge);
            m_rightWall = UploadMesh(gl, Stage3TerrainMesh.RightWall);
            m_eye = UploadMesh(gl, Stage3TerrainMesh.EyeMesh);
            m_lid = UploadMesh(gl, Stage3TerrainMesh.EyelidMesh);
            m_door = UploadMesh(gl, Stage3TerrainMesh.DoorLeaf);
            m_hide = UploadMesh(gl, Stage3TerrainMesh.HideWall);
            m_steps = UploadMesh(gl, Stage3TerrainMesh.WoodenSteps);
            m_ramp = UploadMesh(gl, Stage3TerrainMesh.ShellRamp);
            m_textures.Get(Stage3TerrainTextures.DirtAlbedo, true);
            m_textures.Get(Stage3TerrainTextures.DirtNormal, false);
            m_textures.Get(Stage3TerrainTextures.DirtRough, false);
            m_textures.Get(Stage3TerrainTextures.NeckAlbedo, true);
            m_textures.Get(Stage3TerrainTextures.NeckNormal, false);
            m_textures.Get(Stage3TerrainTextures.NeckRough, false);
            m_textures.Get(Stage3TerrainTextures.CobbleAlbedo, true);
            m_textures.Get(Stage3TerrainTextures.CobbleNormal, false);
            m_textures.Get(Stage3TerrainTextures.CobbleRough, false);
            m_textures.Get(Stage3TerrainTextures.ShellAlbedo, true);
            m_textures.Get(Stage3TerrainTextures.ShellNormal, false);
            m_textures.Get(Stage3TerrainTextures.ShellRough, false);
            m_textures.Get(Stage3TerrainTextures.HideAlbedo, true);
            m_textures.Get(Stage3TerrainTextures.HideNormal, false);
            m_textures.Get(Stage3TerrainTextures.HideRough, false);
            m_loaded = true;
        }
        m_progress = 4096.0 - snapshot.CameraX - 7.0;
        m_visibleCount = Stage3Environment3D.CollectVisible(m_progress, m_visible);
        m_boss = Stage3Environment3D.BossBlend(game);
        m_blink = Stage3Environment3D.TurtleBlink(snapshot.TickCount);
        m_townDoor = Stage3Environment3D.DoorOpen(game, Stage3Environment3D.TownDoorX);
        m_bossDoor = Stage3Environment3D.DoorOpen(game, Stage3Environment3D.BossDoorX);
        m_tick = snapshot.TickCount;
        return Stage3TerrainMesh.HasGeometry;
    }

    public void DrawSky(SceneSnapshot snapshot, Game game)
    {
        var gl = m_device.Gl;
        var mood = Stage3Environment3D.MoodFor(game) ?? Stage3Environment3D.DayMood;
        gl.UseProgram(m_skyProgram);
        gl.Uniform1(m_skyBoss, m_boss);
        gl.Uniform1(m_skyTown, m_progress >= 4880 ? 1f : 0f);
        gl.Uniform1(m_skyScroll, (float)(m_progress - 4096.0) / ArcadeData.Width);
        gl.Uniform3(m_skyAmbient, mood.AmbientR, mood.AmbientG, mood.AmbientB);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(Stage3TerrainTextures.CloudAlbedo, true));
        gl.Uniform1(m_skyCloud, 0);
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
        gl.Uniform1(m_locs.FloorY, Stage3Environment3D.FloorY);
        gl.Uniform1(m_locs.CampFlatten, 0f);
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);

        if (!foreground)
        {
            DrawTerrain(gl);
            DrawWater(gl, snapshot);
            DrawDoors(gl);
        }

        for (var i = 0; i < m_visibleCount; i++)
        {
            if (Stage3Environment3D.IsForeground(m_visible[i]) != foreground)
                continue;
            DrawInstance(gl, m_visible[i]);
        }

        if (!foreground)
            DrawTurtleEye(gl);
    }

    private void DrawTerrain(GL gl)
    {
        DrawTextured(gl, m_dirt, Stage3TerrainTextures.DirtAlbedo, Stage3TerrainTextures.DirtNormal, 1f, 1f, 1f, Stage3TerrainTextures.DirtRough, arcadeFloor: true);
        DrawTextured(gl, m_openingDirt, Stage3TerrainTextures.DirtAlbedo, Stage3TerrainTextures.DirtNormal, 1f, 1f, 1f, Stage3TerrainTextures.DirtRough, arcadeFloor: true);
        DrawTextured(gl, m_scenic, Stage3TerrainTextures.DirtAlbedo, Stage3TerrainTextures.DirtNormal, 0.94f, 0.92f, 0.86f, Stage3TerrainTextures.DirtRough, arcadeFloor: true);
        DrawTextured(gl, m_neck, Stage3TerrainTextures.NeckAlbedo, Stage3TerrainTextures.NeckNormal, 1f, 1f, 1f, Stage3TerrainTextures.NeckRough, arcadeFloor: true);
        DrawTextured(gl, m_bridge, Stage3TerrainTextures.WoodAlbedo, Stage3TerrainTextures.WoodNormal, 1f, 1f, 1f);
        DrawTextured(gl, m_steps, Stage3TerrainTextures.WoodAlbedo, Stage3TerrainTextures.WoodNormal, 1.08f, 0.92f, 0.70f);
        DrawTextured(gl, m_town, Stage3TerrainTextures.CobbleAlbedo, Stage3TerrainTextures.CobbleNormal, 1f, 1f, 1f, Stage3TerrainTextures.CobbleRough, arcadeFloor: true);
        DrawTextured(gl, m_rim, Stage3TerrainTextures.ShellAlbedo, Stage3TerrainTextures.ShellNormal, 1.02f, 1.02f, 1.00f, Stage3TerrainTextures.ShellRough, arcadeFloor: true);
        DrawTextured(gl, m_ledge, Stage3TerrainTextures.ShellAlbedo, Stage3TerrainTextures.ShellNormal, 1f, 1f, 1f, Stage3TerrainTextures.ShellRough, arcadeFloor: true);
        DrawTextured(gl, m_cliff, Stage3TerrainTextures.NeckAlbedo, Stage3TerrainTextures.NeckNormal, 0.92f, 0.88f, 0.78f, Stage3TerrainTextures.NeckRough, arcadeFloor: true);
        DrawTextured(gl, m_step, Stage3TerrainTextures.CliffAlbedo, Stage3TerrainTextures.CliffNormal, 1.02f, 0.98f, 0.92f);
        gl.Uniform1(m_locs.CliffBias, 3.2f);
        DrawTextured(gl, m_ramp, Stage3TerrainTextures.ShellAlbedo, Stage3TerrainTextures.ShellNormal, 1.08f, 1.10f, 1.06f, Stage3TerrainTextures.ShellRough, arcadeFloor: true);
        gl.Uniform1(m_locs.CliffBias, 0f);
        DrawTextured(gl, m_parapet, Stage3TerrainTextures.CobbleAlbedo, Stage3TerrainTextures.CobbleNormal, 0.92f, 0.92f, 0.94f, Stage3TerrainTextures.CobbleRough, arcadeFloor: true);
        DrawTextured(gl, m_hide, Stage3TerrainTextures.HideAlbedo, Stage3TerrainTextures.HideNormal, 1f, 1f, 1f, Stage3TerrainTextures.HideRough, arcadeFloor: true);
        DrawTextured(gl, m_stilts, Stage3TerrainTextures.WoodAlbedo, Stage3TerrainTextures.WoodNormal, 0.78f, 0.66f, 0.50f);
        if (m_progress >= 4780)
            DrawTextured(gl, m_towers, Stage3TerrainTextures.BrickAlbedo, Stage3TerrainTextures.BrickNormal, 0.58f, 0.46f, 0.74f);
        if (m_progress >= 4860)
        {
            DrawTextured(gl, m_dressing, Stage3TerrainTextures.BrickAlbedo, Stage3TerrainTextures.BrickNormal, 1f, 0.92f, 0.86f);
            DrawTextured(gl, m_tavern, Stage3TerrainTextures.TavernAlbedo, Stage3TerrainTextures.TavernNormal, 1f, 0.96f, 0.90f);
            DrawTextured(gl, m_tavernTrim, Stage3TerrainTextures.BrickAlbedo, Stage3TerrainTextures.BrickNormal, 0.92f, 0.88f, 0.82f);
            DrawTextured(gl, m_wood, Stage3TerrainTextures.WoodAlbedo, Stage3TerrainTextures.WoodNormal, 1.05f, 0.92f, 0.78f);
            DrawTextured(gl, m_roof, Stage3TerrainTextures.ShingleAlbedo, Stage3TerrainTextures.ShingleNormal, 1f, 1f, 1f);
            DrawTextured(gl, m_tavernDoor, Stage3TerrainTextures.RedDoorAlbedo, Stage3TerrainTextures.WoodNormal, 1f, 1f, 1f);
            DrawTextured(gl, m_barrels, Stage3TerrainTextures.BarrelAlbedo, Stage3TerrainTextures.BarrelNormal, 1f, 1f, 1f);
            DrawTextured(gl, m_alley, Stage3TerrainTextures.CobbleAlbedo, Stage3TerrainTextures.CobbleNormal, 0.96f, 0.94f, 0.90f, Stage3TerrainTextures.CobbleRough, arcadeFloor: true);
            DrawTextured(gl, m_alleyWall, Stage3TerrainTextures.DirtAlbedo, Stage3TerrainTextures.DirtNormal, 0.92f, 0.88f, 0.80f, Stage3TerrainTextures.DirtRough, arcadeFloor: true);
            DrawTextured(gl, m_edge, Stage3TerrainTextures.CobbleAlbedo, Stage3TerrainTextures.CobbleNormal, 1f, 1f, 1f, Stage3TerrainTextures.CobbleRough, arcadeFloor: true);
            DrawTextured(gl, m_rightWall, Stage3TerrainTextures.BrickAlbedo, Stage3TerrainTextures.BrickNormal, 1.08f, 1.02f, 0.96f);
        }
    }

    private void DrawTextured(GL gl, GpuMesh mesh, GltfTexture albedo, GltfTexture normal, float r, float g, float b,
        GltfTexture rough = null, bool arcadeFloor = false)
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
        gl.Uniform1(m_locs.ArcadeFloor, arcadeFloor ? 1f : 0f);
        gl.Uniform4(m_locs.BaseColor, r, g, b, 1f);
        gl.Uniform1(m_locs.NormalScale, arcadeFloor ? 1.35f : 1.15f);
        gl.Uniform1(m_locs.MetallicFactor, 0.04f);
        gl.Uniform1(m_locs.RoughnessFactor, 0.82f);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(albedo, true));
        gl.Uniform1(m_locs.Albedo, 0);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(normal, false));
        gl.Uniform1(m_locs.NormalMap, 1);
        gl.ActiveTexture(TextureUnit.Texture2);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(rough ?? GltfTexture.DefaultMetalRough, false));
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
        gl.Uniform1(m_waterFloor, Stage3Environment3D.FloorY);
        gl.Uniform1(m_waterBoss, m_boss);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(Stage3TerrainTextures.WaterAlbedo, true));
        gl.Uniform1(m_waterAlbedo, 0);
        gl.BindVertexArray(m_water.Vao);
        unsafe
        {
            gl.DrawElements(PrimitiveType.Triangles, (uint)m_water.IndexCount, DrawElementsType.UnsignedInt, null);
        }
        gl.UseProgram(m_program);
    }

    private void DrawTurtleEye(GL gl)
    {
        var headY = Stage3Environment3D.HeadOriginY;
        var scale = Stage3Environment3D.ArcadeUnitsPerMeter * Stage3Environment3D.HeadScale;
        DrawLocalMesh(gl, m_eye, Stage3TerrainTextures.EyeAlbedo,
            Stage3Environment3D.HeadX, Stage3Environment3D.HeadZ, headY, scale, 0f);
        var lidDrop = m_blink * 0.22f * scale;
        DrawLocalMesh(gl, m_lid, Stage3TerrainTextures.HideAlbedo,
            Stage3Environment3D.HeadX, Stage3Environment3D.HeadZ, headY + lidDrop, scale, 0f);
    }

    private void DrawDoors(GL gl)
    {
        if (m_townDoor > 0.02f)
            DrawDoorPair(gl, Stage3Environment3D.TownDoorX, Stage3Environment3D.TownDoorZ,
                GroundY(Stage3Environment3D.TownDoorX, Stage3Environment3D.TownDoorZ), 0.52f, m_townDoor);
        if (m_bossDoor > 0.02f)
            DrawDoorPair(gl, Stage3Environment3D.BossDoorX, Stage3Environment3D.BossDoorZ,
                GroundY(Stage3Environment3D.BossDoorX, Stage3Environment3D.BossDoorZ), 0.52f, m_bossDoor);
    }

    private void DrawDoorPair(GL gl, float x, float z, float ground, float gateScale, float open)
    {
        var scale = Stage3Environment3D.ArcadeUnitsPerMeter * gateScale;
        var yaw = open * 1.15f;
        DrawLocalMesh(gl, m_door, Stage3TerrainTextures.DoorAlbedo, x - 0.74f * scale, z + 8f, ground, scale, yaw);
        DrawLocalMesh(gl, m_door, Stage3TerrainTextures.DoorAlbedo, x + 0.02f * scale, z + 8f, ground, scale, MathF.PI - yaw);
    }

    private void DrawLocalMesh(GL gl, GpuMesh mesh, GltfTexture albedo, float x, float z, float y, float scale, float yaw)
    {
        if (mesh.IndexCount <= 0)
            return;
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Uniform1(m_locs.Yaw, yaw);
        gl.Uniform1(m_locs.Backdrop, 0f);
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform3(m_locs.Instance, x, z, y);
        gl.Uniform1(m_locs.Scale, scale);
        gl.Uniform1(m_locs.ScaleZ, 1f);
        gl.Uniform1(m_locs.HasTexture, 1f);
        gl.Uniform1(m_locs.HasEmissive, 0f);
        gl.Uniform4(m_locs.BaseColor, 1f, 1f, 1f, 1f);
        gl.Uniform1(m_locs.NormalScale, 0.4f);
        gl.Uniform1(m_locs.MetallicFactor, 0.04f);
        gl.Uniform1(m_locs.RoughnessFactor, 0.7f);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(albedo, true));
        gl.Uniform1(m_locs.Albedo, 0);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(GltfTexture.FlatNormal, false));
        gl.Uniform1(m_locs.NormalMap, 1);
        gl.ActiveTexture(TextureUnit.Texture2);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(GltfTexture.DefaultMetalRough, false));
        gl.Uniform1(m_locs.MetalRough, 2);
        gl.BindVertexArray(mesh.Vao);
        unsafe
        {
            gl.DrawElements(PrimitiveType.Triangles, (uint)mesh.IndexCount, DrawElementsType.UnsignedInt, null);
        }
        gl.Uniform1(m_locs.Yaw, 0f);
        gl.Uniform1(m_locs.HasTexture, 0f);
    }

    private void DrawInstance(GL gl, in Stage3Instance instance)
    {
        var model = m_models.TryLoad(Stage3Environment3D.ModelPath(instance.Kind));
        if (model == null)
            return;
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Uniform1(m_locs.Yaw, Stage3Environment3D.PropYaw(instance));
        gl.Uniform1(m_locs.Backdrop, 0f);
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform3(m_locs.Instance, instance.X, instance.Z, instance.Y);
        gl.Uniform1(m_locs.Scale, Stage3Environment3D.ArcadeUnitsPerMeter * instance.Scale);
        gl.Uniform1(m_locs.ScaleZ, 1f);
        foreach (var primitive in model.Primitives)
        {
            if (primitive.AlphaBlend || primitive.Indices.Length < 3)
                continue;
            BindMaterial(gl, primitive);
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
        gl.Uniform1(m_locs.FloorY, Stage3Environment3D.FloorY);
        Live3DRenderer.SetShadowTransform(gl, m_locs.WorldToShadow, snapshot, lighting);
        gl.Uniform2(m_locs.Camera, (float)snapshot.CameraX, (float)snapshot.CameraY);
        gl.Uniform2(m_locs.Shake, snapshot.SceneShake.X, snapshot.SceneShake.Y);
        var stage = lighting?.Stage ?? Stage3Environment3D.DayMood;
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

    private static float GroundY(float x, float z)
    {
        var ground = Stage3HeightField.Ground(x, z);
        return Stage3HeightField.IsWalkable(ground) ? ground : Stage3HeightField.ClearingY;
    }

    private GpuMesh UploadMesh(GL gl, Stage3TerrainMesh.Mesh mesh)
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
            foreach (var mesh in new[] { m_dirt, m_openingDirt, m_neck, m_bridge, m_town, m_scenic, m_ledge, m_cliff, m_step, m_rim, m_parapet, m_water, m_stilts, m_towers, m_dressing, m_tavern, m_wood, m_roof, m_tavernDoor, m_tavernTrim, m_barrels, m_alley, m_alleyWall, m_edge, m_rightWall, m_eye, m_lid, m_door, m_hide, m_steps, m_ramp })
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
            RimStrength = gl.GetUniformLocation(program, RimStrengthName);
            PointCount = gl.GetUniformLocation(program, "uPointCount");
        }

        private const string RimStrengthName = "uRimStrength";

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
        uniform float uTown;
        uniform vec3 uAmbient;
        uniform sampler2D uCloud;
        out vec4 fragColor;
        float TowerMask(float hx, float y, float cx, float ridge, float height, float halfW) {
            float dx = abs(hx - cx);
            float body = (1.0 - smoothstep(halfW * 0.72, halfW, dx)) * smoothstep(ridge - 0.01, ridge + 0.01, y) * (1.0 - smoothstep(ridge + height - 0.012, ridge + height, y));
            float cap = (1.0 - smoothstep(halfW * 0.9, halfW * 1.15, dx)) * smoothstep(ridge + height - 0.01, ridge + height, y) * (1.0 - smoothstep(ridge + height + 0.018, ridge + height + 0.03, y));
            float spire = (1.0 - smoothstep(0.0, halfW * 0.22, dx)) * smoothstep(ridge + height + 0.02, ridge + height + 0.035, y) * (1.0 - smoothstep(ridge + height + 0.07, ridge + height + 0.095, y));
            return clamp(max(body, max(cap, spire)), 0.0, 1.0);
        }
        void main() {
            float y = clamp(vUv.y, 0.0, 1.0);
            vec3 zenithDay = vec3(0.42, 0.64, 1.00);
            vec3 horizonDay = vec3(0.72, 0.84, 0.98);
            vec3 zenithBoss = vec3(0.86, 0.48, 0.42);
            vec3 horizonBoss = vec3(0.98, 0.62, 0.48);
            vec3 zenith = mix(zenithDay, zenithBoss, uBoss);
            vec3 horizon = mix(horizonDay, horizonBoss, uBoss);
            vec3 sky = mix(horizon, zenith, smoothstep(0.38, 1.02, y));
            vec2 cloudUv = vec2(vUv.x * 1.15 + uScroll * 0.08, y * 1.35);
            vec4 cloudSample = texture(uCloud, cloudUv);
            vec4 cloudSample2 = texture(uCloud, cloudUv * 1.7 + vec2(0.31, 0.17));
            float puff = max(cloudSample.a, cloudSample2.a * 0.65);
            puff *= smoothstep(0.46, 0.58, y) * (1.0 - smoothstep(0.92, 0.995, y));
            vec3 cloudLit = mix(cloudSample.rgb, vec3(1.00, 0.86, 0.76), uBoss * 0.7);
            sky = mix(sky, cloudLit, puff * 0.88);
            float glow = max(0.0, 1.0 - length((vUv - vec2(0.78, 0.86)) * vec2(3.2, 4.6)));
            sky += vec3(1.0, 0.96, 0.88) * glow * glow * 0.10;
            if (uTown > 0.5) {
                float hx = vUv.x + uScroll * 0.03;
                float ridge = 0.50 + 0.018 * sin(hx * 5.4) + 0.010 * sin(hx * 13.0 + 0.7);
                vec3 mountain = mix(vec3(0.36, 0.24, 0.56), vec3(0.52, 0.30, 0.38), uBoss);
                float ridgeMask = 1.0 - smoothstep(ridge - 0.03, ridge + 0.05, y);
                sky = mix(sky, mountain, ridgeMask * 0.88);
                float tower = 0.0;
                tower = max(tower, TowerMask(hx, y, 0.18, ridge, 0.11, 0.028));
                tower = max(tower, TowerMask(hx, y, 0.50, ridge, 0.14, 0.026));
                tower = max(tower, TowerMask(hx, y, 0.80, ridge, 0.10, 0.024));
                sky = mix(sky, mountain * 0.55, tower);
            }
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
            float wave = sin(aPos.x * 0.035 + uTime * 1.7) * 2.2 + cos(aPos.z * 0.041 + uTime * 1.3) * 1.6;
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
        uniform sampler2D uAlbedo;
        out vec4 fragColor;
        void main() {
            vec2 uv = vUv + vec2(uTime * 0.032, uTime * 0.020);
            vec3 tex = texture(uAlbedo, uv).rgb;
            float swell = 0.5 + 0.5 * sin(vWorld.x * 0.028 + vWorld.z * 0.05 + uTime * 1.6);
            vec3 deep = mix(vec3(0.03, 0.08, 0.22), vec3(0.10, 0.08, 0.16), uBoss);
            vec3 crest = mix(vec3(0.08, 0.18, 0.38), vec3(0.22, 0.14, 0.22), uBoss);
            vec3 water = mix(deep, crest, swell) * (0.62 + 0.78 * tex);
            float shimmer = 0.08 * sin(vWorld.x * 0.09 + uTime * 2.4) * sin(vWorld.z * 0.07 - uTime * 1.8);
            water += vec3(0.10, 0.16, 0.22) * max(shimmer, 0.0);
            fragColor = vec4(water, 0.0);
        }
        """;
}
