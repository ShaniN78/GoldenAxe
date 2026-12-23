using System;

namespace GoldenAxe;

/// <summary>Shared Cook-Torrance Live 3D lighting for the software rasterizer and GPU fallback path.</summary>
internal static class Live3DShading
{
    public static readonly StageLighting Fallback = new(
        0.32f, 0.28f, 0.24f, 1.30f, 1.14f, 0.88f, -0.40f, 0.76f, -0.52f,
        1.00f, 0.95f, 0.82f, 0.44f, 1.04f, 1.00f, 0.94f, 0.12f, false, false);

    public static void Shade(in StageLighting stage, PointLight[] lights, int lightCount,
        float nx, float ny, float nz, float wx, float wy, float wz,
        float albedoR, float albedoG, float albedoB, bool flash, bool metal,
        out float litR, out float litG, out float litB) =>
        Shade(stage, lights, lightCount, nx, ny, nz, wx, wy, wz, albedoR, albedoG, albedoB, flash,
            metal ? 0.88f : 0.04f, metal ? 0.28f : 0.58f, out litR, out litG, out litB);

    public static void Shade(in StageLighting stage, PointLight[] lights, int lightCount,
        float nx, float ny, float nz, float wx, float wy, float wz,
        float albedoR, float albedoG, float albedoB, bool flash, float metallic, float roughness,
        out float litR, out float litG, out float litB)
    {
        var len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
        if (len > 1e-6f)
        {
            nx /= len;
            ny /= len;
            nz /= len;
        }

        albedoR = SrgbToLinear(albedoR);
        albedoG = SrgbToLinear(albedoG);
        albedoB = SrgbToLinear(albedoB);
        metallic = Math.Clamp(metallic, 0f, 1f);
        roughness = Math.Clamp(roughness, 0.045f, 1f);

        var hemi = Math.Clamp(ny * 0.5f + 0.5f, 0f, 1f);
        var skyR = stage.AmbientR * 0.72f + 0.10f;
        var skyG = stage.AmbientG * 0.78f + 0.12f;
        var skyB = stage.AmbientB * 0.92f + 0.16f;
        var gndR = stage.AmbientR * 0.38f + 0.06f;
        var gndG = stage.AmbientG * 0.30f + 0.04f;
        var gndB = stage.AmbientB * 0.24f + 0.03f;
        var irrR = Lerp(gndR, skyR, hemi);
        var irrG = Lerp(gndG, skyG, hemi);
        var irrB = Lerp(gndB, skyB, hemi);

        var sl = MathF.Sqrt(stage.SunX * stage.SunX + stage.SunY * stage.SunY + stage.SunZ * stage.SunZ);
        var lx = stage.SunX / Math.Max(sl, 1e-5f);
        var ly = stage.SunY / Math.Max(sl, 1e-5f);
        var lz = -stage.SunZ / Math.Max(sl, 1e-5f);

        var viewX = 0f;
        var viewY = 0.18f;
        var viewZ = 1f;
        var vl = MathF.Sqrt(viewX * viewX + viewY * viewY + viewZ * viewZ);
        viewX /= vl; viewY /= vl; viewZ /= vl;

        EvalBrdf(nx, ny, nz, lx, ly, lz, viewX, viewY, viewZ, albedoR, albedoG, albedoB, metallic, roughness,
            out var dR, out var dG, out var dB, out var sR, out var sG, out var sB, out var ndotl);

        var sunR = stage.SunR * 0.92f;
        var sunG = stage.SunG * 0.82f;
        var sunB = stage.SunB * 0.68f;
        SpecularIbl(nx, ny, nz, viewX, viewY, viewZ, albedoR, albedoG, albedoB, metallic, roughness,
            skyR, skyG, skyB, gndR, gndG, gndB, irrR, irrG, irrB,
            out var iblR, out var iblG, out var iblB);
        var litR0 = albedoR * irrR * (1f - metallic) + iblR + (dR + sR) * sunR * ndotl;
        var litG0 = albedoG * irrG * (1f - metallic) + iblG + (dG + sG) * sunG * ndotl;
        var litB0 = albedoB * irrB * (1f - metallic) + iblB + (dB + sB) * sunB * ndotl;

        var ndotv = Math.Max(nx * viewX + ny * viewY + nz * viewZ, 0f);
        var rim = MathF.Pow(1f - ndotv, 3.1f) * stage.RimStrength * 0.28f;
        litR0 += stage.RimR * rim;
        litG0 += stage.RimG * rim;
        litB0 += stage.RimB * rim;

        if (lights != null)
        {
            for (var i = 0; i < lightCount; i++)
            {
                ref readonly var light = ref lights[i];
                var dx = wx - light.X;
                var dy = wy - light.Y;
                var dz = wz - light.Z;
                var distSq = dx * dx + dy * dy + dz * dz;
                var radiusSq = light.Radius * light.Radius;
                if (distSq >= radiusSq)
                    continue;
                var dist = MathF.Sqrt(distSq);
                var atten = 1f - dist / light.Radius;
                atten *= atten * light.Intensity * 0.55f;
                var plx = dist > 1e-4f ? -dx / dist : 0f;
                var ply = dist > 1e-4f ? -dy / dist : 1f;
                var plz = dist > 1e-4f ? -dz / dist : 0f;
                EvalBrdf(nx, ny, nz, plx, ply, plz, viewX, viewY, viewZ, albedoR, albedoG, albedoB, metallic, roughness,
                    out var pdR, out var pdG, out var pdB, out var psR, out var psG, out var psB, out var pndotl);
                litR0 += (pdR + psR) * light.R * atten * pndotl;
                litG0 += (pdG + psG) * light.G * atten * pndotl;
                litB0 += (pdB + psB) * light.B * atten * pndotl;
            }
        }

        if (flash)
        {
            litR0 = litR0 * 0.35f + 0.65f;
            litG0 = litG0 * 0.35f + 0.65f;
            litB0 = litB0 * 0.35f + 0.65f;
        }

        ToneMap(litR0, litG0, litB0, out var tmR, out var tmG, out var tmB);
        litR = LinearToSrgb(tmR);
        litG = LinearToSrgb(tmG);
        litB = LinearToSrgb(tmB);
    }

