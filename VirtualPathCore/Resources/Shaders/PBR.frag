#version 300 es

precision highp float;

in vec3 VS_WorldPos;
in vec3 VS_Normal;
in vec2 VS_UV;
in mat3 VS_TBN;

layout(location = 0) out vec4 Out_Color;

uniform vec4 Albedo;
uniform float Metallic;
uniform float Roughness;
uniform vec3 Emissive;
uniform float EmissiveIntensity;
uniform int Detail;
uniform float DetailScale;
uniform float AmbientIntensity;
uniform float Exposure;

uniform vec3 Light0Dir;
uniform vec3 Light0Color;
uniform float Light0Intensity;

uniform int PointLightCount;
uniform vec3 PointLightPositions[4];
uniform vec3 PointLightColors[4];
uniform float PointLightIntensities[4];

uniform vec3 CameraPos;

uniform int HasAlbedoMap;
uniform sampler2D AlbedoMap;
uniform int HasNormalMap;
uniform sampler2D NormalMap;

// Live section plane: fragments on the positive side of the plane are discarded.
uniform int ClipEnabled;
uniform vec4 ClipPlane;

// Directional shadow map (packed 24-bit depth in RGBA8, rendered by Shadow.frag).
uniform int ShadowEnabled;
uniform float ShadowStrength;
uniform float ShadowTexelSize;
uniform mat4 LightViewProj;
uniform sampler2D ShadowMap;

const float PI = 3.14159265359;
const float SHADOW_BIAS = 0.0014;

// ---------------------------------------------------------------------------
// Noise / procedural surface detail
// ---------------------------------------------------------------------------

