using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Silk.NET.Maths;

namespace VirtualPathCore.Models.Plant;

/// <summary>
/// Serializes <see cref="Vector3D{T}"/> as the compact <c>[x, y, z]</c> array used by the
/// Scenario v1 contract (<c>transform.pos</c>) instead of the default <c>{"X":..}</c> field object.
/// </summary>
public sealed class Vector3DJsonConverter : JsonConverter<Vector3D<float>>
{
    public override Vector3D<float> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException("Expected a [x, y, z] number array.");

        var values = new List<float>(3);
        bool closed = false;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                closed = true;
                break;
            }
            if (reader.TokenType != JsonTokenType.Number)
                throw new JsonException("Expected numbers in the [x, y, z] array.");
            if (values.Count == 3)
                throw new JsonException("Expected exactly 3 numbers in the [x, y, z] array.");
            values.Add(reader.GetSingle());
        }

        if (!closed || values.Count != 3)
            throw new JsonException("Expected exactly 3 numbers in the [x, y, z] array.");
        return new Vector3D<float>(values[0], values[1], values[2]);
    }

    public override void Write(Utf8JsonWriter writer, Vector3D<float> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.X);
        writer.WriteNumberValue(value.Y);
        writer.WriteNumberValue(value.Z);
        writer.WriteEndArray();
    }
}

/// <summary>
/// Serializes <see cref="Vector2D{T}"/> as the compact <c>[width, depth]</c> array used by the
/// Scenario v1 contract (<c>footprint.size</c>).
/// </summary>
public sealed class Vector2DJsonConverter : JsonConverter<Vector2D<float>>
{
    public override Vector2D<float> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException("Expected a [width, depth] number array.");

        var values = new List<float>(2);
        bool closed = false;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndArray)
            {
                closed = true;
                break;
            }
            if (reader.TokenType != JsonTokenType.Number)
                throw new JsonException("Expected numbers in the [width, depth] array.");
            if (values.Count == 2)
                throw new JsonException("Expected exactly 2 numbers in the [width, depth] array.");
            values.Add(reader.GetSingle());
        }

        if (!closed || values.Count != 2)
            throw new JsonException("Expected exactly 2 numbers in the [width, depth] array.");
        return new Vector2D<float>(values[0], values[1]);
    }

    public override void Write(Utf8JsonWriter writer, Vector2D<float> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.X);
        writer.WriteNumberValue(value.Y);
        writer.WriteEndArray();
    }
}
