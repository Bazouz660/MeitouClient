using Meitou.Data.World;

namespace Meitou.Game.Rendering.Foliage;

/// <summary>
/// The <c>grassclumps</c> switch (docs/render-foliage.md "Grass clumps"): turns Kenshi's flat one- and two-plane vertical grass cards into
/// multi-plane arched 3D rosettes (six near planes, four far/traced planes) with offset centres, per-plane scale variation, organic base fade,
/// outward arching and mixed sibling textures where compatible grass types share a zone.
/// </summary>
public static class GrassClumps
{
    #region Switch and counts

    /// <summary>
    /// Whether grass renders as arched, offset multi-plane clumps with organic base fade instead of the original one- or two-plane vertical cards.
    /// </summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>
    /// Planes per blade when <see cref="Enabled"/> is on for near clumps of sparse/normal grass (three inner upright-arching body planes plus three
    /// shorter, strongly splayed outer planes, upgrading both one-plane and two-plane grass records).
    /// </summary>
    public const int ClumpPlanes = 6;

    /// <summary>
    /// Planes per blade when <see cref="Enabled"/> is on for far 1x1 clumps and ray-traced grass BLAS cards of sparse/normal grass (three inner
    /// body planes plus one outer plane).
    /// </summary>
    public const int FarClumpPlanes = 4;

    /// <summary>
    /// Planes per blade when <see cref="Enabled"/> is on for dense carpet grass records (<see cref="DenseCoverage"/> &lt; coverage &lt;=
    /// <see cref="MaxClumpCoverage"/>, e.g. swamp/greenbeach carpets): three 120-degree arched planes cap overdraw at half of the six-plane rosette.
    /// </summary>
    public const int DenseClumpPlanes = 3;

    /// <summary>
    /// Mean quad area times blades per square unit above which clumps step down from six near / four far planes to <see cref="DenseClumpPlanes"/>.
    /// </summary>
    public const float DenseCoverage = 3.5f;

    /// <summary>
    /// Mean quad area times blades per square unit above which a grass patch keeps its original card layout (skipping clumping): prevents
    /// ultra-dense volumetric cloud grasses like Gut's <c>WiryThorns-Whiteblue</c> (coverage ~16.4) from multiplying overdraw or BLAS memory.
    /// </summary>
    public const float MaxClumpCoverage = 10.0f;

    /// <summary>
    /// Vertices per blade when <see cref="Enabled"/> is on for far 1x1 clump planes (six per plane).
    /// </summary>
    public const int ClumpVertices = FarClumpPlanes * 6;

    /// <summary>
    /// Vertices per blade when <see cref="Enabled"/> is on for near arched 1x2 clump strips (two vertical quads = 12 vertices per plane).
    /// </summary>
    public const int CurvedVertices = ClumpPlanes * 12;

    /// <summary>
    /// First-vertex offset inside a patch row's 128-vertex block that selects the 1x2 arched strip layout in <see cref="FoliageShaders.GrassVertex"/>
    /// and <see cref="FoliageShaders.GrassMotionVertex"/>.
    /// </summary>
    public const uint CurvedFirstVertex = 32;

    /// <summary>
    /// Ground distance (world units) within which clump pages draw as 1x2 arched strips (6 planes for normal grass, 3 for dense carpets); between
    /// <see cref="CurvedReach"/> and <see cref="MidReach"/> pages draw as 4-plane (or 3-plane dense) 1x1 clumps, and past <see cref="MidReach"/>
    /// drop to 2-plane 1x1 clumps (matching vanilla <c>CrossQuads</c> vertex cost).
    /// </summary>
    public const float CurvedReach = 300f;

    /// <summary>
    /// Ground distance (world units) past which far clump pages drop to 2-plane 1x1 clumps (12 vertices per blade).
    /// </summary>
    public const float MidReach = 650f;

    /// <summary>
    /// Estimated ground-plane quad area per square world unit for <paramref name="grass"/> at density setting 1 (<c>PerSquareUnit × meanW × meanH</c>).
    /// </summary>
    internal static float Coverage(FoliageGrass grass)
    {
        float w = 0.5f * (grass.QuadMinWidth + grass.QuadMaxWidth);
        float h = 0.5f * (grass.QuadMinHeight + grass.QuadMaxHeight);
        return grass.PerSquareUnit * w * h;
    }

