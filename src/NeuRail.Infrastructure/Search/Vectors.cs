using System.Runtime.InteropServices;

namespace NeuRail.Infrastructure.Search;

/// <summary>Embedding vectors as the search index stores them: unit length, as little-endian 32-bit floats.</summary>
public static class Vectors
{
    /// <summary>Scales a vector to unit length, so the dot product of two is their cosine similarity.</summary>
    /// <param name="vector">The vector.</param>
    /// <returns>A new unit-length vector; all zeros stays all zeros.</returns>
    public static float[] Normalize(ReadOnlySpan<float> vector)
    {
        var result = vector.ToArray();
        var length = MathF.Sqrt(Dot(result, result));
        if (length > 0)
        {
            for (var index = 0; index < result.Length; index++)
            {
                result[index] /= length;
            }
        }

        return result;
    }

    /// <summary>The bytes to store for a vector.</summary>
    /// <param name="vector">The vector.</param>
    /// <returns>Its bytes, little-endian.</returns>
    public static byte[] ToBytes(ReadOnlySpan<float> vector) =>
        BitConverter.IsLittleEndian ? MemoryMarshal.AsBytes(vector).ToArray() : throw new PlatformNotSupportedException("NeuRail stores vectors little-endian.");

    /// <summary>The cosine similarity of a unit-length query and a stored unit-length vector.</summary>
    /// <param name="query">The query.</param>
    /// <param name="stored">The stored bytes.</param>
    /// <returns>The similarity, from -1 to 1; <see langword="null"/> when their lengths differ.</returns>
    public static double? Similarity(ReadOnlySpan<float> query, ReadOnlySpan<byte> stored)
    {
        var vector = MemoryMarshal.Cast<byte, float>(stored);
        return vector.Length == query.Length ? Dot(query, vector) : null;
    }

    private static float Dot(ReadOnlySpan<float> first, ReadOnlySpan<float> second)
    {
        var sum = 0f;
        for (var index = 0; index < first.Length; index++)
        {
            sum += first[index] * second[index];
        }

        return sum;
    }
}
