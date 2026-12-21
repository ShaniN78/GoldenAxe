using System.Numerics;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;

// Reproducible Phase 3A starter rigs. Pivot is at the feet, Y-up, units are arcade pixels.
var output = args.Length > 0
    ? args[0]
    : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "GoldenAxe", "Assets", "3D"));
Directory.CreateDirectory(output);

WriteModel(Path.Combine(output, "ido_ax.glb"), IdoPalette(), slashContact: 0.42f, club: false);
WriteModel(Path.Combine(output, "heninger.glb"), HeningerPalette(), slashContact: 0.48f, club: true);
Console.WriteLine("Wrote starter rigs to " + output);

static void WriteModel(string path, Palette palette, float slashContact, bool club)
{
    var scene = new SceneBuilder(Path.GetFileNameWithoutExtension(path));
    var root = new NodeBuilder("Root");
    var bones = BuildSkeleton(root, club);
    string[] jointOrder =
    [
        "Hips", "Spine", "Chest", "Neck", "Head",
        "LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand",
        "RightShoulder", "RightArm", "RightForeArm", "RightHand", "Weapon",
        "LeftUpLeg", "LeftLeg", "LeftFoot", "RightUpLeg", "RightLeg", "RightFoot"
    ];
    var joints = jointOrder.Select(name => bones[name]).ToArray();
    var mesh = BuildMesh(bones, palette, club, jointOrder);
    scene.AddSkinnedMesh(mesh, Matrix4x4.Identity, joints);
    Animate(bones, slashContact, club);
    scene.ToGltf2().SaveGLB(path);
}

static Dictionary<string, NodeBuilder> BuildSkeleton(NodeBuilder root, bool club)
{
    NodeBuilder Bone(NodeBuilder parent, string name, Vector3 local) =>
        parent.CreateNode(name).WithLocalTranslation(local);

    var bones = new Dictionary<string, NodeBuilder>(StringComparer.Ordinal);
    bones["Hips"] = Bone(root, "Hips", new Vector3(0, 20, 0));
    bones["Spine"] = Bone(bones["Hips"], "Spine", new Vector3(0, 6, 0));
    bones["Chest"] = Bone(bones["Spine"], "Chest", new Vector3(0, 6, 0));
    bones["Neck"] = Bone(bones["Chest"], "Neck", new Vector3(0, 5, 0));
    bones["Head"] = Bone(bones["Neck"], "Head", new Vector3(0, 4, 0));
    bones["LeftShoulder"] = Bone(bones["Chest"], "LeftShoulder", new Vector3(-3.2f, 3.4f, 0));
    bones["LeftArm"] = Bone(bones["LeftShoulder"], "LeftArm", new Vector3(-4.2f, 0, 0));
    bones["LeftForeArm"] = Bone(bones["LeftArm"], "LeftForeArm", new Vector3(-5.2f, 0, 0));
    bones["LeftHand"] = Bone(bones["LeftForeArm"], "LeftHand", new Vector3(-4.4f, 0, 0));
    bones["RightShoulder"] = Bone(bones["Chest"], "RightShoulder", new Vector3(3.2f, 3.4f, 0));
    bones["RightArm"] = Bone(bones["RightShoulder"], "RightArm", new Vector3(4.2f, 0, 0));
    bones["RightForeArm"] = Bone(bones["RightArm"], "RightForeArm", new Vector3(5.2f, 0, 0));
    bones["RightHand"] = Bone(bones["RightForeArm"], "RightHand", new Vector3(4.4f, 0, 0));
    bones["Weapon"] = Bone(bones["RightHand"], "Weapon", new Vector3(club ? 1.2f : 1.6f, 0, 0));
    bones["LeftUpLeg"] = Bone(bones["Hips"], "LeftUpLeg", new Vector3(-2.4f, -1.2f, 0));
    bones["LeftLeg"] = Bone(bones["LeftUpLeg"], "LeftLeg", new Vector3(0, -8.4f, 0));
    bones["LeftFoot"] = Bone(bones["LeftLeg"], "LeftFoot", new Vector3(0, -8.2f, 0.6f));
    bones["RightUpLeg"] = Bone(bones["Hips"], "RightUpLeg", new Vector3(2.4f, -1.2f, 0));
    bones["RightLeg"] = Bone(bones["RightUpLeg"], "RightLeg", new Vector3(0, -8.4f, 0));
    bones["RightFoot"] = Bone(bones["RightLeg"], "RightFoot", new Vector3(0, -8.2f, 0.6f));
    return bones;
}

