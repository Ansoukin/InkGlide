using System.Buffers.Binary;
using System.Text;

namespace InkGlide.Ink.Serialization;

/// <summary>
/// 轻量纯托管 MessagePack 核心读写器，用于零依赖编码与解析标准 UInk v11 二进制块流，
/// 确保导出的 .uink 板书严格遵循 UInk v11 标准二进制流式格式。
/// </summary>
public sealed class CompactMessagePackWriter
{
    private readonly Stream _stream;

    public CompactMessagePackWriter(Stream stream)
    {
        _stream = stream;
    }

    public void WriteNil() => _stream.WriteByte(0xC0);

    public void WriteBool(bool value) => _stream.WriteByte(value ? (byte)0xC3 : (byte)0xC2);

    public void WriteUInt16(ushort value)
    {
        if (value <= 0x7F)
        {
            _stream.WriteByte((byte)value);
        }
        else if (value <= 0xFF)
        {
            _stream.WriteByte(0xCC);
            _stream.WriteByte((byte)value);
        }
        else
        {
            Span<byte> buf = stackalloc byte[3];
            buf[0] = 0xCD;
            BinaryPrimitives.WriteUInt16BigEndian(buf[1..], value);
            _stream.Write(buf);
        }
    }

    public void WriteUInt32(uint value)
    {
        if (value <= 0xFFFF)
        {
            WriteUInt16((ushort)value);
            return;
        }

        Span<byte> buf = stackalloc byte[5];
        buf[0] = 0xCE;
        BinaryPrimitives.WriteUInt32BigEndian(buf[1..], value);
        _stream.Write(buf);
    }

    public void WriteUInt64(ulong value)
    {
        if (value <= uint.MaxValue)
        {
            WriteUInt32((uint)value);
            return;
        }

        Span<byte> buf = stackalloc byte[9];
        buf[0] = 0xCF;
        BinaryPrimitives.WriteUInt64BigEndian(buf[1..], value);
        _stream.Write(buf);
    }

    public void WriteInt32(int value)
    {
        if (value >= 0)
        {
            WriteUInt32((uint)value);
            return;
        }

        if (value >= -32)
        {
            _stream.WriteByte(unchecked((byte)value));
            return;
        }

        Span<byte> buf = stackalloc byte[5];
        buf[0] = 0xD2;
        BinaryPrimitives.WriteInt32BigEndian(buf[1..], value);
        _stream.Write(buf);
    }

    public void WriteSingle(float value)
    {
        Span<byte> buf = stackalloc byte[5];
        buf[0] = 0xCA;
        BinaryPrimitives.WriteSingleBigEndian(buf[1..], value);
        _stream.Write(buf);
    }

    public void WriteString(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
        var len = bytes.Length;
        if (len <= 31)
        {
            _stream.WriteByte((byte)(0xA0 | len));
        }
        else if (len <= 0xFF)
        {
            _stream.WriteByte(0xD9);
            _stream.WriteByte((byte)len);
        }
        else if (len <= 0xFFFF)
        {
            Span<byte> hdr = stackalloc byte[3];
            hdr[0] = 0xDA;
            BinaryPrimitives.WriteUInt16BigEndian(hdr[1..], (ushort)len);
            _stream.Write(hdr);
        }
        else
        {
            Span<byte> hdr = stackalloc byte[5];
            hdr[0] = 0xDB;
            BinaryPrimitives.WriteUInt32BigEndian(hdr[1..], (uint)len);
            _stream.Write(hdr);
        }

        _stream.Write(bytes);
    }

    public void WriteArrayHeader(int count)
    {
        if (count <= 15)
        {
            _stream.WriteByte((byte)(0x90 | count));
        }
        else if (count <= 0xFFFF)
        {
            Span<byte> hdr = stackalloc byte[3];
            hdr[0] = 0xDC;
            BinaryPrimitives.WriteUInt16BigEndian(hdr[1..], (ushort)count);
            _stream.Write(hdr);
        }
        else
        {
            Span<byte> hdr = stackalloc byte[5];
            hdr[0] = 0xDD;
            BinaryPrimitives.WriteUInt32BigEndian(hdr[1..], (uint)count);
            _stream.Write(hdr);
        }
    }