    public static void ToneMap(float r, float g, float b, out float outR, out float outG, out float outB)
    {
        outR = Aces(Math.Max(r, 0f) * 0.92f);
        outG = Aces(Math.Max(g, 0f) * 0.92f);
        outB = Aces(Math.Max(b, 0f) * 0.92f);
    }

    public static float SrgbToLinear(float c) => MathF.Pow(Math.Clamp(c, 0f, 1f), 2.2f);

    public static float LinearToSrgb(float c) => MathF.Pow(Math.Clamp(c, 0f, 1f), 1f / 2.2f);

    public static void PerturbNormal(
        float nx, float ny, float nz,
        float p0x, float p0y, float p0z, float p1x, float p1y, float p1z, float p2x, float p2y, float p2z,
        float u0, float v0, float u1, float v1, float u2, float v2,
        float mapR, float mapG, float mapB, float scale,
        out float ox, out float oy, out float oz)
    {
        var e1x = p1x - p0x; var e1y = p1y - p0y; var e1z = p1z - p0z;
        var e2x = p2x - p0x; var e2y = p2y - p0y; var e2z = p2z - p0z;
        var du1 = u1 - u0; var dv1 = v1 - v0;
        var du2 = u2 - u0; var dv2 = v2 - v0;
        var det = du1 * dv2 - du2 * dv1;
        float tx, ty, tz, bx, by, bz;
        if (!float.IsFinite(det) || MathF.Abs(det) < 1e-8f)
        {
            ox = nx; oy = ny; oz = nz;
            return;
        }
        var inv = 1f / det;
        tx = (e1x * dv2 - e2x * dv1) * inv;
        ty = (e1y * dv2 - e2y * dv1) * inv;
        tz = (e1z * dv2 - e2z * dv1) * inv;
        bx = (e2x * du1 - e1x * du2) * inv;
        by = (e2y * du1 - e1y * du2) * inv;
        bz = (e2z * du1 - e1z * du2) * inv;
        var tlen = MathF.Sqrt(tx * tx + ty * ty + tz * tz);
        if (tlen > 1e-6f) { tx /= tlen; ty /= tlen; tz /= tlen; }
        var blen = MathF.Sqrt(bx * bx + by * by + bz * bz);
        if (blen > 1e-6f) { bx /= blen; by /= blen; bz /= blen; }
        var mx = (mapR * 2f - 1f) * scale;
        var my = (mapG * 2f - 1f) * scale;
        var mz = mapB * 2f - 1f;
        ox = tx * mx + bx * my + nx * mz;
        oy = ty * mx + by * my + ny * mz;
        oz = tz * mx + bz * my + nz * mz;
        var nlen2 = ox * ox + oy * oy + oz * oz;
        if (!float.IsFinite(nlen2) || nlen2 < 1e-8f) { ox = nx; oy = ny; oz = nz; }
        else
        {
            var nlen = MathF.Sqrt(nlen2);
            ox /= nlen; oy /= nlen; oz /= nlen;
        }
    }

    private static void SpecularIbl(
        float nx, float ny, float nz, float vx, float vy, float vz,
        float albedoR, float albedoG, float albedoB, float metallic, float roughness,
        float skyR, float skyG, float skyB, float gndR, float gndG, float gndB,
        float irrR, float irrG, float irrB,
        out float outR, out float outG, out float outB)
    {
        var ndotv = Math.Max(nx * vx + ny * vy + nz * vz, 0f);
        var rx = -vx + 2f * ndotv * nx;
        var ry = -vy + 2f * ndotv * ny;
        var rz = -vz + 2f * ndotv * nz;
        SampleEnv(rx, ry, rz, skyR, skyG, skyB, gndR, gndG, gndB, out var envR, out var envG, out var envB);
        envR = Lerp(envR, irrR, roughness);
        envG = Lerp(envG, irrG, roughness);
        envB = Lerp(envB, irrB, roughness);
        var f0R = Lerp(0.04f, albedoR, metallic);
        var f0G = Lerp(0.04f, albedoG, metallic);
        var f0B = Lerp(0.04f, albedoB, metallic);
        var fR = FresnelRoughness(ndotv, f0R, roughness);
        var fG = FresnelRoughness(ndotv, f0G, roughness);
        var fB = FresnelRoughness(ndotv, f0B, roughness);
        outR = envR * fR;
        outG = envG * fG;
        outB = envB * fB;
    }

