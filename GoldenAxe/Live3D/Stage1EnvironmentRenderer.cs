using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;

namespace GoldenAxe;

/// <summary>Uploads Stage 1 kit meshes once and draws the opaque world plus blended flame cards.</summary>
internal sealed class Stage1EnvironmentRenderer : IDisposable
{
    private readonly GlDevice m_device;
    private readonly GltfModelCache m_models;
    private readonly Dictionary<GltfTexture, uint> m_textures = new();
    private readonly Dictionary<GltfPrimitive, GpuMesh> m_meshes = new();
    private readonly Stage1Instance[] m_visible = new Stage1Instance[Stage1Environment3D.MaxInstances];
    private GpuMesh m_cliffTop;
    private GpuMesh m_cliffFaces;
    private readonly uint m_program;
    private readonly uint m_skyProgram;
    private readonly uint m_skyVao;
    private readonly uint m_white;
    private readonly uint m_black;
    private readonly uint m_flatNormal;
    private readonly uint m_defaultMr;
    private readonly int[] m_pointPos = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointColor = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointRadius = new int[LightingRig.MaxPointLights];
    private readonly int[] m_pointIntensity = new int[LightingRig.MaxPointLights];
    private readonly EnvLocs m_locs;
    private readonly int m_skyMood;
    private bool m_loaded;
    private bool m_disposed;

    public Stage1EnvironmentRenderer(GlDevice device, GltfModelCache models)
    {
        m_device = device;
        m_models = models;
        device.MakeCurrent();
        var gl = device.Gl;
        m_program = device.Compile(device.Header() + VertexSource, device.Header() + FragmentSource);
        m_skyProgram = device.Compile(device.Header() + SkyVertex, device.Header() + SkyFragment);
        m_skyVao = gl.GenVertexArray();
        m_white = CreateSolid(gl, 255, 255, 255, 255);
        m_black = CreateSolid(gl, 0, 0, 0, 255);
        m_flatNormal = CreateSolid(gl, 128, 128, 255, 255);
        m_defaultMr = CreateSolid(gl, 0, 255, 255, 255);
        m_locs = EnvLocs.Capture(gl, m_program);
        m_skyMood = gl.GetUniformLocation(m_skyProgram, "uMood");
        for (var i = 0; i < LightingRig.MaxPointLights; i++)
        {
            m_pointPos[i] = gl.GetUniformLocation(m_program, "uPointPos[" + i + "]");
            m_pointColor[i] = gl.GetUniformLocation(m_program, "uPointColor[" + i + "]");
            m_pointRadius[i] = gl.GetUniformLocation(m_program, "uPointRadius[" + i + "]");
            m_pointIntensity[i] = gl.GetUniformLocation(m_program, "uPointIntensity[" + i + "]");
        }
    }

    public bool Loaded => m_loaded;

    public void EnsureLoaded()
    {
        if (m_loaded)
            return;
        m_device.MakeCurrent();
        var gl = m_device.Gl;
        foreach (Stage1PropKind kind in Enum.GetValues<Stage1PropKind>())
        {
            var path = Stage1Environment3D.ModelPath(kind);
            var model = m_models.TryLoad(path);
            if (model == null)
                continue;
            foreach (var primitive in model.Primitives)
            {
                Mesh(gl, primitive);
                Texture(gl, primitive.BaseColorTexture, m_white);
                Texture(gl, primitive.NormalTexture, m_flatNormal);
                Texture(gl, primitive.MetallicRoughnessTexture, m_defaultMr);
                Texture(gl, primitive.EmissiveTexture, m_black);
            }
        }
        foreach (var path in new[]
                 {
                     Stage1Environment3D.PotionModel, Stage1Environment3D.FoodModel,
                     Stage1CliffRocks.WallModel, Stage1CliffRocks.EndModel
                 })
        {
            var model = m_models.TryLoad(path);
            if (model == null)
                continue;
            foreach (var primitive in model.Primitives)
            {
                Mesh(gl, primitive);
                Texture(gl, primitive.BaseColorTexture, m_white);
                Texture(gl, primitive.NormalTexture, m_flatNormal);
                Texture(gl, primitive.MetallicRoughnessTexture, m_defaultMr);
                Texture(gl, primitive.EmissiveTexture, m_black);
            }
        }
        m_cliffTop = UploadMesh(gl, Stage1CliffMesh.Top);
        m_cliffFaces = UploadMesh(gl, Stage1CliffMesh.Faces);
        m_loaded = true;
    }