    /// <summary>
    /// Whether <paramref name="grass"/> should render as arched 3D clumps under the current <see cref="Enabled"/> state (skips ultra-dense cloud
    /// patches above <see cref="MaxClumpCoverage"/>).
    /// </summary>
    internal static bool AppliesTo(FoliageGrass grass) => Enabled && Coverage(grass) <= MaxClumpCoverage;

    /// <summary>
    /// Planes drawn per blade for far 1x1 draws and ray-traced BLAS cards of <paramref name="grass"/>.
    /// </summary>
    internal static int FarPlanesFor(FoliageGrass grass) =>
        !AppliesTo(grass) ? (grass.CrossQuads ? 2 : 1)
        : Coverage(grass) > DenseCoverage ? DenseClumpPlanes
        : FarClumpPlanes;

    /// <summary>
    /// Planes drawn per blade for near 1x2 arched draws of <paramref name="grass"/>.
    /// </summary>
    internal static int NearPlanesFor(FoliageGrass grass) =>
        !AppliesTo(grass) ? (grass.CrossQuads ? 2 : 1)
        : Coverage(grass) > DenseCoverage ? DenseClumpPlanes
        : ClumpPlanes;

    /// <summary>
    /// Vertices drawn per blade for far 1x1 draws of <paramref name="grass"/>.
    /// </summary>
    internal static uint VerticesFor(FoliageGrass grass) => (uint)(FarPlanesFor(grass) * 6);

    /// <summary>
    /// Vertices drawn per blade for near 1x2 arched draws of <paramref name="grass"/> (equal to <see cref="VerticesFor"/> when clumping is skipped).
    /// </summary>
    internal static uint NearVerticesFor(FoliageGrass grass) =>
        AppliesTo(grass) ? (uint)(NearPlanesFor(grass) * 12) : VerticesFor(grass);

    /// <summary>
    /// Vertex count and first-vertex offset for a grass page of <paramref name="grass"/> at ground distance <paramref name="distance"/> from the eye.
    /// </summary>
    internal static (uint Vertices, uint FirstVertex) DrawRange(FoliageGrass grass, float distance)
    {
        if (!AppliesTo(grass)) return (VerticesFor(grass), 0u);
        if (distance < CurvedReach) return (NearVerticesFor(grass), CurvedFirstVertex);
        uint farVerts = VerticesFor(grass);
        return (distance >= MidReach ? Math.Min(farVerts, 12u) : farVerts, 0u);
    }

    #endregion

    #region Sibling sprite selection

    /// <summary>
    /// Minimum and maximum size and density ratios for a sibling grass patch to share its sprite on secondary clump planes without changing biome
    /// species balance.
    /// </summary>
    const float MinSizeRatio = 0.65f, MaxSizeRatio = 1.55f, MinDensityRatio = 0.35f, MaxDensityRatio = 2.85f;

    /// <summary>
    /// For each patch of a zone, picks up to two compatible sibling patch indices (<c>-1</c> when none) whose sprites can be mixed onto the
    /// secondary planes of a 3D clump: same <see cref="FoliageLayer"/> and coverage channel (never crossing biome or overlay-channel boundaries),
    /// distinct sprite path, matching colour map, compatible density and quad dimensions, preferring the closest size.
    /// </summary>
    internal static (int First, int Second)[] FindSiblings(IReadOnlyList<FoliageGrassPatch> patches)
    {
        var result = new (int First, int Second)[patches.Count];
        for (int i = 0; i < patches.Count; i++) result[i] = PickFor(patches, i);
        return result;
    }

    /// <summary>
    /// Picks the best two distinct-sprite siblings in <paramref name="patches"/> for patch <paramref name="index"/>.
    /// </summary>
    static (int First, int Second) PickFor(IReadOnlyList<FoliageGrassPatch> patches, int index)
    {
        var target = patches[index];
        var grass = target.Grass;
        if (string.IsNullOrEmpty(grass.Sprite)) return (-1, -1);

        int first = BestMatch(patches, index, excludedSprite: null);
        if (first < 0) return (-1, -1);

        int second = BestMatch(patches, index, excludedSprite: patches[first].Grass.Sprite);
        return (first, second);
    }