    private static void SampleEnv(float rx, float ry, float rz,
        float skyR, float skyG, float skyB, float gndR, float gndG, float gndB,
        out float outR, out float outG, out float outB)
    {
        _ = rx;
        _ = rz;
        var specSkyR = skyR * 1.32f + 0.20f;
        var specSkyG = skyG * 1.32f + 0.22f;
        var specSkyB = skyB * 1.38f + 0.26f;
        var horizonR = Lerp(gndR, specSkyR, 0.52f) * 1.12f + 0.10f;
        var horizonG = Lerp(gndG, specSkyG, 0.52f) * 1.12f + 0.11f;
        var horizonB = Lerp(gndB, specSkyB, 0.52f) * 1.12f + 0.13f;
        var up = Math.Clamp(ry, -1f, 1f);
        if (up >= 0f)
        {
            outR = Lerp(horizonR, specSkyR, up);
            outG = Lerp(horizonG, specSkyG, up);
            outB = Lerp(horizonB, specSkyB, up);
        }
        else
        {
            outR = Lerp(horizonR, gndR * 0.92f, -up);
            outG = Lerp(horizonG, gndG * 0.92f, -up);
            outB = Lerp(horizonB, gndB * 0.92f, -up);
        }
    }

    private static float FresnelRoughness(float ndotv, float f0, float roughness)
    {
        var grazing = Math.Max(1f - roughness, f0);
        return f0 + (grazing - f0) * MathF.Pow(1f - Math.Clamp(ndotv, 0f, 1f), 5f);
    }

    private static void EvalBrdf(
        float nx, float ny, float nz, float lx, float ly, float lz, float vx, float vy, float vz,
        float albedoR, float albedoG, float albedoB, float metallic, float roughness,
        out float dR, out float dG, out float dB, out float sR, out float sG, out float sB, out float ndotl)
    {
        ndotl = Math.Max(nx * lx + ny * ly + nz * lz, 0f);
        var ndotv = Math.Max(nx * vx + ny * vy + nz * vz, 0.001f);
        var hx = lx + vx; var hy = ly + vy; var hz = lz + vz;
        var hl = MathF.Sqrt(hx * hx + hy * hy + hz * hz);
        if (hl > 1e-5f) { hx /= hl; hy /= hl; hz /= hl; }
        var ndoth = Math.Max(nx * hx + ny * hy + nz * hz, 0f);
        var vdoth = Math.Max(vx * hx + vy * hy + vz * hz, 0f);
        var D = DistributionGGX(ndoth, roughness);
        var G = GeometrySmith(ndotv, ndotl, roughness);
        var f0R = Lerp(0.04f, albedoR, metallic);
        var f0G = Lerp(0.04f, albedoG, metallic);
        var f0B = Lerp(0.04f, albedoB, metallic);
        var fR = Fresnel(vdoth, f0R);
        var fG = Fresnel(vdoth, f0G);
        var fB = Fresnel(vdoth, f0B);
        var spec = D * G / Math.Max(4f * ndotv * ndotl, 0.001f);
        sR = spec * fR;
        sG = spec * fG;
        sB = spec * fB;
        var kd = (1f - metallic);
        dR = (1f - fR) * kd * albedoR / MathF.PI;
        dG = (1f - fG) * kd * albedoG / MathF.PI;
        dB = (1f - fB) * kd * albedoB / MathF.PI;
    }

    private static float DistributionGGX(float ndoth, float roughness)
    {
        var a = roughness * roughness;
        var a2 = a * a;
        var d = ndoth * ndoth * (a2 - 1f) + 1f;
        return a2 / Math.Max(MathF.PI * d * d, 1e-5f);
    }

    private static float GeometrySmith(float ndotv, float ndotl, float roughness)
    {
        var r = roughness + 1f;
        var k = r * r / 8f;
        var gv = ndotv / (ndotv * (1f - k) + k);
        var gl = ndotl / (ndotl * (1f - k) + k);
        return gv * gl;
    }

    private static float Fresnel(float vdoth, float f0) =>
        f0 + (1f - f0) * MathF.Pow(1f - vdoth, 5f);

    private static float Aces(float x)
    {
        const float a = 2.51f, b = 0.03f, c = 2.43f, d = 0.59f, e = 0.14f;
        return Math.Clamp((x * (a * x + b)) / (x * (c * x + d) + e), 0f, 1f);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}
