#version 300 es

layout(location = 0) in vec3 In_Position;
layout(location = 1) in vec3 In_Normal;
layout(location = 2) in vec3 In_Tangent;
layout(location = 3) in vec3 In_Bitangent;
layout(location = 4) in vec4 In_Color;
layout(location = 5) in vec2 In_TexCoord;

out vec3 VS_WorldPos;
out vec3 VS_Normal;
out vec2 VS_UV;
out mat3 VS_TBN;

uniform mat4 Model;
uniform mat4 View;
uniform mat4 Projection;
uniform mat4 ObjectToWorld;
uniform mat4 ObjectToClip;
uniform mat4 WorldToObject;

void main()
{
    vec4 worldPos = ObjectToWorld * vec4(In_Position, 1.0);
    VS_WorldPos = worldPos.xyz;
    // WorldToObject is the inverse of the row-vector model matrix. The normal
    // transform needs the inverse-transpose, hence the explicit transpose here.
    VS_Normal = normalize(transpose(mat3(WorldToObject)) * In_Normal);
    VS_UV = In_TexCoord;

    vec3 T = normalize(vec3(ObjectToWorld * vec4(In_Tangent, 0.0)));
    vec3 B = normalize(vec3(ObjectToWorld * vec4(In_Bitangent, 0.0)));
    vec3 N = normalize(vec3(ObjectToWorld * vec4(In_Normal, 0.0)));
    VS_TBN = mat3(T, B, N);

    gl_Position = ObjectToClip * vec4(In_Position, 1.0);
}