    /// <summary>
    /// Lowest-scoring compatible sibling patch index for <paramref name="index"/> whose sprite differs from both its own and
    /// <paramref name="excludedSprite"/>; <c>-1</c> when none matches.
    /// </summary>
    static int BestMatch(IReadOnlyList<FoliageGrassPatch> patches, int index, string? excludedSprite)
    {
        var target = patches[index];
        var grass = target.Grass;
        string targetSprite = grass.Sprite!;
        string targetColour = grass.ColourMap ?? "";
        float targetH = MathF.Max(grass.QuadMaxHeight, 1e-3f);
        float targetW = MathF.Max(grass.QuadMaxWidth, 1e-3f);
        float targetD = MathF.Max(grass.Density, 1e-4f);

        int best = -1;
        float bestScore = float.PositiveInfinity;
        for (int j = 0; j < patches.Count; j++)
        {
            if (j == index) continue;

            var candidate = patches[j];
            if (!ReferenceEquals(candidate.Layer, target.Layer) || candidate.Channel != target.Channel) continue;

            var other = candidate.Grass;
            if (string.IsNullOrEmpty(other.Sprite)) continue;
            if (string.Equals(other.Sprite, targetSprite, StringComparison.OrdinalIgnoreCase)) continue;
            if (excludedSprite is not null && string.Equals(other.Sprite, excludedSprite, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.Equals(other.ColourMap ?? "", targetColour, StringComparison.OrdinalIgnoreCase)) continue;

            float hRatio = other.QuadMaxHeight / targetH;
            float wRatio = other.QuadMaxWidth / targetW;
            float dRatio = other.Density / targetD;
            if (hRatio < MinSizeRatio || hRatio > MaxSizeRatio || wRatio < MinSizeRatio || wRatio > MaxSizeRatio
                || dRatio < MinDensityRatio || dRatio > MaxDensityRatio)
                continue;

            float score = MathF.Abs(MathF.Log(hRatio)) + MathF.Abs(MathF.Log(wRatio)) + 0.5f * MathF.Abs(MathF.Log(dRatio));
            if (score < bestScore)
            {
                bestScore = score;
                best = j;
            }
        }

        return best;
    }

    #endregion

    #region Shared GLSL

    /// <summary>
    /// Deterministic per-blade, per-plane clump geometry shared identically by <see cref="FoliageShaders.GrassVertex"/>,
    /// <see cref="FoliageShaders.GrassMotionVertex"/> and <see cref="Gi.TracedGrass.Expand"/> so colour, depth-first, temporal motion vectors and
    /// ray-traced shadows place every card identically. Near pages (<c>curved == true</c>) evaluate a 1x2 arched strip with a shared radial dome
    /// normal; far pages and ray-traced cards evaluate the matching 1x1 arched plane.
    /// </summary>
    internal const string Glsl = """

        uint grassClumpHash(uint x)
        {
            x ^= x >> 16u;
            x *= 0x7feb352du;
            x ^= x >> 15u;
            x *= 0x846ca68bu;
            x ^= x >> 16u;
            return x;
        }
        void grassClumpVertex(uvec3 qpos, uint sy, uint quad, float u, float v, float baseYaw, float baseWidth, float baseHeight, float widen,
            bool clumps, bool curved, out vec3 localPos, out vec2 uvOut, out vec3 normalOut, out vec2 footXzOut, out float heightOut, out float tintOut)
        {
            float h = 1.0 - v;
            if (!clumps)
            {
                float yaw = baseYaw + (quad == 1u ? 1.5707963 : 0.0);
                vec3 side = vec3(cos(yaw), 0.0, sin(yaw));
                vec3 foot = side * (u - 0.5) * (baseWidth * widen);
                localPos = foot + vec3(0.0, h * baseHeight, 0.0);
                uvOut = vec2(u, v);
                normalOut = vec3(0.0, 1.0, 0.0);
                footXzOut = foot.xz;
                heightOut = baseHeight;
                tintOut = 1.0;
                return;
            }
            uint h0 = grassClumpHash(qpos.x ^ (qpos.z * 73856093u) ^ (sy * 19349663u) ^ (quad * 83492791u));
            uint h1 = grassClumpHash(h0 ^ 0x9e3779b9u);
            uint h2 = grassClumpHash(h1 ^ 0x85ebca6bu);
            float rYaw = float(h0 & 1023u) * (1.0 / 1023.0);
            float rW = float((h0 >> 10u) & 1023u) * (1.0 / 1023.0);
            float rH = float((h0 >> 20u) & 1023u) * (1.0 / 1023.0);
            bool flipU = ((h0 >> 30u) & 1u) != 0u;
            float rOffOut = float(h1 & 1023u) * (1.0 / 1023.0);
            float rOffSide = float((h1 >> 10u) & 1023u) * (1.0 / 1023.0);
            float rTilt = float((h1 >> 20u) & 1023u) * (1.0 / 1023.0);
            float rRoll = float(h2 & 1023u) * (1.0 / 1023.0);
            float rTint = float((h2 >> 10u) & 1023u) * (1.0 / 1023.0);
            // Six planes arranged as a two-tier botanical rosette with zero parallel planes: three taller upright-arching inner planes at
            // 0/120/240 deg plus three shorter, strongly splayed outer skirt planes at 90/210/330 deg (exact 30 deg intermediate orientations).
            // Near pages (curved == true) draw all 6 as 1x2 arched strips; far pages and ray-traced BLAS cards draw planes 0..3 as 1x1 planes.
            bool outer = quad >= 3u;
            float ringIdx = outer ? float(quad - 3u) : float(quad);
            float stepAngle = ringIdx * 2.0943951 + (outer ? 1.5707963 : 0.0);
            float yaw = baseYaw + stepAngle + (rYaw - 0.5) * 0.42;
            vec3 side = vec3(cos(yaw), 0.0, sin(yaw));
            vec3 outward = vec3(-sin(yaw), 0.0, cos(yaw));
            float width = baseWidth * (outer ? mix(0.72, 0.94, rW) : mix(0.68, 0.88, rW)) * widen;
            float height = baseHeight * (outer ? mix(0.56, 0.82, rH) : mix(0.84, 1.10, rH));
            vec3 offsetXz = outer
                ? (outward * (mix(0.02, 0.12, rOffOut) * baseWidth) + side * ((rOffSide - 0.5) * 0.16 * baseWidth))
                : (outward * ((rOffOut - 0.5) * 0.14 * baseWidth) + side * ((rOffSide - 0.5) * 0.14 * baseWidth));
            float baseSink = 0.05 * height;
            float archFrac = outer ? mix(0.44, 0.74, rTilt) : mix(0.16, 0.34, rTilt);
            float archDist = min(archFrac * height, 0.70 * baseWidth);
            float roll = (rRoll - 0.5) * 0.14 * min(height, baseWidth);
            float bendCurve = curved ? (outer ? (0.25 * h + 0.75 * h * h) : (h * h)) : h;
            vec3 foot = offsetXz + side * ((u - 0.5) * width);
            localPos = foot
                + side * (roll * bendCurve)
                + outward * (archDist * bendCurve)
                + vec3(0.0, height * h - 0.20 * archDist * bendCurve - baseSink, 0.0);
            vec3 dome = normalize(vec3(localPos.x, max(localPos.y + baseSink, 0.0) + 0.75 * baseHeight, localPos.z));
            normalOut = normalize(mix(vec3(0.0, 1.0, 0.0), dome, 0.42));
            uvOut = vec2(flipU ? 1.0 - u : u, v);
            footXzOut = foot.xz;
            heightOut = height;
            tintOut = mix(0.92, 1.08, rTint);
        }

        """;

    /// <summary>
    /// Shared fragment base-fade helper included by <see cref="FoliageShaders.GrassFragment"/> and <see cref="FoliageShaders.GrassMotionFragment"/>
    /// so depth prepass, colour pass and temporal motion vectors dissolve card bases identically: rounds off rectangular bottom corners along an
    /// organic stem-shaped contour with interleaved gradient noise dither (or smooth alpha-to-coverage under MSAA).
    /// </summary>
    internal const string BaseFadeGlsl = """

        float grassStemHash(float x)
        {
            x = fract(x * 0.1031);
            x *= x + 33.33;
            return fract(x * (x + x));
        }
        float grassBaseFade(vec2 uv, uint plane)
        {
            if (uv.y <= 0.66) return 1.0;
            float h = 1.0 - clamp(uv.y, 0.0, 1.0);
            float edgeU = abs(uv.x * 2.0 - 1.0);
            float band = mix(0.14, 0.34, edgeU * edgeU);
            if (h >= band) return 1.0;
            float sx = uv.x * 22.0 + float(plane) * 7.31;
            float i0 = floor(sx), f = fract(sx);
            f = f * f * (3.0 - 2.0 * f);
            float stemVar = mix(grassStemHash(i0), grassStemHash(i0 + 1.0), f);
            float t = clamp(h / max(band, 1e-4), 0.0, 1.0);
            return smoothstep(stemVar * 0.45, 0.55 + stemVar * 0.45, t);
        }
        float grassBaseDither()
        {
            return fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715))));
        }

        """;

    #endregion
}
