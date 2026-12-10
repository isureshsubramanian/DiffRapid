using System.IO;

namespace DiffRapid.Core.Folders;

/// <summary>Reads a whole stream into memory, stopping with an error once it passes a byte limit.</summary>
internal static class BoundedRead
{
    /// <exception cref="InvalidDataException">The stream holds more than <paramref name="limit"/> bytes.</exception>
    public static byte[] ReadAll(Stream stream, long limit, string what)
    {
        if (stream.CanSeek && stream.Length - stream.Position > limit)
        {
            throw new InvalidDataException($"The {what} file is longer than {limit} bytes.");
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                throw new InvalidDataException($"The {what} file is longer than {limit} bytes.");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
