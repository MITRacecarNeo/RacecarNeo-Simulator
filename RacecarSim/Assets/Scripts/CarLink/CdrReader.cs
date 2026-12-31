using System;
using System.Text;

/// <summary>
/// Reads the fields of a ROS 2 message in CDR, the encoding rosbag2 stores: each number aligned to
/// its own size from the start of the payload, strings and sequences prefixed by a 32-bit count.
/// </summary>
public struct CdrReader
{
    private const int headerBytes = 4;

    private readonly byte[] buffer;
    private readonly int start;
    private readonly int end;
    private int position;

    /// <exception cref="CarLinkFormatException">The payload is not plain little endian CDR.</exception>
    public CdrReader(byte[] buffer, int offset, int length)
    {
        // Encapsulation header: 0x0001 is plain CDR, little endian
        if (length < CdrReader.headerBytes || buffer[offset] != 0 || buffer[offset + 1] != 1)
        {
            throw new CarLinkFormatException("message is not little endian CDR");
        }
        this.buffer = buffer;
        this.start = offset + CdrReader.headerBytes;
        this.end = offset + length;
        this.position = this.start;
    }

    public byte Byte()
    {
        return this.buffer[this.Take(1, 1)];
    }

    public int Int32()
    {
        return BitConverter.ToInt32(this.buffer, this.Take(4, 4));
    }

    public uint UInt32()
    {
        return BitConverter.ToUInt32(this.buffer, this.Take(4, 4));
    }

    public float Float()
    {
        return BitConverter.ToSingle(this.buffer, this.Take(4, 4));
    }

    public double Double()
    {
        return BitConverter.ToDouble(this.buffer, this.Take(8, 8));
    }

    public string String()
    {
        int length = this.Count(1);
        int at = this.Take(length, 1);
        // The count includes the terminating zero
        return length == 0 ? string.Empty : Encoding.UTF8.GetString(this.buffer, at, length - 1);
    }

    /// <summary>
    /// A ROS time (in seconds).
    /// </summary>
    public double Stamp()
    {
        return this.Int32() + this.UInt32() * 1e-9;
    }

    /// <summary>
    /// Yaw (in radians) of a geometry_msgs Quaternion.
    /// </summary>
    public double Yaw()
    {
        double x = this.Double();
        double y = this.Double();
        double z = this.Double();
        double w = this.Double();
        return CarFrames.QuaternionToYaw(x, y, z, w);
    }

    /// <summary>
    /// A fixed-size array of doubles.
    /// </summary>
    public double[] Doubles(int count)
    {
        double[] values = new double[count];
        Buffer.BlockCopy(this.buffer, this.Take(8 * count, 8), values, 0, 8 * count);
        return values;
    }

    /// <summary>
    /// A sequence of floats.
    /// </summary>
    public float[] FloatSequence()
    {
        float[] values = new float[this.Count(4)];
        if (values.Length > 0)
        {
            Buffer.BlockCopy(this.buffer, this.Take(4 * values.Length, 4), values, 0, 4 * values.Length);
        }
        return values;
    }

    /// <summary>
    /// A sequence of signed bytes.
    /// </summary>
    public sbyte[] SByteSequence()
    {
        sbyte[] values = new sbyte[this.Count(1)];
        Buffer.BlockCopy(this.buffer, this.Take(values.Length, 1), values, 0, values.Length);
        return values;
    }

    /// <summary>
    /// A sequence's element count, checked against the bytes left.
    /// </summary>
    /// <param name="elementBytes">Least bytes one element takes.</param>
    public int Count(int elementBytes)
    {
        uint count = this.UInt32();
        if (count > (uint)((this.end - this.position) / elementBytes))
        {
            throw new CarLinkFormatException("message ends early");
        }
        return (int)count;
    }

    private int Take(int count, int alignment)
    {
        int offset = this.position - this.start;
        int at = this.start + (offset + alignment - 1) / alignment * alignment;
        if (count > this.end - at)
        {
            throw new CarLinkFormatException("message ends early");
        }
        this.position = at + count;
        return at;
    }
}
