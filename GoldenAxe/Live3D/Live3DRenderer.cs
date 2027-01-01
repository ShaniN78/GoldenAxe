using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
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
    private readonly Stage1EnvironmentRenderer m_environment;
    private readonly CampEnvironmentRenderer m_camp;
    private readonly Stage2EnvironmentRenderer m_stage2;
    private readonly Stage3EnvironmentRenderer m_stage3;
    private readonly Airstrike3DRenderer m_airstrike;
    private readonly Live3DTextures m_textures;
    private readonly Dictionary<GltfPrimitive, GpuMesh> m_meshes = new();
    private readonly List<DrawItem> m_draws = [];
    private readonly List<List<PosedPrimitive>> m_posed = [];
    private readonly uint m_program;
    private readonly uint m_shadowProgram;
    private readonly uint m_vao;
    private readonly uint m_vbo;
    private readonly uint m_ebo;
    private readonly uint m_boneUbo;
    private readonly int[] m_readback;
    private Game m_game;
    private readonly int[] m_pointPos = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointColor = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointRadius = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointIntensity = new int[LightingRig.MaxPointLights];
    private readonly int m_sunDir, m_sunColor, m_ambient, m_rimColor, m_rimStrength, m_pointCount;
    private readonly ColorLocs m_color;
    private readonly ShadowLocs m_shadow;
    private readonly float[] m_boneFloats = new float[MaxBones * 16];
    private readonly float[] m_blobVerts = new float[22 * 8];
    private float[] m_vertices = new float[32768];
    private bool m_disposed;
    private const int MaxBones = 96;

    public Live3DRenderer(GlDevice device, Assets3DCatalog catalog, GltfModelCache models)
    {
        m_device = device;
        m_catalog = catalog;
        m_models = models;
        m_draw = new Live3DActorDraw(models);
        device.MakeCurrent();
        m_textures = new Live3DTextures(device);
        m_environment = new Stage1EnvironmentRenderer(device, models, m_textures);
        m_camp = new CampEnvironmentRenderer(device, models, m_textures);
        m_stage2 = new Stage2EnvironmentRenderer(device, models, m_textures);
        m_stage3 = new Stage3EnvironmentRenderer(device, models, m_textures);
        m_airstrike = new Airstrike3DRenderer(device, models, m_textures);
        m_readback = new int[GlDevice.Width * GlDevice.Height];
        var gl = device.Gl;
        m_program = device.Compile(device.Header() + SkinPrelude + VertexSource, device.Header() + FragmentSource);
        m_shadowProgram = device.Compile(device.Header() + SkinPrelude + ShadowVertex, device.Header() + ShadowFragment);
        m_vao = gl.GenVertexArray();
        m_vbo = gl.GenBuffer();
        m_ebo = gl.GenBuffer();
        m_boneUbo = gl.GenBuffer();
        gl.BindBuffer(BufferTargetARB.UniformBuffer, m_boneUbo);
        unsafe
        {
            gl.BufferData(BufferTargetARB.UniformBuffer, (nuint)(MaxBones * 16 * sizeof(float)), null, BufferUsageARB.DynamicDraw);
        }
        BindBoneBlock(gl, m_program);
        BindBoneBlock(gl, m_shadowProgram);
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
        m_color = ColorLocs.Capture(gl, m_program);
        m_shadow = ShadowLocs.Capture(gl, m_shadowProgram);
        for (var i = 0; i < MaxBones; i++)
            WriteIdentity(m_boneFloats, i);
    }

    public int[] Readback => m_readback;

    // Stage 1 RGB is opaque scene colour. Its alpha carries visible actor coverage after MSAA.
    public int[] ActorCoverage => m_readback;
    public int OpaquePixels { get; private set; }
    public bool DrewEnvironment { get; private set; }
    internal string LastError { get; private set; }
    internal Action BeforeReadback { get; set; }
    internal bool SkipReadback { get; set; }
    internal bool CanDrawPickup(ActorKind kind) => m_environment.CanDrawPickup(kind);
    internal bool DrewPickup(int id) => m_environment.DrewPickup(id);
    internal bool CanDrawCampfire() => m_environment.CanDrawCampfire();
    internal bool DrewCampfire(int id) => m_environment.DrewCampfire(id);
    internal bool DrewAirstrike => m_airstrike.Drew;
    internal bool CanDrawAirstrike => m_airstrike.CanDraw;

    internal void WarmLoadedModels()
    {
        foreach (var model in m_models.Loaded)
            WarmModel(model);
    }

    internal void WarmModel(GltfModel model)
    {
        m_device.MakeCurrent();
        if (model.Path.StartsWith("environment/camp/", StringComparison.OrdinalIgnoreCase))
        {
            m_camp.WarmModel(model);
            m_environment.WarmModel(model);
            return;
        }
        if (model.Path.StartsWith("environment/stage2/", StringComparison.OrdinalIgnoreCase))
        {
            m_stage2.WarmModel(model);
            if (model.Path.Contains("stage2_bushy_tree", StringComparison.OrdinalIgnoreCase))
                m_stage3.WarmModel(model);
            return;
        }
        if (model.Path.StartsWith("environment/stage3/", StringComparison.OrdinalIgnoreCase))
        {
            m_stage3.WarmModel(model);
            return;
        }
        if (string.Equals(model.Path, Airstrike.ModelPath, StringComparison.OrdinalIgnoreCase))
        {
            m_airstrike.Warm();
            return;
        }
        if (model.Path.StartsWith("environment/", StringComparison.OrdinalIgnoreCase) ||
            model.Path.StartsWith("props/", StringComparison.OrdinalIgnoreCase))
        {
            m_environment.WarmModel(model);
            if (model.Path.Contains("stage1_ground_wilderness", StringComparison.OrdinalIgnoreCase) ||
                model.Path.Contains("stage1_tree_gnarled", StringComparison.OrdinalIgnoreCase) ||
                model.Path.Contains("stage1_boulder_cluster", StringComparison.OrdinalIgnoreCase) ||
                model.Path.Contains("cliff_wall_rock", StringComparison.OrdinalIgnoreCase))
                m_camp.WarmModel(model);
            if (model.Path.Contains("turtle_village_sign", StringComparison.OrdinalIgnoreCase) ||
                model.Path.Contains("stage1_tree_gnarled", StringComparison.OrdinalIgnoreCase) ||
                model.Path.Contains("stage1_boulder_cluster", StringComparison.OrdinalIgnoreCase) ||
                model.Path.Contains("cliff_wall_rock", StringComparison.OrdinalIgnoreCase) ||
                model.Path.Contains("cliff_end_rock", StringComparison.OrdinalIgnoreCase))
                m_stage2.WarmModel(model);
            if (model.Path.Contains("stage1_tree_gnarled", StringComparison.OrdinalIgnoreCase) ||
                model.Path.Contains("stage1_boulder_cluster", StringComparison.OrdinalIgnoreCase) ||
                model.Path.Contains("stage1_fence_post", StringComparison.OrdinalIgnoreCase) ||
                model.Path.Contains("cliff_wall_rock", StringComparison.OrdinalIgnoreCase) ||
                model.Path.Contains("stage2_bushy_tree", StringComparison.OrdinalIgnoreCase))
                m_stage3.WarmModel(model);
            return;
        }
        foreach (var primitive in model.Primitives)
        {
            Mesh(m_device.Gl, primitive, skinned: model.Skinned);
            m_textures.Warm(primitive);
        }
    }

    internal static string FragmentSource => FragmentShader;

    private LightingRig m_lighting;

    public bool TryRender(SceneSnapshot snapshot, Game game, LightingRig lighting = null)
    {
        LastError = null;
        m_lighting = lighting;
        try
        {
            Render(snapshot, game);
            OpaquePixels = DrewEnvironment ? m_readback.Length : ResolveActorInteriors(m_readback);
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.ToString();
            OpaquePixels = 0;
            DrewEnvironment = false;
            return false;
        }
        finally
        {
            m_lighting = null;
        }
    }

    // A subpixel crack between mesh islands can leave a single uncovered sample after
    // MSAA resolve. Repair only isolated pixels inside a complete opaque ring.
    internal static int ResolveActorInteriors(Span<int> pixels)
    {
        const int w = GlDevice.Width;
        const uint opaque = 0xfa000000;
        int count = 0;
        for (var i = 0; i < pixels.Length; i++)
        {
            if ((uint)pixels[i] >= opaque) { count++; continue; }
            if (i <= w || i >= pixels.Length - w - 1 || (uint)pixels[i - 1] < opaque ||
                (uint)pixels[i + 1] < opaque || i % w is 0 or w - 1) continue;
            if ((uint)pixels[i-w-1] < opaque || (uint)pixels[i-w] < opaque || (uint)pixels[i-w+1] < opaque ||
                (uint)pixels[i+w-1] < opaque || (uint)pixels[i+w] < opaque || (uint)pixels[i+w+1] < opaque) continue;
            var a = pixels[i-1];
            var b = pixels[i+1];
            pixels[i] = unchecked((int)0xff000000) | ((a & 0xfefefe) >> 1) + ((b & 0xfefefe) >> 1);
            count++;
        }
        return count;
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
        // A host context may retain clipping or read-only depth state from the window compositor.
        gl.Disable(EnableCap.ScissorTest);
        gl.Disable(EnableCap.StencilTest);
        gl.DepthMask(true);
        gl.BlendEquation(GLEnum.FuncAdd);
        // Low quality draws the ground contact quads before the first skinned mesh.
        gl.BindBufferBase(BufferTargetARB.UniformBuffer, 0, m_boneUbo);
        m_textures.SetQuality(m_device.Quality);
        if (!ReferenceEquals(m_game, game))
        {
            m_game = game;
            m_draw.Reset();
            m_driver.Reset();
        }
        m_draws.Clear();
        m_posed.Clear();
        foreach (var band in Live3DDepth.AssignBands(snapshot.Actors))
        {
            var actor = band.Actor;
            var hero = actor.Kind == ActorKind.Hero ? Game.HeroKeyFromPalette(actor.Palette) : null;
            var binding = m_catalog.TryBind(actor.Kind, actor.Palette, hero);
            if (binding == null)
                continue;
            var model = m_models.TryLoad(binding.Model);
            if (model == null)
                continue;
            var moves = MovesFor(actor, game);
            var driven = m_driver.Drive(actor, moves, snapshot.TickCount);
            var previous = driven.WeightFromPrevious > 0 ? AnimationDriver.ClipName(m_driver.PreviousClip(actor.Id)) : null;
            var clay = binding.StonePalettes.Contains(actor.Palette);
            var stoneAmount = clay ? 1f : Live3DDefeat.StoneAmount(actor, snapshot.TickCount);
            var item = new DrawItem(actor, model, binding, driven.Clip, previous, driven.WeightFromPrevious,
                Live3DDefeat.PoseTime(actor, AnimationDriver.NormalizedTime(actor)),
                m_catalog.TintFor(binding, actor.Palette, clay), stoneAmount, band);
            m_draws.Add(item);
            m_posed.Add(m_draw.Pose(model, binding, actor, item.Clip, item.Time, item.Previous,
                item.PreviousWeight, snapshot.TickCount, stoneAmount > 0.5f, skinOnCpu: false));
        }

        var camp = CampEnvironment3D.IsActive(game) && m_camp.BeginWorld(snapshot, game);
        var stage1 = !camp && Stage1Environment3D.IsActive(snapshot) && m_environment.BeginWorld(snapshot);
        var stage2 = !camp && !stage1 && Stage2Environment3D.IsActive(snapshot) && m_stage2.BeginWorld(snapshot, game);
        var stage3 = !camp && !stage1 && !stage2 && Stage3Environment3D.IsActive(snapshot) && m_stage3.BeginWorld(snapshot, game);
        var world = camp || stage1 || stage2 || stage3;
        m_environment.WorldFloorY = Live3DWorld.FloorY(game, snapshot);
        DrewEnvironment = false;
        UnbindShadowSampler(gl);
        if (m_device.ShadowFramebuffer != 0 && (!world || m_device.Quality != Live3DQuality.Low))
            DrawShadowMap(gl, snapshot, world);

        gl.BindFramebuffer(FramebufferTarget.Framebuffer, m_device.DrawFramebuffer);
        var scaled = world && BeforeReadback != null;
        gl.Viewport(0, 0, scaled ? (uint)m_device.SceneWidth : GlDevice.Width, scaled ? (uint)m_device.SceneHeight : GlDevice.Height);
        gl.ColorMask(true, true, true, true);
        gl.ClearColor(0, 0, 0, 0);
        gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        gl.Enable(EnableCap.DepthTest);
        gl.DepthFunc(DepthFunction.Lequal);
        gl.DepthMask(true);
        gl.Disable(EnableCap.Blend);
        gl.Disable(EnableCap.CullFace);
        gl.Disable(EnableCap.SampleAlphaToCoverage);
        gl.Disable(EnableCap.SampleCoverage);
        if (!m_device.IsGles && m_device.SampleCount > 1)
            gl.Enable(EnableCap.Multisample);

        if (camp)
        {
            m_camp.DrawSky(snapshot, m_lighting);
            m_camp.Draw(snapshot, m_lighting, foreground: false);
            DrewEnvironment = m_camp.Loaded;
        }
        else if (stage1)
        {
            m_environment.DrawSky(snapshot, game);
            m_environment.Draw(snapshot, m_lighting, blendPass: false, foreground: false);
            DrewEnvironment = m_environment.Loaded;
        }
        else if (stage2)
        {
            m_stage2.DrawSky(snapshot, game);
            m_stage2.Draw(snapshot, m_lighting, foreground: false);
            DrewEnvironment = m_stage2.Loaded;
        }
        else if (stage3)
        {
            m_stage3.DrawSky(snapshot, game);
            m_stage3.Draw(snapshot, m_lighting, foreground: false);
            DrewEnvironment = m_stage3.Loaded;
        }

        gl.UseProgram(m_program);
        SetCommonUniforms(gl, snapshot, world, Live3DWorld.FloorY(game, snapshot));
        if (world)
            DrawGroundContacts(gl);
        m_airstrike.DrawShadow(snapshot, game, Live3DWorld.FloorY(game, snapshot));
        gl.UseProgram(m_program);
        SetCommonUniforms(gl, snapshot, world, Live3DWorld.FloorY(game, snapshot));
        for (var i = 0; i < m_draws.Count; i++)
            DrawActor(gl, m_draws[i], m_posed[i], snapshot, shadowPass: false, world);

        if (camp)
        {
            m_camp.Draw(snapshot, m_lighting, foreground: true);
            m_environment.BindWorldUniforms(snapshot, m_lighting, true);
            m_environment.DrawPickups(snapshot, m_lighting, true);
        }
        else if (stage1)
        {
            m_environment.Draw(snapshot, m_lighting, blendPass: false, foreground: true);
            m_environment.DrawPickups(snapshot, m_lighting, stage1);
            m_environment.Draw(snapshot, m_lighting, blendPass: true, foreground: false);
            m_environment.Draw(snapshot, m_lighting, blendPass: true, foreground: true);
        }
        else if (stage2)
        {
            m_stage2.Draw(snapshot, m_lighting, foreground: true);
            m_environment.BindWorldUniforms(snapshot, m_lighting, true);
            m_environment.DrawPickups(snapshot, m_lighting, true);
        }
        else if (stage3)
        {
            m_stage3.Draw(snapshot, m_lighting, foreground: true);
            m_environment.BindWorldUniforms(snapshot, m_lighting, true);
            m_environment.DrawPickups(snapshot, m_lighting, true);
        }
        else
            m_environment.DrawPickups(snapshot, m_lighting, stage1);

        m_airstrike.DrawCraft(snapshot, game, m_lighting, Live3DWorld.FloorY(game, snapshot));

        UnbindShadowSampler(gl);
        if (DrewEnvironment)
        {
            BeforeReadback?.Invoke();
            if (SkipReadback)
                return;
        }
        m_device.ReadBgra(m_readback);
    }

    private void DrawGroundContacts(GL gl)
    {
        // Contact sits behind the feet. Leave the world alpha clear for gameplay masks.
        gl.BindVertexArray(m_vao);
        gl.ColorMask(true, true, true, false);
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
        gl.DepthMask(false);
        gl.Uniform1(m_color.Blob, 2f);
        foreach (var draw in m_draws)
        {
            var actor = draw.Actor;
            if (actor.Mounted)
                continue;
            gl.Uniform3(m_color.Actor, (float)actor.X, (float)actor.Z, (float)actor.Y);
            gl.Uniform1(m_color.Ground, (float)actor.Ground);
            gl.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
        }
        gl.Uniform1(m_color.Blob, 0f);
        gl.DepthMask(true);
        gl.Disable(EnableCap.Blend);
        gl.ColorMask(true, true, true, true);
    }

    private static void UnbindShadowSampler(GL gl)
    {
        gl.ActiveTexture(TextureUnit.Texture3);
        gl.BindTexture(TextureTarget.Texture2D, 0);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, 0);
    }

    private void DrawShadowMap(GL gl, SceneSnapshot snapshot, bool world)
    {
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, m_device.ShadowFramebuffer);
        gl.Viewport(0, 0, GlDevice.ShadowSize, GlDevice.ShadowSize);
        gl.Clear(ClearBufferMask.DepthBufferBit);
        gl.Enable(EnableCap.DepthTest);
        gl.DepthFunc(DepthFunction.Lequal);
        gl.Disable(EnableCap.CullFace);
        gl.UseProgram(m_shadowProgram);
        if (world)
            SetShadowTransform(gl, m_shadow.WorldToShadow, snapshot, m_lighting);
        gl.Uniform1(m_shadow.Scale, Live3DCameraTuner.Scale);
        gl.Uniform1(m_shadow.Stage1, world ? 1f : 0f);
        gl.Uniform1(m_shadow.FloorY, Live3DWorld.FloorY(m_game, snapshot));
        gl.Uniform1(m_shadow.CameraX, (float)snapshot.CameraX);
        gl.Uniform1(m_shadow.Skin, 0f);
        gl.Uniform1(m_shadow.ModelScale, 1f);
        for (var i = 0; i < m_draws.Count; i++)
            DrawActor(gl, m_draws[i], m_posed[i], snapshot, shadowPass: true, world);
    }

    private void DrawActor(GL gl, DrawItem draw, List<PosedPrimitive> posed, SceneSnapshot snapshot, bool shadowPass, bool stage1)
    {
        var yaw = ObliqueCamera.ArtisticYaw(draw.Actor.Facing, draw.Model.FacesPlusZ)
            + Live3DMount.ExtraYaw(draw.Actor, snapshot);
        if (shadowPass)
        {
            gl.Uniform3(m_shadow.Actor, (float)draw.Actor.X, (float)draw.Actor.Z, (float)draw.Actor.Y);
            gl.Uniform1(m_shadow.Yaw, yaw);
        }
        else
        {
            gl.Uniform3(m_color.Actor, (float)draw.Actor.X, (float)draw.Actor.Z, (float)draw.Actor.Y);
            gl.Uniform1(m_color.Yaw, yaw);
            gl.Uniform1(m_color.Ground, (float)draw.Actor.Ground);
            gl.Uniform3(m_color.Tint, draw.Tint[0], draw.Tint[1], draw.Tint[2]);
            gl.Uniform1(m_color.Flash, draw.Actor.Flash > 0 ? 1f : 0f);
            gl.Uniform1(m_color.Stone, draw.StoneAmount);
            gl.Uniform1(m_color.BandFar, draw.Band.FarNdc);
            gl.Uniform1(m_color.BandNear, draw.Band.NearNdc);
        }

        UploadBones(gl, m_draw.Bones(draw.Actor.Id));
        foreach (var primitive in posed)
        {
            if (shadowPass && primitive.Trail)
                continue;
            if (primitive.GpuSkin || primitive.GpuRigid)
            {
                DrawStatic(gl, draw, primitive, shadowPass);
                continue;
            }
            DrawDynamic(gl, draw, primitive, shadowPass);
        }

        if (!shadowPass && !draw.Actor.Mounted && !stage1)
            DrawContactBlob(gl, draw.Actor, snapshot, draw.Band);
    }

    private unsafe void DrawStatic(GL gl, DrawItem draw, PosedPrimitive primitive, bool shadowPass)
    {
        var mesh = Mesh(gl, primitive.Source, skinned: primitive.GpuSkin);
        if (!shadowPass)
            BindMaterial(gl, primitive);
        gl.Uniform1(shadowPass ? m_shadow.Skin : m_color.Skin, primitive.GpuRigid ? 2f : 1f);
        if (primitive.GpuRigid)
        {
            var transform = primitive.RigidTransform;
            gl.UniformMatrix4(shadowPass ? m_shadow.Rigid : m_color.Rigid, 1, false, (float*)&transform);
        }
        else
            gl.Uniform1(shadowPass ? m_shadow.ModelScale : m_color.ModelScale, draw.Model.Scale);
        gl.BindVertexArray(mesh.Vao);
        gl.DrawElements(PrimitiveType.Triangles, (uint)mesh.IndexCount, DrawElementsType.UnsignedInt, null);
    }

    private void DrawDynamic(GL gl, DrawItem draw, PosedPrimitive primitive, bool shadowPass)
    {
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
                gl.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
                if (DrewEnvironment)
                    gl.ColorMask(true, true, true, false);
                gl.DepthMask(false);
                gl.Uniform3(m_color.Tint, 1f, 1f, 1f);
            }
            BindMaterial(gl, primitive);
            gl.Uniform1(m_color.Skin, 0f);
            gl.Uniform1(m_color.ModelScale, 1f);
        }
        else
        {
            gl.Uniform1(m_shadow.Skin, 0f);
            gl.Uniform1(m_shadow.ModelScale, 1f);
        }
        gl.BindVertexArray(m_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, m_vbo);
        unsafe
        {
            fixed (float* ptr = m_vertices)
                gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(count * 8 * sizeof(float)), ptr, BufferUsageARB.DynamicDraw);
        }
        gl.EnableVertexAttribArray(0);
        gl.EnableVertexAttribArray(1);
        gl.EnableVertexAttribArray(2);
        gl.DisableVertexAttribArray(3);
        gl.DisableVertexAttribArray(4);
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
            gl.ColorMask(true, true, true, true);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            gl.Uniform3(m_color.Tint, draw.Tint[0], draw.Tint[1], draw.Tint[2]);
        }
    }

    private void BindMaterial(GL gl, PosedPrimitive primitive)
    {
        gl.Uniform4(m_color.BaseColor, primitive.BaseColor.X, primitive.BaseColor.Y, primitive.BaseColor.Z, primitive.BaseColor.W);
        gl.Uniform1(m_color.HasTexture, primitive.Texture != null ? 1f : 0f);
        gl.Uniform1(m_color.Metal, primitive.ForceMetal ? 1f : 0f);
        gl.Uniform1(m_color.Trail, primitive.Trail ? 1f : 0f);
        gl.Uniform1(m_color.NormalScale, primitive.NormalScale);
        gl.Uniform1(m_color.MetallicFactor, primitive.MetallicFactor);
        gl.Uniform1(m_color.RoughnessFactor, primitive.RoughnessFactor);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(primitive.Texture ?? GltfTexture.White, true));
        gl.Uniform1(m_color.Albedo, 0);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(primitive.NormalTexture ?? GltfTexture.FlatNormal, false));
        gl.Uniform1(m_color.NormalMap, 1);
        gl.ActiveTexture(TextureUnit.Texture2);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(primitive.MetallicRoughnessTexture ?? GltfTexture.DefaultMetalRough, false));
        gl.Uniform1(m_color.MetalRough, 2);
        gl.ActiveTexture(TextureUnit.Texture3);
        gl.BindTexture(TextureTarget.Texture2D, m_device.ShadowTexture);
        gl.Uniform1(m_color.ShadowMap, 3);
        gl.Uniform3(m_color.EmissiveFactor, primitive.EmissiveFactor.X, primitive.EmissiveFactor.Y, primitive.EmissiveFactor.Z);
        gl.Uniform1(m_color.EmissiveStrength, primitive.EmissiveStrength);
        gl.Uniform1(m_color.HasEmissive, primitive.EmissiveTexture != null || primitive.EmissiveFactor.LengthSquared() > 0f ? 1f : 0f);
        gl.ActiveTexture(TextureUnit.Texture4);
        gl.BindTexture(TextureTarget.Texture2D, m_textures.Get(primitive.EmissiveTexture ?? GltfTexture.Black, true));
        gl.Uniform1(m_color.EmissiveMap, 4);
        gl.Uniform1(m_color.HasEmissiveMap, primitive.EmissiveTexture != null ? 1f : 0f);
    }

    private void DrawContactBlob(GL gl, ActorSnapshot actor, SceneSnapshot snapshot, Live3DDepthBand band)
    {
        var height = Math.Max(0, actor.Ground - actor.Y);
        var alpha = (float)(0.70 / (1 + height / 36.0));
        var (sx, sy) = ObliqueCamera.Project(actor.X, actor.Z, actor.Ground, snapshot.CameraX, snapshot.CameraY);
        var rx = 14.5;
        var ry = 5.0;
        const int segments = 20;
        var verts = m_blobVerts;
        Array.Clear(verts);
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
        gl.Uniform1(m_color.Blob, 1f);
        gl.Uniform1(m_color.BandFar, band.FarNdc);
        gl.Uniform1(m_color.BandNear, band.NearNdc);
        gl.Uniform1(m_color.HasTexture, 0f);
        gl.Uniform1(m_color.Metal, 0f);
        gl.Uniform1(m_color.Skin, 0f);
        gl.Uniform1(m_color.ModelScale, 1f);
        gl.BindVertexArray(m_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, m_vbo);
        gl.EnableVertexAttribArray(0);
        unsafe
        {
            fixed (float* ptr = verts)
                gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(verts.Length * sizeof(float)), ptr, BufferUsageARB.StreamDraw);
            gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)0);
            gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)(3 * sizeof(float)));
            gl.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)(6 * sizeof(float)));
        }
        gl.Uniform1(m_color.BlobAlpha, alpha * 0.35f);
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
        gl.Uniform1(m_color.BlobAlpha, alpha);
        gl.DrawArrays(PrimitiveType.TriangleFan, 0, (uint)(segments + 2));
        gl.Uniform1(m_color.Blob, 0f);
        gl.DepthMask(true);
        gl.Disable(EnableCap.Blend);
    }

    internal static unsafe void SetShadowTransform(GL gl, int location, SceneSnapshot snapshot, LightingRig lighting)
    {
        var transform = Stage1Environment3D.ShadowTransform(snapshot.CameraX, lighting?.Stage ?? Live3DShading.Fallback);
        gl.UniformMatrix4(location, 1, false, (float*)&transform);
    }

    private void SetCommonUniforms(GL gl, SceneSnapshot snapshot, bool world, float floorY)
    {
        gl.Uniform2(m_color.Camera, (float)snapshot.CameraX, (float)snapshot.CameraY);
        gl.Uniform2(m_color.Shake, snapshot.SceneShake.X, snapshot.SceneShake.Y);
        gl.Uniform1(m_color.Pitch, Live3DCameraTuner.PitchRadians);
        gl.Uniform1(m_color.Scale, Live3DCameraTuner.Scale);
        gl.Uniform1(m_color.FootY, Live3DCameraTuner.FootY);
        gl.Uniform1(m_color.CameraX, (float)snapshot.CameraX);
        gl.Uniform1(m_color.Stage1, world ? 1f : 0f);
        gl.Uniform1(m_color.FloorY, floorY);
        gl.Uniform1(m_color.HasShadow, m_device.ShadowFramebuffer != 0 && (!world || m_device.Quality != Live3DQuality.Low) ? 1f : 0f);
        if (world)
            SetShadowTransform(gl, m_color.WorldToShadow, snapshot, m_lighting);
        if (m_lighting != null)
        {
            var stage = m_lighting.Stage;
            gl.Uniform3(m_sunDir, stage.SunX, stage.SunY, -stage.SunZ);
            gl.Uniform3(m_sunColor, stage.SunR, stage.SunG, stage.SunB);
            gl.Uniform3(m_ambient, stage.AmbientR, stage.AmbientG, stage.AmbientB);
            gl.Uniform3(m_rimColor, stage.RimR, stage.RimG, stage.RimB);
            gl.Uniform1(m_rimStrength, stage.RimStrength);
            gl.Uniform1(m_pointCount, m_lighting.PointCount);
            for (var i = 0; i < m_lighting.PointCount; i++)
            {
                var light = m_lighting[i];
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
        gl.Uniform1(m_color.Blob, 0f);
        gl.Uniform1(m_color.Skin, 0f);
        gl.Uniform1(m_color.ModelScale, 1f);
    }

    private void EnsureVertices(int floats)
    {
        if (m_vertices.Length < floats)
            m_vertices = new float[floats];
    }

    internal static Moves MovesFor(ActorSnapshot actor, Game game)
    {
        if (actor.Kind == ActorKind.Hero)
        {
            foreach (var live in game.Actors)
                if (live.Id == actor.Id)
                    return game.CharacterOf(live).Moves;
            return game.Character.Moves;
        }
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

    private void UploadBones(GL gl, IReadOnlyList<Matrix4x4> bones)
    {
        var count = Math.Min(MaxBones, bones?.Count ?? 0);
        for (var i = 0; i < MaxBones; i++)
        {
            if (i < count)
                WriteMatrix(m_boneFloats, i, bones[i]);
            else
                WriteIdentity(m_boneFloats, i);
        }
        gl.BindBuffer(BufferTargetARB.UniformBuffer, m_boneUbo);
        unsafe
        {
            fixed (float* ptr = m_boneFloats)
                gl.BufferSubData(BufferTargetARB.UniformBuffer, 0, (nuint)(m_boneFloats.Length * sizeof(float)), ptr);
        }
    }

    private static void BindBoneBlock(GL gl, uint program)
    {
        var index = gl.GetUniformBlockIndex(program, "BoneBlock");
        if (index != uint.MaxValue)
            gl.UniformBlockBinding(program, index, 0);
    }

    private static void WriteIdentity(float[] dest, int bone)
    {
        var o = bone * 16;
        dest[o] = 1; dest[o + 1] = 0; dest[o + 2] = 0; dest[o + 3] = 0;
        dest[o + 4] = 0; dest[o + 5] = 1; dest[o + 6] = 0; dest[o + 7] = 0;
        dest[o + 8] = 0; dest[o + 9] = 0; dest[o + 10] = 1; dest[o + 11] = 0;
        dest[o + 12] = 0; dest[o + 13] = 0; dest[o + 14] = 0; dest[o + 15] = 1;
    }

    private static void WriteMatrix(float[] dest, int bone, Matrix4x4 m)
    {
        var o = bone * 16;
        dest[o] = m.M11; dest[o + 1] = m.M12; dest[o + 2] = m.M13; dest[o + 3] = m.M14;
        dest[o + 4] = m.M21; dest[o + 5] = m.M22; dest[o + 6] = m.M23; dest[o + 7] = m.M24;
        dest[o + 8] = m.M31; dest[o + 9] = m.M32; dest[o + 10] = m.M33; dest[o + 11] = m.M34;
        dest[o + 12] = m.M41; dest[o + 13] = m.M42; dest[o + 14] = m.M43; dest[o + 15] = m.M44;
    }

    public void Dispose()
    {
        if (m_disposed)
            return;
        m_disposed = true;
        try
        {
            m_device.MakeCurrent();
            m_textures.Dispose();
            foreach (var mesh in m_meshes.Values)
            {
                m_device.Gl.DeleteBuffer(mesh.Vbo);
                m_device.Gl.DeleteBuffer(mesh.Ebo);
                m_device.Gl.DeleteVertexArray(mesh.Vao);
            }
            m_environment.Dispose();
            m_camp.Dispose();
            m_stage2.Dispose();
            m_stage3.Dispose();
            m_airstrike.Dispose();
            m_device.Gl.DeleteBuffer(m_vbo);
            m_device.Gl.DeleteBuffer(m_ebo);
            m_device.Gl.DeleteBuffer(m_boneUbo);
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

    private readonly record struct GpuMesh(uint Vao, uint Vbo, uint Ebo, int IndexCount);

    private readonly struct ColorLocs
    {
        public readonly int WorldToShadow, Rigid;
        public readonly int Actor, Yaw, Ground, Tint, Flash, Stone, BandFar, BandNear;
        public readonly int BaseColor, HasTexture, Metal, Trail, NormalScale, MetallicFactor, RoughnessFactor;
        public readonly int Albedo, NormalMap, MetalRough, ShadowMap, HasShadow;
        public readonly int EmissiveFactor, EmissiveStrength, HasEmissive, EmissiveMap, HasEmissiveMap, Stage1, FloorY;
        public readonly int Camera, Shake, Pitch, Scale, FootY, CameraX, Blob, BlobAlpha, Skin, ModelScale;

        private ColorLocs(GL gl, uint program)
        {
            WorldToShadow = gl.GetUniformLocation(program, "uWorldToShadow");
            Rigid = gl.GetUniformLocation(program, "uRigid");
            Actor = gl.GetUniformLocation(program, "uActor");
            Yaw = gl.GetUniformLocation(program, "uYaw");
            Ground = gl.GetUniformLocation(program, "uGround");
            Tint = gl.GetUniformLocation(program, "uTint");
            Flash = gl.GetUniformLocation(program, "uFlash");
            Stone = gl.GetUniformLocation(program, "uStone");
            BandFar = gl.GetUniformLocation(program, "uBandFar");
            BandNear = gl.GetUniformLocation(program, "uBandNear");
            BaseColor = gl.GetUniformLocation(program, "uBaseColor");
            HasTexture = gl.GetUniformLocation(program, "uHasTexture");
            Metal = gl.GetUniformLocation(program, "uMetal");
            Trail = gl.GetUniformLocation(program, "uTrail");
            NormalScale = gl.GetUniformLocation(program, "uNormalScale");
            MetallicFactor = gl.GetUniformLocation(program, "uMetallicFactor");
            RoughnessFactor = gl.GetUniformLocation(program, "uRoughnessFactor");
            Albedo = gl.GetUniformLocation(program, "uAlbedo");
            NormalMap = gl.GetUniformLocation(program, "uNormalMap");
            MetalRough = gl.GetUniformLocation(program, "uMetalRough");
            ShadowMap = gl.GetUniformLocation(program, "uShadowMap");
            HasShadow = gl.GetUniformLocation(program, "uHasShadow");
            EmissiveFactor = gl.GetUniformLocation(program, "uEmissiveFactor");
            EmissiveStrength = gl.GetUniformLocation(program, "uEmissiveStrength");
            HasEmissive = gl.GetUniformLocation(program, "uHasEmissive");
            EmissiveMap = gl.GetUniformLocation(program, "uEmissiveMap");
            HasEmissiveMap = gl.GetUniformLocation(program, "uHasEmissiveMap");
            Stage1 = gl.GetUniformLocation(program, "uStage1");
            FloorY = gl.GetUniformLocation(program, "uFloorY");
            Camera = gl.GetUniformLocation(program, "uCamera");
            Shake = gl.GetUniformLocation(program, "uShake");
            Pitch = gl.GetUniformLocation(program, "uPitch");
            Scale = gl.GetUniformLocation(program, "uScale");
            FootY = gl.GetUniformLocation(program, "uFootY");
            CameraX = gl.GetUniformLocation(program, "uCameraX");
            Blob = gl.GetUniformLocation(program, "uBlob");
            BlobAlpha = gl.GetUniformLocation(program, "uBlobAlpha");
            Skin = gl.GetUniformLocation(program, "uSkin");
            ModelScale = gl.GetUniformLocation(program, "uModelScale");
        }

        public static ColorLocs Capture(GL gl, uint program) => new(gl, program);
    }

    private readonly struct ShadowLocs
    {
        public readonly int WorldToShadow, Rigid;
        public readonly int Actor, Yaw, CameraX, Scale, Skin, ModelScale, Stage1, FloorY;

        private ShadowLocs(GL gl, uint program)
        {
            WorldToShadow = gl.GetUniformLocation(program, "uWorldToShadow");
            Rigid = gl.GetUniformLocation(program, "uRigid");
            Actor = gl.GetUniformLocation(program, "uActor");
            Yaw = gl.GetUniformLocation(program, "uYaw");
            CameraX = gl.GetUniformLocation(program, "uCameraX");
            Scale = gl.GetUniformLocation(program, "uScale");
            Skin = gl.GetUniformLocation(program, "uSkin");
            ModelScale = gl.GetUniformLocation(program, "uModelScale");
            Stage1 = gl.GetUniformLocation(program, "uStage1");
            FloorY = gl.GetUniformLocation(program, "uFloorY");
        }

        public static ShadowLocs Capture(GL gl, uint program) => new(gl, program);
    }

    private const string SkinPrelude = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNrm;
        layout(location = 2) in vec2 aUv;
        layout(location = 3) in vec4 aJoints;
        layout(location = 4) in vec4 aWeights;
        uniform mat4 uWorldToShadow;
        uniform mat4 uRigid;
        uniform float uSkin;
        uniform float uModelScale;
        layout(std140) uniform BoneBlock {
            mat4 uBones[96];
        };
        void SkinVertex(out vec3 pos, out vec3 nrm) {
            if (uSkin > 1.5) {
                pos = (uRigid * vec4(aPos, 1.0)).xyz;
                nrm = normalize(mat3(uRigid) * aNrm);
                return;
            }
            if (uSkin < 0.5) {
                pos = aPos;
                nrm = aNrm;
                return;
            }
            mat4 m = aWeights.x * uBones[int(aJoints.x)]
                   + aWeights.y * uBones[int(aJoints.y)]
                   + aWeights.z * uBones[int(aJoints.z)]
                   + aWeights.w * uBones[int(aJoints.w)];
            pos = (m * vec4(aPos, 1.0)).xyz * uModelScale;
            nrm = mat3(m) * aNrm;
        }
        """;

    private const string VertexSource = """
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
        uniform float uStage1;
        uniform float uFloorY;
        out vec3 vNrm;
        out vec3 vWorld;
        out vec3 vLocal;
        out vec2 vUv;
        out vec4 vShadow;
        void main() {
            if (uBlob > 1.5) {
                vec2 corner = vec2(float(gl_VertexID & 1), float(gl_VertexID >> 1)) * 2.0 - 1.0;
                float dz = uActor.y - 4096.0;
                float sx = uActor.x - 4096.0 + uCamera.x + 8.0 + corner.x * 19.0 + uShake.x;
                float sy = dz - floor(dz / 4.0) + uGround - 4096.0 + uCamera.y + corner.y * 6.5 + uShake.y;
                float z = 1.0 - 2.0 * clamp((uActor.y + corner.y * 9.0 + 4.0 - 3840.0) / 1408.0, 0.0, 1.0);
                gl_Position = vec4(sx / 160.0 - 1.0, 1.0 - sy / 112.0, z, 1.0);
                vUv = corner;
                vLocal = vec3(0.0, max(uGround - uActor.z, 0.0), 0.0);
                return;
            }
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
            vec3 skinPos;
            vec3 skinNrm;
            SkinVertex(skinPos, skinNrm);
            float c = cos(uYaw);
            float s = sin(uYaw);
            vec3 p = skinPos * uScale;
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
            if (uStage1 > 0.5) {
                float zt = clamp((wz - 3840.0) / 1408.0, 0.0, 1.0);
                ndcZ = 1.0 - zt * 2.0;
            }
            gl_Position = vec4(sx / 160.0 - 1.0, 1.0 - sy / 112.0, ndcZ, 1.0);
            vec3 n1 = vec3(skinNrm.x * c + skinNrm.z * s, skinNrm.y, -skinNrm.x * s + skinNrm.z * c);
            vec3 n = vec3(n1.x, n1.y * cp - n1.z * sp, n1.y * sp + n1.z * cp);
            vNrm = n;
            vWorld = vec3(wx, ry, wz);
            vLocal = vec3(x1, ry, rz);
            if (uStage1 > 0.5) {
                vec3 world = vec3(wx, uFloorY - uActor.z + p.y, uActor.y + z1);
                vShadow = uWorldToShadow * vec4(world, 1.0);
            } else {
                float shadowX = (uActor.x + (skinPos.x * c + skinPos.z * s) * uScale - 4096.0 + uCameraX) / 180.0;
                float shadowY = ((uActor.y + (-skinPos.x * s + skinPos.z * c) * uScale) - 4096.0) / 80.0;
                float shadowZ = 1.0 - (skinPos.y * uScale) / 60.0;
                vShadow = vec4(shadowX * 0.5 + 0.5, shadowY * 0.5 + 0.5, shadowZ * 0.5 + 0.5, 1.0);
            }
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
        uniform vec3 uPointPos[12];
        uniform vec3 uPointColor[12];
        uniform float uPointRadius[12];
        uniform float uPointIntensity[12];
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
        uniform vec3 uEmissiveFactor;
        uniform float uEmissiveStrength;
        uniform float uHasEmissive;
        uniform float uHasEmissiveMap;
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
            vec2 texel = 1.0 / vec2(textureSize(uShadowMap, 0));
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
                if (uBlob > 1.5) {
                    float falloff = max(0.0, 1.0 - dot(vUv, vUv));
                    a = 0.47 * falloff * falloff / (1.0 + vLocal.y * 0.07);
                }
                fragColor = vec4(vec3(0.01, 0.008, 0.006) * a, a);
                return;
            }
            if (uTrail > 0.5) {
                float fade = mix(0.06, 0.94, clamp(vUv.y, 0.0, 1.0));
                float edge = smoothstep(0.0, 0.32, vUv.x) * (1.0 - smoothstep(0.58, 1.0, vUv.x));
                float a = uBaseColor.a * fade * max(edge, 0.10);
                fragColor = vec4(uBaseColor.rgb * a, a);
                return;
            }
            vec3 n = SafeNormalize(vNrm, vec3(0.0, 1.0, 0.0));
            vec3 sampled = uHasTexture > 0.5 ? texture(uAlbedo, vUv).rgb : vec3(1.0);
            vec3 albedo = sampled * uBaseColor.rgb * pow(max(uTint, vec3(0.0)), vec3(2.2));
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
            vec3 skyAmbient = uAmbient * vec3(0.78, 0.88, 1.10) + vec3(0.16, 0.20, 0.28);
            vec3 groundAmbient = uAmbient * vec3(0.64, 0.48, 0.32) + vec3(0.12, 0.08, 0.05);
            vec3 sky = skyAmbient;
            vec3 ground = groundAmbient;
            vec3 irradiance = mix(groundAmbient, skyAmbient, hemi);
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
            vec3 sun = uSunColor * vec3(1.00, 0.96, 0.90);
            vec3 specularIbl = SpecularIbl(n, view, f0, roughness, sky, ground, irradiance);
            vec3 lit = albedo * irradiance * (1.0 - metallic) + specularIbl;
            lit += (diffuse + spec) * sun * ndotl * shadow;
            float ndotvRim = max(dot(n, view), 0.0);
            float rim = pow(max(1.0 - ndotvRim, 0.0), 3.1) * uRimStrength * 0.28;
            lit += uRimColor * rim;
            vec3 fragArcade = vec3(vWorld.x, uActor.z - vWorld.y, vWorld.z);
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
            if (uHasEmissive > 0.5) {
                vec3 emitSample = uHasEmissiveMap > 0.5 ? texture(uEmissiveMap, vUv).rgb : vec3(1.0);
                lit += emitSample * uEmissiveFactor * max(uEmissiveStrength, 0.0);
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
        uniform vec3 uActor;
        uniform float uYaw;
        uniform float uCameraX;
        uniform float uScale;
        uniform float uStage1;
        uniform float uFloorY;
        void main() {
            vec3 skinPos;
            vec3 skinNrm;
            SkinVertex(skinPos, skinNrm);
            float c = cos(uYaw);
            float s = sin(uYaw);
            vec3 p = skinPos * uScale;
            float rx = p.x * c + p.z * s;
            float rz = -p.x * s + p.z * c;
            float wx = uActor.x + rx;
            float wz = uActor.y + rz;
            float sy = p.y;
            if (uStage1 > 0.5) {
                vec3 world = vec3(wx, uFloorY - uActor.z + sy, wz);
                vec4 shadow = uWorldToShadow * vec4(world, 1.0);
                gl_Position = vec4(shadow.xyz * 2.0 - 1.0, 1.0);
                return;
            }
            float sx = wx - 4096.0 + uCameraX;
            gl_Position = vec4(sx / 180.0, (wz - 4096.0) / 80.0, 1.0 - sy / 60.0, 1.0);
        }
        """;

    private const string ShadowFragment = """
        out vec4 fragColor;
        void main() { fragColor = vec4(1.0); }
        """;
}
