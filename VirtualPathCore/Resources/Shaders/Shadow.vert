#version 300 es

layout(location = 0) in vec3 In_Position;

uniform mat4 ObjectToClip;

void main()
{
    gl_Position = ObjectToClip * vec4(In_Position, 1.0);
}