    public void WriteMapHeader(int count)
    {
        if (count <= 15)
        {
            _stream.WriteByte((byte)(0x80 | count));
        }
        else if (count <= 0xFFFF)
        {
            Span<byte> hdr = stackalloc byte[3];
            hdr[0] = 0xDE;
            BinaryPrimitives.WriteUInt16BigEndian(hdr[1..], (ushort)count);
            _stream.Write(hdr);
        }
        else
        {
            Span<byte> hdr = stackalloc byte[5];
            hdr[0] = 0xDF;
            BinaryPrimitives.WriteUInt32BigEndian(hdr[1..], (uint)count);
            _stream.Write(hdr);
        }
    }
}

/// <summary>
/// 轻量纯托管 MessagePack 解码器，将任意块解析为标准 .NET 标量、列表或字典树。
/// </summary>
public sealed class CompactMessagePackReader
{
    public const int MaxDepth = 64;
    public const int MaxBinaryOrStringBytes = 32 * 1024 * 1024;
    public const int MaxCollectionCount = 1_000_000;

    private readonly byte[] _data;
    private int _offset;
    private int _depth;

    public bool IsEnd => _offset >= _data.Length;

    public CompactMessagePackReader(byte[] data)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
    }

    public object? ReadObject()
    {
        if (_offset >= _data.Length)
        {
            throw new EndOfStreamException();
        }

        var b = _data[_offset++];
        if (b <= 0x7F) return (long)b;
        if (b >= 0xE0) return (long)unchecked((sbyte)b);
        if ((b & 0xE0) == 0xA0) return ReadStringBytes((uint)(b & 0x1F));
        if ((b & 0xF0) == 0x90) return ReadArray((uint)(b & 0x0F));
        if ((b & 0xF0) == 0x80) return ReadMap((uint)(b & 0x0F));

        return b switch
        {
            0xC0 => null,
            0xC2 => false,
            0xC3 => true,
            0xC4 => ReadBinary(ReadByte()),
            0xC5 => ReadBinary(ReadUInt16()),
            0xC6 => ReadBinary(ReadUInt32()),
            0xCA => ReadSingle(),
            0xCB => ReadDouble(),
            0xCC => (long)ReadByte(),
            0xCD => (long)ReadUInt16(),
            0xCE => (long)ReadUInt32(),
            0xCF => ReadUInt64(),
            0xD0 => (long)unchecked((sbyte)ReadByte()),
            0xD1 => (long)ReadInt16(),
            0xD2 => (long)ReadInt32(),
            0xD3 => ReadInt64(),
            0xD9 => ReadStringBytes(ReadByte()),
            0xDA => ReadStringBytes(ReadUInt16()),
            0xDB => ReadStringBytes(ReadUInt32()),
            0xDC => ReadArray(ReadUInt16()),
            0xDD => ReadArray(ReadUInt32()),
            0xDE => ReadMap(ReadUInt16()),
            0xDF => ReadMap(ReadUInt32()),
            // 跳过扩展类型防止外部软件自定义扩展块导致读取失败
            0xD4 => SkipExt(1),
            0xD5 => SkipExt(2),
            0xD6 => SkipExt(4),
            0xD7 => SkipExt(8),
            0xD8 => SkipExt(16),
            0xC7 => SkipExt(ReadByte()),
            0xC8 => SkipExt(ReadUInt16()),
            0xC9 => SkipExt(ReadUInt32()),
            _ => throw new InvalidDataException($"不支持的 MessagePack 标记字节: 0x{b:X2}")
        };
    }

    private void EnsureAvailable(int byteCount)
    {
        if (byteCount < 0 || byteCount > _data.Length - _offset)
        {
            throw new EndOfStreamException();
        }
    }

    private int ValidateByteLength(uint rawLen)
    {
        if (rawLen > (uint)MaxBinaryOrStringBytes)
        {
            throw new InvalidDataException($"MessagePack 字段长度超出上限: {rawLen}");
        }

        var len = (int)rawLen;
        EnsureAvailable(len);
        return len;
    }

    private object? SkipExt(uint rawLen)
    {
        if (rawLen > (uint)MaxBinaryOrStringBytes)
        {
            throw new InvalidDataException($"MessagePack 扩展块长度超出上限: {rawLen}");
        }

        var totalBytes = 1L + rawLen;
        if (totalBytes > _data.Length - _offset)
        {
            throw new EndOfStreamException();
        }

        _offset += (int)totalBytes;
        return null;
    }

    private byte ReadByte()
    {
        EnsureAvailable(1);
        return _data[_offset++];
    }

    private ushort ReadUInt16()
    {
        EnsureAvailable(2);
        var v = BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(_offset, 2));
        _offset += 2;
        return v;
    }

    private short ReadInt16()
    {
        EnsureAvailable(2);
        var v = BinaryPrimitives.ReadInt16BigEndian(_data.AsSpan(_offset, 2));
        _offset += 2;
        return v;
    }

    private uint ReadUInt32()
    {
        EnsureAvailable(4);
        var v = BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_offset, 4));
        _offset += 4;
        return v;
    }

    private int ReadInt32()
    {
        EnsureAvailable(4);
        var v = BinaryPrimitives.ReadInt32BigEndian(_data.AsSpan(_offset, 4));
        _offset += 4;
        return v;
    }

    private ulong ReadUInt64()
    {
        EnsureAvailable(8);
        var v = BinaryPrimitives.ReadUInt64BigEndian(_data.AsSpan(_offset, 8));
        _offset += 8;
        return v;
    }

    private long ReadInt64()
    {
        EnsureAvailable(8);
        var v = BinaryPrimitives.ReadInt64BigEndian(_data.AsSpan(_offset, 8));
        _offset += 8;
        return v;
    }

    private float ReadSingle()
    {
        EnsureAvailable(4);
        var v = BinaryPrimitives.ReadSingleBigEndian(_data.AsSpan(_offset, 4));
        _offset += 4;
        return v;
    }

    private double ReadDouble()
    {
        EnsureAvailable(8);
        var v = BinaryPrimitives.ReadDoubleBigEndian(_data.AsSpan(_offset, 8));
        _offset += 8;
        return v;
    }

    private byte[] ReadBinary(uint rawLen)
    {
        var len = ValidateByteLength(rawLen);
        var arr = _data.AsSpan(_offset, len).ToArray();
        _offset += len;
        return arr;
    }

    private string ReadStringBytes(uint rawLen)
    {
        var len = ValidateByteLength(rawLen);
        var str = Encoding.UTF8.GetString(_data, _offset, len);
        _offset += len;
        return str;
    }

    private List<object?> ReadArray(uint rawCount)
    {
        if (rawCount > (uint)MaxCollectionCount)
        {
            throw new InvalidDataException($"MessagePack 数组元素数超出上限: {rawCount}");
        }

        var remaining = _data.Length - _offset;
        if (rawCount > (uint)remaining)
        {
            throw new EndOfStreamException();
        }

        if (++_depth > MaxDepth)
        {
            throw new InvalidDataException($"MessagePack 嵌套深度超出上限: {MaxDepth}");
        }

        try
        {
            var count = (int)rawCount;
            var list = new List<object?>(Math.Min(count, 1024));
            for (var i = 0; i < count; i++)
            {
                list.Add(ReadObject());
            }
            return list;
        }
        finally
        {
            _depth--;
        }
    }

    private Dictionary<string, object?> ReadMap(uint rawCount)
    {
        if (rawCount > (uint)MaxCollectionCount)
        {
            throw new InvalidDataException($"MessagePack 映射条目数超出上限: {rawCount}");
        }

        var remaining = _data.Length - _offset;
        if ((ulong)rawCount * 2UL > (ulong)remaining)
        {
            throw new EndOfStreamException();
        }

        if (++_depth > MaxDepth)
        {
            throw new InvalidDataException($"MessagePack 嵌套深度超出上限: {MaxDepth}");
        }

        try
        {
            var count = (int)rawCount;
            var map = new Dictionary<string, object?>(Math.Min(count, 1024), StringComparer.Ordinal);
            for (var i = 0; i < count; i++)
            {
                var key = ReadObject()?.ToString() ?? string.Empty;
                map[key] = ReadObject();
            }
            return map;
        }
        finally
        {
            _depth--;
        }
    }
}
