#version 300 es

precision highp float;

layout(location = 0) out vec4 Out_Color;

// Pack the fragment's [0,1] depth into RGBA8 so the shadow map works on every
// GLES 3.0 / ANGLE backend without depth-texture or sampler2DShadow extensions.
vec4 PackDepth(float depth)
{
    vec4 enc = fract(vec4(1.0, 255.0, 65025.0, 16581375.0) * depth);
    enc -= enc.yzww * vec4(1.0 / 255.0, 1.0 / 255.0, 1.0 / 255.0, 0.0);
    return enc;
}

void main()
{
    Out_Color = PackDepth(gl_FragCoord.z);
}