static MeshBuilder<MaterialBuilder, VertexPositionNormal, VertexTexture1, VertexJoints4> BuildMesh(
    Dictionary<string, NodeBuilder> bones, Palette palette, bool club, string[] jointOrder)
{
    var mesh = new MeshBuilder<MaterialBuilder, VertexPositionNormal, VertexTexture1, VertexJoints4>("body");
    var index = jointOrder.Select((name, i) => (name, i)).ToDictionary(x => x.name, x => x.i, StringComparer.Ordinal);
    int J(string name) => index[name];

    void Box(MaterialBuilder material, Vector3 center, Vector3 size, string bone, string? blend = null)
    {
        var prim = mesh.UsePrimitive(material);
        var hx = size.X * 0.5f;
        var hy = size.Y * 0.5f;
        var hz = size.Z * 0.5f;
        Vector3[] c =
        [
            center + new Vector3(-hx, -hy, -hz), center + new Vector3(hx, -hy, -hz),
            center + new Vector3(hx, hy, -hz), center + new Vector3(-hx, hy, -hz),
            center + new Vector3(-hx, -hy, hz), center + new Vector3(hx, -hy, hz),
            center + new Vector3(hx, hy, hz), center + new Vector3(-hx, hy, hz)
        ];
        int[][] faces =
        [
            [0, 1, 2, 3], [5, 4, 7, 6], [4, 0, 3, 7], [1, 5, 6, 2], [3, 2, 6, 7], [4, 5, 1, 0]
        ];
        Vector3[] normals =
        [
            new(0, 0, -1), new(0, 0, 1), new(-1, 0, 0), new(1, 0, 0), new(0, 1, 0), new(0, -1, 0)
        ];
        VertexBuilder<VertexPositionNormal, VertexTexture1, VertexJoints4> V(Vector3 p, Vector3 n)
        {
            var geo = new VertexPositionNormal(p, n);
            var uv = new VertexTexture1(new Vector2((p.X + 20) / 40f, p.Y / 50f));
            var skin = blend == null
                ? new VertexJoints4(J(bone))
                : new VertexJoints4((J(bone), 0.7f), (J(blend), 0.3f));
            return new VertexBuilder<VertexPositionNormal, VertexTexture1, VertexJoints4>(geo, uv, skin);
        }
        for (var f = 0; f < faces.Length; f++)
        {
            var q = faces[f];
            prim.AddQuadrangle(V(c[q[0]], normals[f]), V(c[q[1]], normals[f]), V(c[q[2]], normals[f]), V(c[q[3]], normals[f]));
        }
    }

    Box(palette.Skin, new Vector3(0, 22, 0), new Vector3(8.4f, 6.2f, 4.6f), "Hips", "Spine");
    Box(palette.Cloth, new Vector3(0, 21.2f, 0), new Vector3(8.8f, 5.4f, 5.0f), "Hips");
    Box(palette.Cloth, new Vector3(0, 29.5f, 0), new Vector3(9.2f, 10.5f, 5.2f), "Chest", "Spine");
    Box(palette.Skin, new Vector3(0, 36.2f, 0), new Vector3(3.2f, 3.2f, 3.2f), "Neck", "Head");
    Box(palette.Skin, new Vector3(0, 41.4f, 0.2f), new Vector3(6.4f, 6.6f, 6.2f), "Head");
    Box(palette.Hair, new Vector3(0, 44.4f, -0.2f), new Vector3(6.8f, 2.4f, 6.6f), "Head");
    Box(palette.Hair, new Vector3(0, 42.6f, -2.6f), new Vector3(6.6f, 4.2f, 1.6f), "Head");
    if (!club)
    {
        Box(palette.Dark, new Vector3(0, 41.6f, 3.2f), new Vector3(6.2f, 1.5f, 0.7f), "Head");
        Box(palette.Metal, new Vector3(-1.6f, 41.6f, 3.45f), new Vector3(2.1f, 1.2f, 0.35f), "Head");
        Box(palette.Metal, new Vector3(1.6f, 41.6f, 3.45f), new Vector3(2.1f, 1.2f, 0.35f), "Head");
    }
    else
        Box(palette.Dark, new Vector3(0, 43.6f, 0), new Vector3(6.8f, 2.0f, 6.6f), "Head");

    Box(palette.Skin, new Vector3(-8.4f, 35.2f, 0), new Vector3(5.4f, 3.0f, 3.0f), "LeftArm", "LeftShoulder");
    Box(palette.Skin, new Vector3(-13.6f, 35.2f, 0), new Vector3(5.2f, 2.6f, 2.6f), "LeftForeArm", "LeftArm");
    Box(palette.Skin, new Vector3(-17.6f, 35.2f, 0), new Vector3(2.8f, 2.4f, 2.4f), "LeftHand");
    Box(palette.Skin, new Vector3(8.4f, 35.2f, 0), new Vector3(5.4f, 3.0f, 3.0f), "RightArm", "RightShoulder");
    Box(palette.Skin, new Vector3(13.6f, 35.2f, 0), new Vector3(5.2f, 2.6f, 2.6f), "RightForeArm", "RightArm");
    Box(palette.Skin, new Vector3(17.6f, 35.2f, 0), new Vector3(2.8f, 2.4f, 2.4f), "RightHand");

    Box(palette.Cloth, new Vector3(-2.4f, 14.4f, 0), new Vector3(3.4f, 9.0f, 3.6f), "LeftUpLeg", "Hips");
    Box(palette.Skin, new Vector3(-2.4f, 6.0f, 0), new Vector3(2.8f, 8.4f, 3.0f), "LeftLeg", "LeftUpLeg");
    Box(palette.Dark, new Vector3(-2.4f, 1.1f, 1.0f), new Vector3(3.0f, 2.2f, 4.6f), "LeftFoot");
    Box(palette.Cloth, new Vector3(2.4f, 14.4f, 0), new Vector3(3.4f, 9.0f, 3.6f), "RightUpLeg", "Hips");
    Box(palette.Skin, new Vector3(2.4f, 6.0f, 0), new Vector3(2.8f, 8.4f, 3.0f), "RightLeg", "RightUpLeg");
    Box(palette.Dark, new Vector3(2.4f, 1.1f, 1.0f), new Vector3(3.0f, 2.2f, 4.6f), "RightFoot");

    if (club)
    {
        Box(palette.Wood, new Vector3(20.4f, 35.2f, 0), new Vector3(10.5f, 1.6f, 1.6f), "Weapon");
        Box(palette.Metal, new Vector3(25.2f, 35.2f, 0), new Vector3(3.4f, 3.2f, 3.2f), "Weapon");
        Box(palette.Metal, new Vector3(25.2f, 37.0f, 0), new Vector3(0.7f, 1.6f, 0.7f), "Weapon");
        Box(palette.Metal, new Vector3(25.2f, 33.4f, 0), new Vector3(0.7f, 1.6f, 0.7f), "Weapon");
        Box(palette.Metal, new Vector3(25.2f, 35.2f, 1.8f), new Vector3(0.7f, 0.7f, 1.6f), "Weapon");
        Box(palette.Metal, new Vector3(25.2f, 35.2f, -1.8f), new Vector3(0.7f, 0.7f, 1.6f), "Weapon");
    }
    else
    {
        Box(palette.Metal, new Vector3(20.8f, 35.2f, 0), new Vector3(14.5f, 1.1f, 0.45f), "Weapon");
        Box(palette.Dark, new Vector3(14.6f, 35.2f, 0), new Vector3(2.4f, 1.8f, 1.8f), "Weapon");
        Box(palette.Metal, new Vector3(13.4f, 35.2f, 0), new Vector3(0.6f, 3.4f, 0.6f), "Weapon");
    }

    return mesh;
}

