using System;
using System.Buffers.Binary;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Reads and writes numbers the way every SC4 format stores them: little-endian, on any
/// computer. <c>BitConverter</c> has the same methods but follows the byte order of the
/// machine it runs on, which leaves the format's own byte order unstated in the code.
/// Reading past the end of the data throws <see cref="ArgumentOutOfRangeException"/>.
/// </summary>
public static class LittleEndian
{
    public static ushort ToUInt16(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16LittleEndian(data);
    public static ushort ToUInt16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset));

    public static uint ToUInt32(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt32LittleEndian(data);
    public static uint ToUInt32(byte[] data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));

    public static int ToInt32(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadInt32LittleEndian(data);
    public static int ToInt32(byte[] data, int offset) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset));

    public static long ToInt64(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadInt64LittleEndian(data);

    public static float ToSingle(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadSingleLittleEndian(data);
    public static float ToSingle(byte[] data, int offset) => BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(offset));

    public static byte[] GetBytes(ushort value)
    {
        var bytes = new byte[sizeof(ushort)];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        return bytes;
    }

    public static byte[] GetBytes(uint value)
    {
        var bytes = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }

    public static byte[] GetBytes(int value)
    {
        var bytes = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return bytes;
    }

    public static byte[] GetBytes(float value)
    {
        var bytes = new byte[sizeof(float)];
        BinaryPrimitives.WriteSingleLittleEndian(bytes, value);
        return bytes;
    }
}