float hash21(vec2 p)
{
    p = fract(p * vec2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return fract(p.x * p.y);
}

float vnoise(vec2 p)
{
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = hash21(i);
    float b = hash21(i + vec2(1.0, 0.0));
    float c = hash21(i + vec2(0.0, 1.0));
    float d = hash21(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}

float fbm3(vec2 p)
{
    float value = 0.0;
    float amplitude = 0.5;
    for (int i = 0; i < 3; i++)
    {
        value += amplitude * vnoise(p);
        p = p * 2.03 + vec2(17.1, 9.2);
        amplitude *= 0.5;
    }
    return value;
}

void ApplyDetail(inout vec3 baseColor, inout float roughness, inout vec3 N, inout vec3 emissive,
                 vec3 geometricNormal, vec3 worldPos, int kind, float scale)
{
    vec3 a = abs(geometricNormal);
    vec2 uv;
    vec3 T;
    vec3 B;
    if (a.y > 0.6)
    {
        uv = worldPos.xz;
        T = vec3(1.0, 0.0, 0.0);
        B = vec3(0.0, 0.0, 1.0);
    }
    else if (a.x > a.z)
    {
        uv = worldPos.zy;
        T = vec3(0.0, 0.0, 1.0);
        B = vec3(0.0, 1.0, 0.0);
    }
    else
    {
        uv = worldPos.xy;
        T = vec3(1.0, 0.0, 0.0);
        B = vec3(0.0, 1.0, 0.0);
    }
    uv *= max(scale, 0.05);

    float bump = 0.0;

    if (kind == 1) // brushed metal: fine anisotropic streaks
    {
        float grain = fbm3(vec2(uv.x * 2.0, uv.y * 34.0));
        float fine = vnoise(vec2(uv.x * 7.0, uv.y * 96.0));
        baseColor *= 0.78 + 0.40 * grain + 0.10 * (fine - 0.5);
        roughness = clamp(roughness + (grain - 0.5) * 0.20 + (fine - 0.5) * 0.08, 0.04, 1.0);
        bump = grain;
    }
    else if (kind == 2) // painted metal: gentle orange peel + dust
    {
        float n = fbm3(uv * 3.5);
        float speck = vnoise(uv * 44.0);
        baseColor *= 0.90 + 0.16 * n + 0.05 * (speck - 0.5);
        roughness = clamp(roughness + (n - 0.5) * 0.16, 0.05, 1.0);
        bump = n * 0.55;
    }
    else if (kind == 3) // concrete / plaster wall
    {
        float low = fbm3(uv * 0.8);
        float mid = fbm3(uv * 4.0 + 13.0);
        float speck = vnoise(uv * 32.0);
        baseColor *= 0.80 + 0.28 * low + 0.10 * mid + 0.06 * (speck - 0.5);
        roughness = clamp(roughness + (mid - 0.5) * 0.14, 0.1, 1.0);
        bump = mid * 0.5;
    }
    else if (kind == 4) // cardboard: fibres + faint corrugation
    {
        float fibre = fbm3(vec2(uv.x * 3.0, uv.y * 26.0));
        float corr = sin(uv.x * 60.0) * 0.5 + 0.5;
        baseColor *= 0.84 + 0.22 * fibre + 0.05 * corr;
        roughness = clamp(roughness + (fibre - 0.5) * 0.10, 0.1, 1.0);
        bump = fibre * 0.8 + corr * 0.2;
    }
    else if (kind == 5) // wood: warped grain
    {
        float warp = fbm3(uv * 1.5);
        float grain = fbm3(vec2(uv.x * 2.0 + warp * 2.0, uv.y * 16.0));
        baseColor *= 0.80 + 0.35 * grain;
        roughness = clamp(roughness + (grain - 0.5) * 0.14, 0.1, 1.0);
        bump = grain;
    }
    else if (kind == 6) // rubber / belt: fine grain
    {
        float n = vnoise(uv * 36.0) * 0.6 + vnoise(uv * 90.0) * 0.4;
        baseColor *= 0.90 + 0.18 * n;
        roughness = clamp(roughness + (n - 0.5) * 0.10, 0.1, 1.0);
        bump = n;
    }
    else if (kind == 7) // emissive display: scanlines
    {
        float scan = smoothstep(0.35, 0.65, fract(worldPos.y * 130.0));
        emissive *= 0.72 + 0.28 * scan;
        baseColor *= 0.80 + 0.20 * scan;
    }
    else if (kind == 8) // epoxy factory floor: mottling, scuffs and expansion joints
    {
        vec2 p = worldPos.xz;
        float low = fbm3(p * 0.55);
        float mid = fbm3(p * 2.4 + 7.0);
        float scuff = smoothstep(0.62, 0.80, fbm3(vec2(p.x * 3.0, p.y * 9.0) + 21.0));
        float speck = vnoise(p * 38.0);
        baseColor *= 0.82 + 0.26 * low + 0.12 * mid + 0.08 * (speck - 0.5);
        baseColor = mix(baseColor, baseColor * 1.22, scuff * 0.5);
        roughness = clamp(roughness + (mid - 0.5) * 0.20 + scuff * 0.10, 0.08, 1.0);
        vec2 grid = abs(fract(p / 2.4 + 0.5) - 0.5);
        float joint = 1.0 - smoothstep(0.0, 0.006, min(grid.x, grid.y));
        baseColor *= 1.0 - 0.38 * joint;
        roughness = mix(roughness, 0.85, joint);
        bump = mid * 0.35;
    }
    else if (kind == 9) // window glass: soft daylight gradient and passing clouds
    {
        float grad = clamp((worldPos.y - 2.1) * 0.5, 0.0, 1.0);
        float clouds = fbm3(worldPos.xy * 0.55 + 3.0);
        emissive *= 0.55 + 0.45 * grad + 0.30 * (clouds - 0.5);
        baseColor *= 0.75 + 0.50 * grad;
    }

    if (bump > 0.0)
    {
        const float e = 0.06;
        vec2 bumpUv = uv * 6.0 + 3.1;
        float h0 = vnoise(bumpUv);
        float hx = vnoise(bumpUv + vec2(e, 0.0));
        float hy = vnoise(bumpUv + vec2(0.0, e));
        vec2 grad = vec2(hx - h0, hy - h0) / e;
        float strength = kind == 1 ? 0.030 : (kind == 4 ? 0.045 : 0.040);
        N = normalize(N - (T * grad.x + B * grad.y) * strength * bump);
    }
}

// ---------------------------------------------------------------------------
// Shadow map helpers
// ---------------------------------------------------------------------------

float unpackDepth(vec4 c)
{
    return dot(c, vec4(1.0, 1.0 / 255.0, 1.0 / 65025.0, 1.0 / 16581375.0));
}

float ShadowFactor(vec3 worldPos, vec3 N, vec3 L)
{
    if (ShadowEnabled == 0)
        return 1.0;

    vec4 sc = LightViewProj * vec4(worldPos + N * 0.03, 1.0);
    vec3 proj = sc.xyz / sc.w * 0.5 + 0.5;
    if (proj.z > 1.0 || proj.x < 0.0 || proj.x > 1.0 || proj.y < 0.0 || proj.y > 1.0)
        return 1.0;

    float ndl = max(dot(N, L), 0.0);
    float bias = SHADOW_BIAS * (1.0 + 1.5 * (1.0 - ndl));
    float lit = 0.0;
    for (int x = -1; x <= 1; x++)
    {
        for (int y = -1; y <= 1; y++)
        {
            vec2 off = vec2(float(x), float(y)) * ShadowTexelSize * 1.25;
            float depth = unpackDepth(texture(ShadowMap, proj.xy + off));
            lit += (proj.z - bias <= depth) ? 1.0 : 0.0;
        }
    }
    lit /= 9.0;
    return mix(1.0, lit, ShadowStrength);
}

// ---------------------------------------------------------------------------
// Cook-Torrance BRDF + analytic factory environment
// ---------------------------------------------------------------------------

float DistributionGGX(float NdotH, float roughness)
{
    float a = roughness * roughness;
    float a2 = a * a;
    float d = NdotH * NdotH * (a2 - 1.0) + 1.0;
    return a2 / max(PI * d * d, 1e-6);
}

float GeometrySchlickGGX(float NdotX, float roughness)
{
    float r = roughness + 1.0;
    float k = (r * r) / 8.0;
    return NdotX / max(NdotX * (1.0 - k) + k, 1e-5);
}

float GeometrySmith(float NdotV, float NdotL, float roughness)
{
    return GeometrySchlickGGX(NdotV, roughness) * GeometrySchlickGGX(NdotL, roughness);
}

vec3 FresnelSchlick(float cosTheta, vec3 F0)
{
    return F0 + (1.0 - F0) * pow(clamp(1.0 - cosTheta, 0.0, 1.0), 5.0);
}

vec3 FresnelSchlickRoughness(float cosTheta, vec3 F0, float roughness)
{
    return F0 + (max(vec3(1.0 - roughness), F0) - F0) * pow(clamp(1.0 - cosTheta, 0.0, 1.0), 5.0);
}

vec2 EnvBRDFApprox(float roughness, float NoV)
{
    const vec4 c0 = vec4(-1.0, -0.0275, -0.572, 0.022);
    const vec4 c1 = vec4(1.0, 0.0425, 1.04, -0.04);
    vec4 r = roughness * c0 + c1;
    float a004 = min(r.x * r.x, exp2(-9.28 * NoV)) * r.x + r.y;
    return vec2(-1.04, 1.04) * a004 + r.zw;
}

vec3 EnvironmentDiffuse(vec3 N)
{
    vec3 sky = vec3(0.46, 0.55, 0.68);
    vec3 horizon = vec3(0.34, 0.36, 0.40);
    vec3 ground = vec3(0.13, 0.12, 0.11);
    float h = clamp(N.y, -1.0, 1.0);
    return h >= 0.0 ? mix(horizon, sky, pow(h, 0.65)) : mix(horizon, ground, pow(-h, 0.55));
}

vec3 EnvironmentSpecular(vec3 R, float roughness)
{
    vec3 sky = vec3(0.60, 0.74, 0.95);
    vec3 horizon = vec3(0.26, 0.29, 0.34);
    vec3 ground = vec3(0.075, 0.072, 0.068);
    float y = clamp(R.y, -1.0, 1.0);
    vec3 col = y >= 0.0 ? mix(horizon, sky, pow(y, 0.50)) : mix(horizon, ground, pow(-y, 0.42));
    col *= mix(vec3(1.08, 1.00, 0.90), vec3(0.88, 0.96, 1.10), clamp(R.x * 0.5 + 0.5, 0.0, 1.0));

    // Overhead strip lights, front-wall windows and a warm side window seen in glossy reflections.
    float sharp = mix(64.0, 4.0, roughness);
    float fade = 1.0 - roughness * 0.82;
    float panelA = pow(max(dot(R, normalize(vec3(-0.30, 0.86, -0.30))), 0.0), sharp);
    float panelB = pow(max(dot(R, normalize(vec3(0.25, 0.22, -0.94))), 0.0), sharp * 0.45);
    float panelC = pow(max(dot(R, normalize(vec3(-0.55, 0.25, -0.80))), 0.0), sharp * 0.55);
    col += vec3(0.84, 0.93, 1.00) * panelA * fade * 2.2;
    col += vec3(0.78, 0.88, 1.00) * panelB * fade * 0.75;
    col += vec3(1.00, 0.84, 0.62) * panelC * fade * 0.55;
    return col;
}

vec3 EvaluateLight(vec3 N, vec3 V, vec3 L, vec3 radiance, vec3 baseColor,
                   float metallic, float roughness, vec3 F0)
{
    float NdotL = max(dot(N, L), 0.0);
    if (NdotL <= 0.0)
        return vec3(0.0);

    float NdotV = max(dot(N, V), 0.0001);
    vec3 H = normalize(V + L);
    float NdotH = max(dot(N, H), 0.0);
    float VdotH = max(dot(V, H), 0.0);

    float D = DistributionGGX(NdotH, roughness);
    float G = GeometrySmith(NdotV, NdotL, roughness);
    vec3 F = FresnelSchlick(VdotH, F0);

    vec3 specular = (D * G * F) / max(4.0 * NdotV * NdotL, 0.001);
    vec3 kD = (vec3(1.0) - F) * (1.0 - metallic);
    vec3 diffuse = kD * baseColor / PI;
    return (diffuse + specular) * radiance * NdotL;
}

vec3 ACESFilm(vec3 x)
{
    const float a = 2.51;
    const float b = 0.03;
    const float c = 2.43;
    const float d = 0.59;
    const float e = 0.14;
    return clamp((x * (a * x + b)) / (x * (c * x + d) + e), 0.0, 1.0);
}

void main()
{
    if (ClipEnabled == 1 && dot(VS_WorldPos, ClipPlane.xyz) + ClipPlane.w > 0.0)
        discard;

    vec3 geometricNormal = normalize(VS_Normal);
    vec3 N = geometricNormal;
    vec3 V = normalize(CameraPos - VS_WorldPos);

    vec4 albedo = Albedo;
    if (HasAlbedoMap == 1)
        albedo = texture(AlbedoMap, VS_UV);

    // Albedo inputs (colour pickers, palette, textures) are sRGB; light in linear space.
    vec3 baseColor = pow(max(albedo.rgb, vec3(0.0)), vec3(2.2));

    if (HasNormalMap == 1)
    {
        vec3 tangentNormal = texture(NormalMap, VS_UV).xyz * 2.0 - 1.0;
        N = normalize(VS_TBN * tangentNormal);
    }

    float metallic = clamp(Metallic, 0.0, 1.0);
    float roughness = clamp(Roughness, 0.045, 1.0);
    vec3 emissive = Emissive * EmissiveIntensity;

    if (Detail > 0)
        ApplyDetail(baseColor, roughness, N, emissive, geometricNormal, VS_WorldPos, Detail, DetailScale);

    N = normalize(N);
    vec3 F0 = mix(vec3(0.04), baseColor, metallic);

    // Directional key light with PCF shadow map.
    vec3 lightDir = normalize(-Light0Dir);
    vec3 lightColor = Light0Color * Light0Intensity;
    float shadow = ShadowFactor(VS_WorldPos, geometricNormal, lightDir);
    vec3 direct = EvaluateLight(N, V, lightDir, lightColor, baseColor, metallic, roughness, F0) * shadow;

    // Point lights (up to four): GGX + inverse-square-ish attenuation.
    for (int i = 0; i < 4; i++)
    {
        if (i >= PointLightCount)
            break;

        vec3 toLight = PointLightPositions[i] - VS_WorldPos;
        float distance = length(toLight);
        vec3 pointDir = toLight / max(distance, 0.0001);
        float attenuation = 1.0 / (1.0 + 0.09 * distance + 0.032 * distance * distance);
        vec3 pointColor = PointLightColors[i] * PointLightIntensities[i] * attenuation;
        direct += EvaluateLight(N, V, pointDir, pointColor, baseColor, metallic, roughness, F0);
    }

    // Analytic factory / studio environment: hemisphere diffuse + glossy softbox reflections.
    float NdotV = max(dot(N, V), 0.0001);
    vec3 Fenv = FresnelSchlickRoughness(NdotV, F0, roughness);
    vec2 envBRDF = EnvBRDFApprox(roughness, NdotV);
    vec3 R = reflect(-V, N);
    vec3 envDiffuse = EnvironmentDiffuse(N);
    vec3 envSpecular = EnvironmentSpecular(R, roughness);
    vec3 ambient = AmbientIntensity * ((1.0 - metallic) * baseColor * envDiffuse + envSpecular * (F0 * envBRDF.x + envBRDF.y));

    vec3 color = ambient + direct + emissive;
    vec3 mapped = ACESFilm(color * Exposure);

    // Filmic grade: a touch of saturation and contrast before sRGB encoding.
    float luma = dot(mapped, vec3(0.2126, 0.7152, 0.0722));
    mapped = clamp(mix(vec3(luma), mapped, 1.12), 0.0, 1.0);
    vec3 srgb = pow(max(mapped, vec3(0.0)), vec3(1.0 / 2.2));
    srgb = clamp((srgb - 0.5) * 1.05 + 0.5, 0.0, 1.0);

    Out_Color = vec4(srgb, albedo.a);
}
