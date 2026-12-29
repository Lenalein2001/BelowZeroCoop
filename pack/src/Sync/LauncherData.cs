using System;
using System.IO;
using System.IO.Compression;
using System.Text;

// Used by the optional legacy adapter and the standalone installer.
internal static class LauncherData
{
    internal const int Limit = 8 * 1024 * 1024;
    // Desktop DeflateStream treats EOF as success even when the final block is missing.
    // Supply just the payload, and read its last bytes individually to catch trailing data.
    sealed class Payload : MemoryStream
    {
        public Payload(byte[] bytes) : base(bytes, 2, bytes.Length - 6, false) {}
        public override int Read(byte[] buffer, int offset, int count)
        {
            long remaining = Length - Position;
            if (remaining == 0) throw new InvalidDataException("Incomplete deflate stream.");
            return base.Read(buffer, offset, (int)Math.Min(count, Math.Max(1L, remaining - 8)));
        }
    }

    internal static string ReadZlib(byte[] bytes)
    {
        if (bytes.Length < 8 || bytes.Length > Limit || (bytes[0] & 15) != 8 ||
            bytes[0] > 120 || (bytes[1] & 32) != 0 || (bytes[0] * 256 + bytes[1]) % 31 != 0)
            throw new InvalidDataException("Invalid zlib header.");

        using (var source = new Payload(bytes))
        using (var deflate = new DeflateStream(source, CompressionMode.Decompress))
        using (var output = new MemoryStream())
        {
            uint a = 1, b = 0;
            byte[] buffer = new byte[8192];
            int count;
            while ((count = deflate.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (output.Length + count > Limit) throw new InvalidDataException("Message too large.");
                output.Write(buffer, 0, count);
                for (int i = 0; i < count; i++)
                {
                    a = (a + buffer[i]) % 65521;
                    b = (b + a) % 65521;
                }
            }
            int end = bytes.Length;
            uint checksum = (uint)(bytes[end-4] << 24 | bytes[end-3] << 16 | bytes[end-2] << 8 | bytes[end-1]);
            if (source.Position != source.Length || checksum != ((b << 16) | a))
                throw new InvalidDataException("Damaged zlib message.");
            return new UTF8Encoding(false, true).GetString(output.ToArray());
        }
    }
}