static void Animate(Dictionary<string, NodeBuilder> bones, float slashContact, bool club)
{
    Quaternion Rx(float deg) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, deg * MathF.PI / 180f);
    Quaternion Ry(float deg) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, deg * MathF.PI / 180f);
    Quaternion Rz(float deg) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, deg * MathF.PI / 180f);

    void Loop(string clip, float duration, Action<float> pose)
    {
        const int frames = 12;
        for (var i = 0; i <= frames; i++)
        {
            var t = duration * i / frames;
            pose(i / (float)frames);
            foreach (var bone in bones.Values)
                bone.UseRotation(clip).SetPoint(t, bone.LocalTransform.Rotation);
        }
        foreach (var bone in bones.Values)
            bone.WithLocalRotation(Quaternion.Identity);
    }

    void Once(string clip, float duration, Action<float> pose)
    {
        const int frames = 16;
        for (var i = 0; i <= frames; i++)
        {
            var u = i / (float)frames;
            pose(u);
            foreach (var bone in bones.Values)
                bone.UseRotation(clip).SetPoint(duration * u, bone.LocalTransform.Rotation);
        }
        foreach (var bone in bones.Values)
            bone.WithLocalRotation(Quaternion.Identity);
    }

    void Rest()
    {
        foreach (var bone in bones.Values)
            bone.WithLocalRotation(Quaternion.Identity);
        bones["LeftArm"].WithLocalRotation(Rz(-12));
        bones["RightArm"].WithLocalRotation(Rz(12));
        bones["LeftForeArm"].WithLocalRotation(Rz(-8));
        bones["RightForeArm"].WithLocalRotation(Rz(8));
    }

    Loop("idle", 1.0f, u =>
    {
        Rest();
        var breath = MathF.Sin(u * MathF.PI * 2) * 3f;
        bones["Chest"].WithLocalRotation(Rx(breath));
        bones["Head"].WithLocalRotation(Ry(MathF.Sin(u * MathF.PI * 2) * 4f));
    });

    Loop("walk", 0.7f, u =>
    {
        Rest();
        var swing = MathF.Sin(u * MathF.PI * 2);
        bones["LeftUpLeg"].WithLocalRotation(Rx(swing * 28));
        bones["RightUpLeg"].WithLocalRotation(Rx(-swing * 28));
        bones["LeftLeg"].WithLocalRotation(Rx(MathF.Max(0, -swing) * 22));
        bones["RightLeg"].WithLocalRotation(Rx(MathF.Max(0, swing) * 22));
        bones["LeftArm"].WithLocalRotation(Rz(-12) * Rx(-swing * 22));
        bones["RightArm"].WithLocalRotation(Rz(12) * Rx(swing * 22));
        bones["Hips"].WithLocalRotation(Ry(swing * 6));
    });

    Loop("run", 0.45f, u =>
    {
        Rest();
        var swing = MathF.Sin(u * MathF.PI * 2);
        bones["LeftUpLeg"].WithLocalRotation(Rx(swing * 42));
        bones["RightUpLeg"].WithLocalRotation(Rx(-swing * 42));
        bones["LeftLeg"].WithLocalRotation(Rx(MathF.Max(0, -swing) * 34));
        bones["RightLeg"].WithLocalRotation(Rx(MathF.Max(0, swing) * 34));
        bones["LeftArm"].WithLocalRotation(Rz(-18) * Rx(-swing * 36));
        bones["RightArm"].WithLocalRotation(Rz(18) * Rx(swing * 36));
        bones["Chest"].WithLocalRotation(Rx(10));
        bones["Hips"].WithLocalRotation(Ry(swing * 8));
    });

    Once("slash", 0.55f, u =>
    {
        Rest();
        float wind, strike, recover;
        if (u < slashContact * 0.55f)
        {
            wind = u / (slashContact * 0.55f);
            strike = 0;
            recover = 0;
        }
        else if (u < slashContact)
        {
            wind = 1;
            strike = (u - slashContact * 0.55f) / (slashContact * 0.45f);
            recover = 0;
        }
        else
        {
            wind = 1;
            strike = 1;
            recover = (u - slashContact) / Math.Max(0.001f, 1 - slashContact);
        }
        var yaw = -50 * wind + 130 * strike - 40 * recover;
        var arm = club ? 18 : 8;
        bones["Chest"].WithLocalRotation(Ry(yaw * 0.35f) * Rx(8 * strike));
        bones["RightArm"].WithLocalRotation(Rz(arm) * Ry(yaw) * Rx(-20 * wind + 10 * strike));
        bones["RightForeArm"].WithLocalRotation(Rz(8) * Rx(-25 * wind + 15 * strike));
        bones["Weapon"].WithLocalRotation(Rz(-10 * strike));
        bones["LeftArm"].WithLocalRotation(Rz(-20) * Rx(12 * wind));
        bones["Hips"].WithLocalRotation(Ry(yaw * 0.2f));
    });

    Once("jump", 0.6f, u =>
    {
        Rest();
        var crouch = u < 0.2f ? u / 0.2f : u > 0.8f ? (1 - u) / 0.2f : 0;
        var air = u is >= 0.2f and <= 0.8f ? 1 : 0;
        bones["LeftUpLeg"].WithLocalRotation(Rx(-18 * crouch - 12 * air));
        bones["RightUpLeg"].WithLocalRotation(Rx(-18 * crouch - 12 * air));
        bones["LeftLeg"].WithLocalRotation(Rx(28 * crouch + 18 * air));
        bones["RightLeg"].WithLocalRotation(Rx(28 * crouch + 18 * air));
        bones["LeftArm"].WithLocalRotation(Rz(-40 * air - 12));
        bones["RightArm"].WithLocalRotation(Rz(40 * air + 12));
        bones["Chest"].WithLocalRotation(Rx(-6 * air + 8 * crouch));
    });

    Once("hurt", 0.35f, u =>
    {
        Rest();
        var hit = u < 0.35f ? u / 0.35f : 1 - (u - 0.35f) / 0.65f;
        bones["Chest"].WithLocalRotation(Rx(-18 * hit) * Ry(-10 * hit));
        bones["Head"].WithLocalRotation(Rx(-12 * hit));
        bones["LeftArm"].WithLocalRotation(Rz(-30 * hit - 12));
        bones["RightArm"].WithLocalRotation(Rz(30 * hit + 12));
    });

    Once("knockdown", 0.7f, u =>
    {
        Rest();
        var fall = Math.Clamp(u / 0.55f, 0, 1);
        bones["Hips"].WithLocalRotation(Rx(-80 * fall));
        bones["Chest"].WithLocalRotation(Rx(-10 * fall));
        bones["Head"].WithLocalRotation(Rx(16 * fall));
        bones["LeftArm"].WithLocalRotation(Rz(-50 * fall));
        bones["RightArm"].WithLocalRotation(Rz(50 * fall));
        bones["LeftUpLeg"].WithLocalRotation(Rx(20 * fall));
        bones["RightUpLeg"].WithLocalRotation(Rx(12 * fall));
    });
}