    public void DrawSky(SceneSnapshot snapshot, Game game)
    {
        var gl = m_device.Gl;
        var mood = Stage1Environment3D.MoodFor(game) ?? Stage1Environment3D.WildernessMood;
        var village = Math.Clamp(((float)(game?.Progress ?? snapshot.CameraX) - 4680f) / 280f, 0f, 1f);
        gl.UseProgram(m_skyProgram);
        gl.Uniform1(m_skyMood, village);
        gl.Uniform3(gl.GetUniformLocation(m_skyProgram, "uAmbient"), mood.AmbientR, mood.AmbientG, mood.AmbientB);
        gl.Disable(EnableCap.DepthTest);
        gl.DepthMask(false);
        gl.BindVertexArray(m_skyVao);
        gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        gl.DepthMask(true);
        gl.Enable(EnableCap.DepthTest);
    }

    public void Draw(SceneSnapshot snapshot, LightingRig lighting, bool blendPass, bool foreground = false)
    {
        EnsureLoaded();
        var gl = m_device.Gl;
        var progress = 4096.0 - snapshot.CameraX - 7.0;
        var count = Stage1Environment3D.CollectVisible(progress, m_visible);
        gl.UseProgram(m_program);
        SetUniforms(gl, snapshot, lighting);
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Uniform1(m_locs.CliffBias, 0f);
        gl.Uniform1(m_locs.Yaw, 0f);
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform1(m_locs.BlendPass, blendPass ? 1f : 0f);
        if (blendPass)
        {
            gl.Enable(EnableCap.Blend);
            gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            gl.DepthMask(false);
        }
        else
        {
            gl.Disable(EnableCap.Blend);
            gl.DepthMask(true);
        }

        for (var i = 0; i < count; i++)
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
        }
    }

    public void DrawPickups(SceneSnapshot snapshot, Game game, LightingRig lighting)
    {
        if (game == null)
            return;
        EnsureLoaded();
        var gl = m_device.Gl;
        gl.UseProgram(m_program);
        SetUniforms(gl, snapshot, lighting);
        gl.Uniform1(m_locs.BlendPass, 0f);
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);
        foreach (var actor in game.Actors)
            DrawPickup(gl, game, actor);
        foreach (var actor in game.FadingPickups)
            DrawPickup(gl, game, actor);
    }

    public bool PickupModelsLoaded =>
        m_models.TryLoad(Stage1Environment3D.PotionModel) != null
        && m_models.TryLoad(Stage1Environment3D.FoodModel) != null;

    private void DrawInstance(GL gl, in Stage1Instance instance, bool blendPass)
    {
        var model = m_models.TryLoad(Stage1Environment3D.ModelPath(instance.Kind));
        if (model == null)
            return;
        gl.Uniform1(m_locs.Cliff, 0f);
        gl.Uniform1(m_locs.Yaw, 0f);
        gl.Uniform1(m_locs.ClipEnable, 0f);
        gl.Uniform3(m_locs.Instance, instance.X, instance.Z, instance.Y);
        gl.Uniform1(m_locs.Scale, Stage1Environment3D.ArcadeUnitsPerMeter * instance.Scale);
        gl.Uniform1(m_locs.ScaleZ, instance.ScaleZ);
        foreach (var primitive in model.Primitives)
        {
            if (primitive.AlphaBlend != blendPass)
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
        gl.BindTexture(TextureTarget.Texture2D, Texture(gl, primitive.BaseColorTexture, m_white));
        gl.Uniform1(m_locs.Albedo, 0);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, Texture(gl, primitive.NormalTexture, m_flatNormal));
        gl.Uniform1(m_locs.NormalMap, 1);
        gl.ActiveTexture(TextureUnit.Texture2);
        gl.BindTexture(TextureTarget.Texture2D, Texture(gl, primitive.MetallicRoughnessTexture, m_defaultMr));
        gl.Uniform1(m_locs.MetalRough, 2);
        gl.ActiveTexture(TextureUnit.Texture3);
        gl.BindTexture(TextureTarget.Texture2D, m_device.ShadowTexture);
        gl.Uniform1(m_locs.ShadowMap, 3);
        gl.Uniform1(m_locs.HasShadow, m_device.ShadowFramebuffer != 0 ? 1f : 0f);
        gl.ActiveTexture(TextureUnit.Texture4);
        gl.BindTexture(TextureTarget.Texture2D, Texture(gl, primitive.EmissiveTexture, m_black));
        gl.Uniform1(m_locs.EmissiveMap, 4);
        gl.Uniform1(m_locs.HasEmissiveMap, primitive.EmissiveTexture != null ? 1f : 0f);
    }

    private void SetUniforms(GL gl, SceneSnapshot snapshot, LightingRig lighting)
    {
        gl.Uniform2(m_locs.Camera, (float)snapshot.CameraX, (float)snapshot.CameraY);
        gl.Uniform2(m_locs.Shake, snapshot.SceneShake.X, snapshot.SceneShake.Y);
        gl.Uniform1(m_locs.CameraX, (float)snapshot.CameraX);
        if (lighting != null)
        {
            var stage = lighting.Stage;
            gl.Uniform3(m_locs.SunDir, stage.SunX, stage.SunY, -stage.SunZ);
            gl.Uniform3(m_locs.SunColor, stage.SunR, stage.SunG, stage.SunB);
            gl.Uniform3(m_locs.Ambient, stage.AmbientR, stage.AmbientG, stage.AmbientB);
            gl.Uniform3(m_locs.RimColor, stage.RimR, stage.RimG, stage.RimB);
            gl.Uniform1(m_locs.RimStrength, stage.RimStrength);
            gl.Uniform1(m_locs.PointCount, lighting.PointCount);
            for (var i = 0; i < LightingRig.MaxPointLights; i++)
            {
                var light = i < lighting.PointCount ? lighting[i] : default;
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
            if (topMat != null)
                BindMaterial(gl, topMat);
            gl.Uniform4(m_locs.BaseColor, 1.05f, 1.00f, 0.92f, 1f);
            gl.BindVertexArray(m_cliffTop.Vao);
            unsafe
            {
                gl.DrawElements(PrimitiveType.Triangles, (uint)m_cliffTop.IndexCount, DrawElementsType.UnsignedInt, null);
            }
        }
        gl.Uniform1(m_locs.Cliff, 0f);
        var drewRocks = DrawCliffRocks(gl);
        if (m_cliffFaces.IndexCount > 0)
        {
            gl.Uniform1(m_locs.Cliff, 1f);
            gl.Uniform1(m_locs.Yaw, 0f);
            gl.Uniform1(m_locs.ClipEnable, 0f);
            gl.Uniform1(m_locs.CliffBias, drewRocks ? -4f : 0f);
            if (faceMat != null)
                BindMaterial(gl, faceMat);
            gl.Uniform1(m_locs.HasTexture, faceMat != null ? 1f : 0f);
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
        return true;
    }

    private void DrawPickup(GL gl, Game game, Fighter actor)
    {
        if (actor == null || !Stage1Environment3D.IsPickup(actor.Kind))
            return;
        if (actor.State == FighterState.Gone && actor.PickupTick < 0)
            return;
        var model = m_models.TryLoad(Stage1Environment3D.PickupModel(actor.Kind));
        if (model == null)
            return;
        MeshBounds(model, out var minY, out var maxY);
        var meshHeight = Math.Max(0.05f, maxY - minY);
        var scale = Stage1Environment3D.PickupHeight(actor.Kind) / meshHeight;
        var ground = game.Ground(actor.X, actor.Z);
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
            if (primitive.AlphaBlend)
                continue;
            BindMaterial(gl, primitive);
            if (actor.Kind != ActorKind.Food)
            {
                gl.Uniform1(m_locs.HasEmissive, 1f);
                gl.Uniform3(m_locs.EmissiveFactor, 0.12f, 0.28f, 0.72f);
                gl.Uniform1(m_locs.EmissiveStrength, 0.85f);
            }
            var mesh = Mesh(gl, primitive);
            gl.BindVertexArray(mesh.Vao);
            unsafe
            {
                gl.DrawElements(PrimitiveType.Triangles, (uint)mesh.IndexCount, DrawElementsType.UnsignedInt, null);
            }
        }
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
            foreach (var mesh in m_meshes.Values)
            {
                m_device.Gl.DeleteBuffer(mesh.Vbo);
                m_device.Gl.DeleteBuffer(mesh.Ebo);
                m_device.Gl.DeleteVertexArray(mesh.Vao);
            }
            m_device.Gl.DeleteTexture(m_white);
            m_device.Gl.DeleteTexture(m_black);
            m_device.Gl.DeleteTexture(m_flatNormal);
            m_device.Gl.DeleteTexture(m_defaultMr);
            m_device.Gl.DeleteProgram(m_program);
            m_device.Gl.DeleteProgram(m_skyProgram);
            m_device.Gl.DeleteVertexArray(m_skyVao);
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
        public readonly int Instance, Scale, ScaleZ, Camera, Shake, CameraX, Cliff, CliffBias, Yaw, ClipEnable, ClipXz;
        public readonly int BaseColor, HasTexture, NormalScale, MetallicFactor, RoughnessFactor;
        public readonly int EmissiveFactor, EmissiveStrength, HasEmissive, HasEmissiveMap, AlphaBlend, BlendPass;
        public readonly int Albedo, NormalMap, MetalRough, ShadowMap, HasShadow, EmissiveMap;
        public readonly int SunDir, SunColor, Ambient, RimColor, RimStrength, PointCount;

        private EnvLocs(GL gl, uint program)
        {
            Instance = gl.GetUniformLocation(program, "uInstance");
            Scale = gl.GetUniformLocation(program, "uScale");
            ScaleZ = gl.GetUniformLocation(program, "uScaleZ");
            Camera = gl.GetUniformLocation(program, "uCamera");
            Shake = gl.GetUniformLocation(program, "uShake");
            CameraX = gl.GetUniformLocation(program, "uCameraX");
            Cliff = gl.GetUniformLocation(program, "uCliff");
            CliffBias = gl.GetUniformLocation(program, "uCliffBias");
            Yaw = gl.GetUniformLocation(program, "uYaw");
            ClipEnable = gl.GetUniformLocation(program, "uClipEnable");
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
            BlendPass = gl.GetUniformLocation(program, "uBlendPass");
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

    private const string VertexSource = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNrm;
        layout(location = 2) in vec2 aUv;
        uniform vec3 uInstance;
        uniform float uScale;
        uniform float uScaleZ;
        uniform vec2 uCamera;
        uniform vec2 uShake;
        uniform float uCameraX;
        uniform float uCliff;
        uniform float uCliffBias;
        uniform float uYaw;
        out vec3 vNrm;
        out vec3 vWorld;
        out vec3 vLocal;
        out vec2 vUv;
        out vec4 vShadow;
        void main() {
            vUv = aUv;
            float c = cos(uYaw);
            float s = sin(uYaw);
            float lx = aPos.x * c + aPos.z * s;
            float lz = -aPos.x * s + aPos.z * c;
            float mx = lx * uScale;
            float my = aPos.y * uScale;
            float mz = lz * uScale * uScaleZ;
            float arcadeX = uInstance.x + mx;
            float arcadeZ = uInstance.y + mz;
            float arcadeY = uInstance.z - my;
            if (uCliff > 0.5) {
                arcadeX = aPos.x;
                arcadeZ = aPos.z + uCliffBias;
                arcadeY = 4864.0 - aPos.y;
                my = aPos.y;
            }
            float dz0 = arcadeZ - 4096.0;
            float sx = arcadeX - 4096.0 + uCamera.x + 8.0 + uShake.x;
            float sy = dz0 - floor(dz0 / 4.0) + arcadeY - 4096.0 + uCamera.y + uShake.y;
            float t = clamp((arcadeZ - 3840.0) / 1408.0, 0.0, 1.0);
            float ndcZ = 1.0 - t * 2.0;
            gl_Position = vec4(sx / 160.0 - 1.0, 1.0 - sy / 112.0, ndcZ, 1.0);
            vNrm = vec3(aNrm.x * c + aNrm.z * s, aNrm.y, -aNrm.x * s + aNrm.z * c);
            vWorld = vec3(arcadeX, my, arcadeZ);
            vLocal = vec3(mx, my, mz);
            float shadowU = ((arcadeX - 4096.0 + uCameraX + 8.0) + 40.0) / 400.0;
            float shadowV = (arcadeZ - 4088.0) / 280.0;
            float shadowD = 1.0 - my / 140.0;
            vShadow = vec4(shadowU, shadowV, shadowD, 1.0);
        }
        """;

    private const string FragmentSource = """
        in vec3 vNrm;
        in vec3 vWorld;
        in vec3 vLocal;
        in vec2 vUv;
        in vec4 vShadow;
        uniform vec4 uBaseColor;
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
            vec2 texel = vec2(1.0 / 1024.0);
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
            vec4 albedoSample = uHasTexture > 0.5 ? texture(uAlbedo, vUv) : uBaseColor;
            float alpha = albedoSample.a * uBaseColor.a;
            if (uAlphaBlend > 0.5 && alpha < 0.08) discard;
            vec3 n = SafeNormalize(vNrm, vec3(0.0, 1.0, 0.0));
            vec3 albedo = pow(max(albedoSample.rgb, vec3(0.0)), vec3(2.2)) * uBaseColor.rgb;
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
                emissive = pow(max(emitSample, vec3(0.0)), vec3(2.2)) * uEmissiveFactor * max(uEmissiveStrength, 0.0);
            }
            lit += emissive;
            if (any(isnan(lit)) || any(isinf(lit))) lit = vec3(0.45, 0.38, 0.32);
            lit = Aces(max(lit, vec3(0.0)) * 0.92);
            lit = pow(max(lit, vec3(0.0)), vec3(1.0 / 2.2));
            float outA = uAlphaBlend > 0.5 ? clamp(alpha, 0.0, 1.0) : 1.0;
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
            vec3 sky = mix(horizon, zenith, smoothstep(0.18, 0.92, y));
            float ridge = 0.38 + 0.05 * sin(vUv.x * 18.0) + 0.03 * sin(vUv.x * 41.0 + 1.7);
            float ridgeMask = smoothstep(ridge + 0.05, ridge - 0.02, y);
            vec3 ridgeColor = mix(vec3(0.08, 0.10, 0.12), vec3(0.16, 0.07, 0.04), uMood);
            sky = mix(sky, ridgeColor, ridgeMask * 0.88);
            float haze = smoothstep(0.46, 0.16, y) * uMood;
            sky += vec3(0.32, 0.12, 0.04) * haze;
            sky *= 0.86 + 0.22 * length(uAmbient);
            fragColor = vec4(sky, 1.0);
        }
        """;
}
