using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// A topic in an MCAP file and how its messages are encoded.
/// </summary>
public sealed class McapChannel
{
    public string Topic;

    /// <summary>
    /// ROS type name, for example nav_msgs/msg/Odometry; empty when the file has no schema for it.
    /// </summary>
    public string Type = string.Empty;

    /// <summary>
    /// Message encoding; "cdr" for ROS 2.
    /// </summary>
    public string Encoding;
}

/// <summary>
/// One recorded message. Data is Length bytes of Buffer from Offset and is valid only until the
/// next message is read.
/// </summary>
public struct McapMessage
{
    public McapChannel Channel;

    /// <summary>
    /// Time recorded (in seconds since the epoch).
    /// </summary>
    public double LogTime;

    public byte[] Buffer;
    public int Offset;
    public int Length;
}

/// <summary>
/// Reads the messages of an MCAP file (mcap.dev/spec) in file order from a stream that need not
/// seek, such as a zip entry. Chunks may be uncompressed or lz4.
/// </summary>
/// <remarks>
/// The index at the end of the file is not used, so a recording cut short by a power loss reads up
/// to its last whole record; IsTruncated is then true.
/// </remarks>
public sealed class McapReader
{
    #region Constants
    /// <summary>
    /// Largest record or uncompressed chunk accepted (in bytes); a larger size means a damaged file.
    /// </summary>
    public const int MaxRecordBytes = 512 * 1024 * 1024;

    private const byte opFooter = 0x02;
    private const byte opSchema = 0x03;
    private const byte opChannel = 0x04;
    private const byte opMessage = 0x05;
    private const byte opChunk = 0x06;
    private const byte opDataEnd = 0x0f;

    private const int recordHeaderBytes = 9;
    private const int messageHeaderBytes = 22;

    private static readonly byte[] magic = { 0x89, (byte)'M', (byte)'C', (byte)'A', (byte)'P', 0x30, (byte)'\r', (byte)'\n' };
    #endregion

    #region Public Interface
    /// <summary>
    /// True once the file has ended before its data end record.
    /// </summary>
    public bool IsTruncated { get; private set; }

    /// <summary>
    /// Bytes of the stream read so far.
    /// </summary>
    public long BytesRead { get; private set; }

    public McapReader(Stream stream)
    {
        this.stream = stream;
    }

    /// <summary>
    /// The file's messages in the order recorded. May be enumerated once.
    /// </summary>
    /// <exception cref="CarLinkFormatException">Not an MCAP file, damaged, or zstd compressed.</exception>
    public IEnumerable<McapMessage> Messages()
    {
        byte[] start = new byte[McapReader.magic.Length];
        if (this.Fill(start, start.Length) < start.Length || !McapReader.StartsWith(start, McapReader.magic))
        {
            throw new CarLinkFormatException("the recording is not an MCAP file");
        }
        byte[] header = new byte[McapReader.recordHeaderBytes];
        byte[] record = new byte[64 * 1024];
        byte[] unpacked = new byte[0];
        while (true)
        {
            if (this.Fill(header, header.Length) < header.Length)
            {
                this.IsTruncated = true;
                yield break;
            }
            byte op = header[0];
            ulong size = BitConverter.ToUInt64(header, 1);
            if (op == McapReader.opDataEnd || op == McapReader.opFooter)
            {
                yield break;
            }
            if (size > McapReader.MaxRecordBytes)
            {
                throw new CarLinkFormatException($"the recording is damaged (a record of {size} bytes)");
            }
            int length = (int)size;
            if (record.Length < length)
            {
                record = new byte[Math.Max(length, record.Length * 2)];
            }
            if (this.Fill(record, length) < length)
            {
                this.IsTruncated = true;
                yield break;
            }
            if (op != McapReader.opChunk)
            {
                if (this.TryRecord(op, record, 0, length, out McapMessage message))
                {
                    yield return message;
                }
                continue;
            }

            (int offset, int end, byte[] records) = McapReader.OpenChunk(record, length, ref unpacked);
            while (offset < end)
            {
                if (end - offset < McapReader.recordHeaderBytes)
                {
                    throw new CarLinkFormatException("the recording is damaged (a chunk ends early)");
                }
                byte inner = records[offset];
                ulong innerSize = BitConverter.ToUInt64(records, offset + 1);
                offset += McapReader.recordHeaderBytes;
                if (innerSize > (ulong)(end - offset))
                {
                    throw new CarLinkFormatException("the recording is damaged (a chunk ends early)");
                }
                if (this.TryRecord(inner, records, offset, (int)innerSize, out McapMessage message))
                {
                    yield return message;
                }
                offset += (int)innerSize;
            }
        }
    }
    #endregion

    private readonly Stream stream;
    private readonly Dictionary<ushort, string> schemas = new Dictionary<ushort, string>();
    private readonly Dictionary<ushort, McapChannel> channels = new Dictionary<ushort, McapChannel>();

