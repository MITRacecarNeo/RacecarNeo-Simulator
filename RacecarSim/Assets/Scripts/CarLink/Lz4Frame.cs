using System;

/// <summary>
/// Decodes the LZ4 frame format (lz4_Frame_format.md) into a buffer of known size.
/// </summary>
/// <remarks>
/// Blocks may depend on earlier ones. The frame's own xxHash checksums are skipped; the caller
/// checks the result.
/// </remarks>
public static class Lz4Frame
{
    private const uint frameMagic = 0x184d2204;
    private const int minMatch = 4;

    /// <exception cref="CarLinkFormatException">The frame is damaged or does not decode to size bytes.</exception>
    public static void Decode(byte[] source, int offset, int length, byte[] target, int size)
    {
        int end = offset + length;
        int position = offset;
        int written = 0;
        while (position < end)
        {
            Lz4Frame.Need(position, 7, end);
            if (BitConverter.ToUInt32(source, position) != Lz4Frame.frameMagic)
            {
                throw Lz4Frame.Damaged();
            }
            byte flags = source[position + 4];
            if (flags >> 6 != 1)
            {
                throw Lz4Frame.Damaged();
            }
            bool hasBlockChecksum = (flags & 0x10) != 0;
            bool hasContentSize = (flags & 0x08) != 0;
            bool hasContentChecksum = (flags & 0x04) != 0;
            bool hasDictionary = (flags & 0x01) != 0;
            if (hasDictionary)
            {
                throw Lz4Frame.Damaged();
            }
            // Magic, flags, block descriptor, content size, header checksum
            position += 4 + 2 + (hasContentSize ? 8 : 0) + 1;
            int frameStart = written;
            while (true)
            {
                Lz4Frame.Need(position, 4, end);
                uint block = BitConverter.ToUInt32(source, position);
                position += 4;
                if (block == 0)
                {
                    break;
                }
                bool isStored = (block & 0x80000000) != 0;
                int blockLength = (int)(block & 0x7fffffff);
                Lz4Frame.Need(position, blockLength, end);
                if (isStored)
                {
                    if (blockLength > size - written)
                    {
                        throw Lz4Frame.Damaged();
                    }
                    Buffer.BlockCopy(source, position, target, written, blockLength);
                    written += blockLength;
                }
                else
                {
                    written = Lz4Frame.Block(source, position, position + blockLength, target, written, frameStart, size);
                }
                position += blockLength + (hasBlockChecksum ? 4 : 0);
            }
            position += hasContentChecksum ? 4 : 0;
        }
        if (written != size)
        {
            throw Lz4Frame.Damaged();
        }
    }

    /// <summary>
    /// Decodes one compressed block; returns the new write position.
    /// </summary>
    private static int Block(byte[] source, int position, int end, byte[] target, int written, int frameStart, int size)
    {
        while (position < end)
        {
            int token = source[position++];
            int literals = Lz4Frame.RunLength(token >> 4, source, ref position, end);
            if (literals > end - position || literals > size - written)
            {
                throw Lz4Frame.Damaged();
            }
            Buffer.BlockCopy(source, position, target, written, literals);
            position += literals;
            written += literals;
            if (position == end)
            {
                // The last sequence has no match
                break;
            }
            Lz4Frame.Need(position, 2, end);
            int distance = source[position] | source[position + 1] << 8;
            position += 2;
            int match = Lz4Frame.RunLength(token & 0x0f, source, ref position, end) + Lz4Frame.minMatch;
            if (distance == 0 || distance > written - frameStart || match > size - written)
            {
                throw Lz4Frame.Damaged();
            }
            int from = written - distance;
            if (distance >= match)
            {
                Buffer.BlockCopy(target, from, target, written, match);
                written += match;
            }
            else
            {
                // The match overlaps what it writes, repeating the last bytes
                for (int i = 0; i < match; i++)
                {
                    target[written++] = target[from++];
                }
            }
        }
        return written;
    }

    /// <summary>
    /// A length from its 4 bits, extended by further bytes when they are all set.
    /// </summary>
    private static int RunLength(int length, byte[] source, ref int position, int end)
    {
        if (length != 15)
        {
            return length;
        }
        byte next;
        do
        {
            Lz4Frame.Need(position, 1, end);
            next = source[position++];
            length += next;
            if (length > McapReader.MaxRecordBytes)
            {
                throw Lz4Frame.Damaged();
            }
        }
        while (next == 255);
        return length;
    }

    private static void Need(int position, int count, int end)
    {
        if (count > end - position)
        {
            throw Lz4Frame.Damaged();
        }
    }

    private static CarLinkFormatException Damaged()
    {
        return new CarLinkFormatException("the recording is damaged (lz4 data)");
    }
}
