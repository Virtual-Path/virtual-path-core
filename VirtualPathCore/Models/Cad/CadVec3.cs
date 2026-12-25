using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VirtualPathCore.Models.Cad;

/// <summary>
/// A 3D point or vector in millimetres in the converted glTF frame (Y-up, right-handed).
/// Serialized as a JSON array <c>[x, y, z]</c>.
/// </summary>
[JsonConverter(typeof(CadVec3JsonConverter))]
public readonly record struct CadVec3(double X, double Y, double Z)
{
    public static CadVec3 Zero => new(0, 0, 0);

    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);

    public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";
}

/// <summary>Reads / writes <see cref="CadVec3"/> as a three-element JSON array.</summary>
public sealed class CadVec3JsonConverter : JsonConverter<CadVec3>
{
    public override CadVec3 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return CadVec3.Zero;
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException("Expected a [x, y, z] array.");

        double[] values = new double[3];
        int count = 0;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (count >= 3 || reader.TokenType != JsonTokenType.Number)
                throw new JsonException("Expected exactly three numbers in a [x, y, z] array.");
            values[count++] = reader.GetDouble();
        }
        if (count != 3)
            throw new JsonException("Expected exactly three numbers in a [x, y, z] array.");
        return new CadVec3(values[0], values[1], values[2]);
    }

    public override void Write(Utf8JsonWriter writer, CadVec3 value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.X);
        writer.WriteNumberValue(value.Y);
        writer.WriteNumberValue(value.Z);
        writer.WriteEndArray();
    }
}
