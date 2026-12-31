namespace WslCare.Core.Updates;

/// <summary>Reads a Snappy block, the form in which GitHub's store keeps an attestation bundle. Input is not trusted: every length is
/// checked against what is there and against the caller's limit.</summary>
public static class Snappy
{
    /// <summary>The text, or null when the bytes are no Snappy block of at most <paramref name="maxBytes"/>.</summary>
    public static byte[]? Decode(ReadOnlySpan<byte> input, int maxBytes)
    {
        var at = 0;
        if (Length(input, ref at) is not { } length || length > maxBytes)
        {
            return null;
        }

        var output = new byte[length];
        var written = 0;
        while (at < input.Length)
        {
            var tag = input[at++];
            var ok = (tag & 3) == 0 ? Literal(input, ref at, tag >> 2, output, ref written) : Copy(input, ref at, tag, output, ref written);
            if (!ok)
            {
                return null;
            }
        }

        return written == length ? output : null;
    }

    private static int? Length(ReadOnlySpan<byte> input, ref int at)
    {
        long value = 0;
        for (var shift = 0; shift < 35 && at < input.Length; shift += 7)
        {
            var next = input[at++];
            value |= (long)(next & 0x7F) << shift;
            if (next < 0x80)
            {
                return value <= int.MaxValue ? (int)value : null;
            }
        }

        return null;
    }

    private static bool Literal(ReadOnlySpan<byte> input, ref int at, int size, byte[] output, ref int written)
    {
        long count = size + 1;
        if (size >= 60)
        {
            if (Number(input, ref at, size - 59) is not { } more)
            {
                return false;
            }

            count = more + 1;
        }

        if (count > input.Length - at || count > output.Length - written)
        {
            return false;
        }

        input.Slice(at, (int)count).CopyTo(output.AsSpan(written));
        at += (int)count;
        written += (int)count;
        return true;
    }

    private static bool Copy(ReadOnlySpan<byte> input, ref int at, int tag, byte[] output, ref int written)
    {
        var kind = tag & 3;
        var count = kind == 1 ? ((tag >> 2) & 7) + 4 : (tag >> 2) + 1;
        if (Number(input, ref at, kind == 3 ? 4 : kind) is not { } low)
        {
            return false;
        }

        var offset = kind == 1 ? ((long)(tag >> 5) << 8) + low : low;
        if (offset < 1 || offset > written || count > output.Length - written)
        {
            return false;
        }

        // Byte by byte: a copy may reach into what it is writing.
        for (var i = 0; i < count; i++, written++)
        {
            output[written] = output[written - (int)offset];
        }

        return true;
    }

    /// <summary>A little-endian number of one to four bytes.</summary>
    private static long? Number(ReadOnlySpan<byte> input, ref int at, int bytes)
    {
        if (bytes > input.Length - at)
        {
            return null;
        }

        long value = 0;
        for (var i = 0; i < bytes; i++)
        {
            value |= (long)input[at++] << (8 * i);
        }

        return value;
    }
}