static Palette IdoPalette() => new(
    Skin: Mat("skin", 0.86f, 0.68f, 0.50f),
    Cloth: Mat("shorts", 0.16f, 0.32f, 0.78f),
    Hair: Mat("hair", 0.72f, 0.74f, 0.78f),
    Dark: Mat("dark", 0.08f, 0.08f, 0.10f),
    Metal: Mat("metal", 0.78f, 0.80f, 0.84f, metallic: 0.7f),
    Wood: Mat("wood", 0.45f, 0.28f, 0.14f));

static Palette HeningerPalette() => new(
    Skin: Mat("skin", 0.80f, 0.60f, 0.44f),
    Cloth: Mat("tunic", 0.72f, 0.16f, 0.14f),
    Hair: Mat("hair", 0.18f, 0.12f, 0.08f),
    Dark: Mat("leather", 0.28f, 0.16f, 0.10f),
    Metal: Mat("metal", 0.55f, 0.55f, 0.58f, metallic: 0.55f),
    Wood: Mat("wood", 0.42f, 0.26f, 0.12f));

static MaterialBuilder Mat(string name, float r, float g, float b, float metallic = 0.05f) =>
    new MaterialBuilder(name)
        .WithMetallicRoughnessShader()
        .WithBaseColor(new Vector4(r, g, b, 1))
        .WithMetallicRoughness(metallic, 0.55f)
        .WithDoubleSide(true);

readonly record struct Palette(
    MaterialBuilder Skin, MaterialBuilder Cloth, MaterialBuilder Hair,
    MaterialBuilder Dark, MaterialBuilder Metal, MaterialBuilder Wood);