    /// <summary>
    /// Handles a schema, channel, or message record; true for a message.
    /// </summary>
    private bool TryRecord(byte op, byte[] buffer, int offset, int length, out McapMessage message)
    {
        message = default;
        Fields fields = new Fields(buffer, offset, length);
        switch (op)
        {
            case McapReader.opSchema:
                ushort schema = fields.UInt16();
                this.schemas[schema] = fields.String();
                return false;
            case McapReader.opChannel:
                ushort id = fields.UInt16();
                ushort schemaId = fields.UInt16();
                McapChannel channel = new McapChannel { Topic = fields.String(), Encoding = fields.String() };
                if (this.schemas.TryGetValue(schemaId, out string type))
                {
                    channel.Type = type;
                }
                // Repeated in every chunk; the first keeps its identity
                if (!this.channels.ContainsKey(id))
                {
                    this.channels[id] = channel;
                }
                return false;
            case McapReader.opMessage:
                ushort channelId = fields.UInt16();
                fields.UInt32();
                ulong logTime = fields.UInt64();
                fields.UInt64();
                if (!this.channels.TryGetValue(channelId, out McapChannel of))
                {
                    throw new CarLinkFormatException($"the recording is damaged (no channel {channelId})");
                }
                message = new McapMessage
                {
                    Channel = of,
                    LogTime = McapReader.Seconds(logTime),
                    Buffer = buffer,
                    Offset = offset + McapReader.messageHeaderBytes,
                    Length = length - McapReader.messageHeaderBytes,
                };
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// A chunk's records as a range of a buffer, unpacked and checked against the chunk's CRC.
    /// </summary>
    private static (int offset, int end, byte[] records) OpenChunk(byte[] chunk, int length, ref byte[] unpacked)
    {
        Fields fields = new Fields(chunk, 0, length);
        fields.UInt64();
        fields.UInt64();
        ulong size = fields.UInt64();
        uint crc = fields.UInt32();
        string compression = fields.String();
        ulong packed = fields.UInt64();
        int offset = fields.Position;
        if (packed != (ulong)(length - offset) || size > McapReader.MaxRecordBytes)
        {
            throw new CarLinkFormatException("the recording is damaged (bad chunk size)");
        }
        byte[] records = chunk;
        int end = length;
        if (compression == "lz4")
        {
            if (unpacked.Length < (int)size)
            {
                unpacked = new byte[(int)size];
            }
            Lz4Frame.Decode(chunk, offset, (int)packed, unpacked, (int)size);
            records = unpacked;
            offset = 0;
            end = (int)size;
        }
        else if (compression.Length != 0)
        {
            throw new CarLinkFormatException($"The recording uses {compression} compression. Record with lz4 or without compression.");
        }
        if (crc != 0 && Crc32.Compute(records, offset, end - offset) != crc)
        {
            throw new CarLinkFormatException("the recording is damaged (chunk checksum)");
        }
        return (offset, end, records);
    }

    /// <summary>
    /// Reads up to count bytes; fewer only at the end of the stream.
    /// </summary>
    private int Fill(byte[] buffer, int count)
    {
        int total = 0;
        while (total < count)
        {
            int read = this.stream.Read(buffer, total, count - total);
            if (read <= 0)
            {
                break;
            }
            total += read;
        }
        this.BytesRead += total;
        return total;
    }

    private static bool StartsWith(byte[] data, byte[] prefix)
    {
        for (int i = 0; i < prefix.Length; i++)
        {
            if (data[i] != prefix[i])
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Nanoseconds as seconds; whole seconds are split off first, which keeps the precision a
    /// double has at epoch times.
    /// </summary>
    private static double Seconds(ulong nanoseconds)
    {
        return nanoseconds / 1000000000UL + nanoseconds % 1000000000UL * 1e-9;
    }

    /// <summary>
    /// Little endian fields of one record.
    /// </summary>
    private struct Fields
    {
        private readonly byte[] buffer;
        private readonly int end;

        public int Position { get; private set; }

        public Fields(byte[] buffer, int offset, int length)
        {
            this.buffer = buffer;
            this.end = offset + length;
            this.Position = offset;
        }

        public ushort UInt16()
        {
            return BitConverter.ToUInt16(this.buffer, this.Take(2));
        }

        public uint UInt32()
        {
            return BitConverter.ToUInt32(this.buffer, this.Take(4));
        }

        public ulong UInt64()
        {
            return BitConverter.ToUInt64(this.buffer, this.Take(8));
        }

        public string String()
        {
            uint length = this.UInt32();
            if (length > (uint)(this.end - this.Position))
            {
                throw new CarLinkFormatException("the recording is damaged (a record ends early)");
            }
            return System.Text.Encoding.UTF8.GetString(this.buffer, this.Take((int)length), (int)length);
        }

        private int Take(int count)
        {
            if (this.end - this.Position < count)
            {
                throw new CarLinkFormatException("the recording is damaged (a record ends early)");
            }
            int at = this.Position;
            this.Position += count;
            return at;
        }
    }
}

/// <summary>
/// CRC-32 (IEEE 802.3), as zip and MCAP use it.
/// </summary>
public static class Crc32
{
    public static uint Compute(byte[] data, int offset, int count)
    {
        uint[] table = Crc32.table;
        uint crc = 0xffffffff;
        for (int end = offset + count; offset < end; offset++)
        {
            crc = table[(crc ^ data[offset]) & 0xff] ^ (crc >> 8);
        }
        return ~crc;
    }

    private static readonly uint[] table = Crc32.BuildTable();

    private static uint[] BuildTable()
    {
        uint[] values = new uint[256];
        for (uint i = 0; i < values.Length; i++)
        {
            uint value = i;
            for (int bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xedb88320 ^ (value >> 1) : value >> 1;
            }
            values[i] = value;
        }
        return values;
    }
}
