#version 300 es

precision highp float;

in vec2 VS_UV;
layout(location = 0) out vec4 Out_Color;

uniform sampler2D SceneTex;
uniform sampler2D BloomTex;
uniform int Mode;                 // 0 = bright pass, 1 = blur H, 2 = blur V, 3 = composite
uniform vec2 TexelSize;
uniform float BloomStrength;
uniform float VignetteStrength;

vec3 BrightPass(vec2 uv)
{
    // 4-tap box downsample softens sub-pixel emissive highlights before thresholding.
    vec3 c = texture(SceneTex, uv).rgb * 0.4;
    c += texture(SceneTex, uv + vec2(TexelSize.x, TexelSize.y)).rgb * 0.15;
    c += texture(SceneTex, uv + vec2(-TexelSize.x, TexelSize.y)).rgb * 0.15;
    c += texture(SceneTex, uv + vec2(TexelSize.x, -TexelSize.y)).rgb * 0.15;
    c += texture(SceneTex, uv + vec2(-TexelSize.x, -TexelSize.y)).rgb * 0.15;
    float brightness = max(c.r, max(c.g, c.b));
    float threshold = 0.78;
    float contribution = max(brightness - threshold, 0.0) / max(brightness, 0.0001);
    return c * contribution;
}

vec3 Blur9(vec2 uv, vec2 direction)
{
    const float w0 = 0.227027;
    const float w1 = 0.1945946;
    const float w2 = 0.1216216;
    const float w3 = 0.054054;
    const float w4 = 0.016216;
    vec3 result = texture(BloomTex, uv).rgb * w0;
    result += texture(BloomTex, uv + direction * 1.3846153846).rgb * w1;
    result += texture(BloomTex, uv - direction * 1.3846153846).rgb * w1;
    result += texture(BloomTex, uv + direction * 3.2307692308).rgb * w2;
    result += texture(BloomTex, uv - direction * 3.2307692308).rgb * w2;
    result += texture(BloomTex, uv + direction * 5.1769230769).rgb * w3;
    result += texture(BloomTex, uv - direction * 5.1769230769).rgb * w3;
    result += texture(BloomTex, uv + direction * 7.1230769231).rgb * w4;
    result += texture(BloomTex, uv - direction * 7.1230769231).rgb * w4;
    return result;
}

void main()
{
    if (Mode == 0)
    {
        Out_Color = vec4(BrightPass(VS_UV), 1.0);
        return;
    }
    if (Mode == 1)
    {
        Out_Color = vec4(Blur9(VS_UV, vec2(TexelSize.x, 0.0)), 1.0);
        return;
    }
    if (Mode == 2)
    {
        Out_Color = vec4(Blur9(VS_UV, vec2(0.0, TexelSize.y)), 1.0);
        return;
    }

    // Composite: scene + soft emissive glow + a gentle lens vignette.
    vec3 scene = texture(SceneTex, VS_UV).rgb;
    vec3 bloom = texture(BloomTex, VS_UV).rgb;
    vec3 color = scene + bloom * BloomStrength;
    vec2 centered = VS_UV - 0.5;
    float vignette = 1.0 - VignetteStrength * smoothstep(0.32, 0.92, length(centered) * 1.35);
    color *= vignette;
    Out_Color = vec4(color, 1.0);
}
