#version 300 es

layout(location = 0) in vec2 In_Position;
layout(location = 1) in vec2 In_TexCoord;

out vec2 VS_UV;

void main()
{
    VS_UV = In_TexCoord;
    gl_Position = vec4(In_Position, 0.0, 1.0);
}
