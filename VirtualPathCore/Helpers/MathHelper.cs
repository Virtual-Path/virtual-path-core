using System;

namespace VirtualPathCore.Helpers;

/// <summary>Small float math helpers shared by camera, rendering and lighting code.</summary>
public static class MathHelper
{
    public const float Pi = 3.1415927f;
    public const float PiOver2 = Pi / 2f;

    public static float Clamp(float n, float min, float max)
        => MathF.Min(MathF.Max(n, min), max);

    public static float Max(float a, float b) => MathF.Max(a, b);

    public static float DegreesToRadians(float degrees) => degrees * (MathF.PI / 180f);

    public static float RadiansToDegrees(float radians) => radians * (180f / MathF.PI);
}
