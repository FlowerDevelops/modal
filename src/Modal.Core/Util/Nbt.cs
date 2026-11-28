using System.Buffers.Binary;
using System.Text;

namespace Modal.Core.Util;

/// <summary>
/// A minimal reader/writer for Minecraft's uncompressed NBT (Named Binary Tag) format, enough for files
/// like servers.dat. Compounds are ordered dictionaries; lists remember their element type.
/// </summary>
public sealed class NbtCompound : List<KeyValuePair<string, object>>
{
    public object? this[string name]
    {
        get => this.FirstOrDefault(p => p.Key == name).Value;
        set
        {
            var i = FindIndex(p => p.Key == name);
            if (value is null)
            {
                if (i >= 0) RemoveAt(i);
            }
            else if (i >= 0)
            {
                this[i] = new(name, value);
            }
            else
            {
                Add(new(name, value));
            }
        }
    }

    public string? GetString(string name) => this[name] as string;
}

public sealed class NbtList : List<object>
{
    public NbtList(byte elementType) => ElementType = elementType;

    public byte ElementType { get; set; }
}

public static class Nbt
{
    private const byte End = 0, Byte = 1, Short = 2, Int = 3, Long = 4, Float = 5, Double = 6, ByteArray = 7,
        String = 8, List = 9, Compound = 10, IntArray = 11, LongArray = 12;

    public static NbtCompound Read(Stream stream)
    {
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        var type = reader.ReadByte();
        if (type != Compound) throw new InvalidDataException("NBT data must start with a compound tag.");
        ReadString(reader); // root name, usually empty
        return (NbtCompound)ReadPayload(reader, Compound);
    }

    public static void Write(Stream stream, NbtCompound root)
    {
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(Compound);
        WriteString(writer, "");
        WritePayload(writer, root);
    }

    public static byte TagType(object value) => value switch
    {
        byte or sbyte or bool => Byte,
        short => Short,
        int => Int,
        long => Long,
        float => Float,
        double => Double,
        byte[] => ByteArray,
        string => String,
        NbtList => List,
        NbtCompound => Compound,
        int[] => IntArray,
        long[] => LongArray,
        _ => throw new ArgumentException($"{value.GetType().Name} can't be stored in NBT."),
    };

    private static object ReadPayload(BinaryReader r, byte type)
    {
        switch (type)
        {
            case Byte: return r.ReadByte();
            case Short: return BinaryPrimitives.ReadInt16BigEndian(r.ReadBytes(2));
            case Int: return BinaryPrimitives.ReadInt32BigEndian(r.ReadBytes(4));
            case Long: return BinaryPrimitives.ReadInt64BigEndian(r.ReadBytes(8));
            case Float: return BinaryPrimitives.ReadSingleBigEndian(r.ReadBytes(4));
            case Double: return BinaryPrimitives.ReadDoubleBigEndian(r.ReadBytes(8));
            case ByteArray: return r.ReadBytes(ReadInt(r));
            case String: return ReadString(r);
            case List:
            {
                var elementType = r.ReadByte();
                var count = ReadInt(r);
                var list = new NbtList(elementType);
                for (var i = 0; i < count; i++) list.Add(ReadPayload(r, elementType));
                return list;
            }
            case Compound:
            {
                var compound = new NbtCompound();
                while (true)
                {
                    var childType = r.ReadByte();
                    if (childType == End) return compound;
                    var name = ReadString(r);
                    compound.Add(new(name, ReadPayload(r, childType)));
                }
            }
            case IntArray:
            {
                var values = new int[ReadInt(r)];
                for (var i = 0; i < values.Length; i++) values[i] = ReadInt(r);
                return values;
            }
            case LongArray:
            {
                var values = new long[ReadInt(r)];
                for (var i = 0; i < values.Length; i++) values[i] = BinaryPrimitives.ReadInt64BigEndian(r.ReadBytes(8));
                return values;
            }
            default:
                throw new InvalidDataException($"Unknown NBT tag type {type}.");
        }
    }

    private static void WritePayload(BinaryWriter w, object value)
    {
        Span<byte> buffer = stackalloc byte[8];
        switch (value)
        {
            case bool b: w.Write((byte)(b ? 1 : 0)); break;
            case byte b: w.Write(b); break;
            case sbyte b: w.Write((byte)b); break;
            case short s: BinaryPrimitives.WriteInt16BigEndian(buffer, s); w.Write(buffer[..2]); break;
            case int i: WriteInt(w, i); break;
            case long l: BinaryPrimitives.WriteInt64BigEndian(buffer, l); w.Write(buffer); break;
            case float f: BinaryPrimitives.WriteSingleBigEndian(buffer, f); w.Write(buffer[..4]); break;
            case double d: BinaryPrimitives.WriteDoubleBigEndian(buffer, d); w.Write(buffer); break;
            case byte[] bytes: WriteInt(w, bytes.Length); w.Write(bytes); break;
            case string s: WriteString(w, s); break;
            case NbtList list:
                w.Write(list.Count == 0 ? list.ElementType : TagType(list[0]));
                WriteInt(w, list.Count);
                foreach (var item in list) WritePayload(w, item);
                break;
            case NbtCompound compound:
                foreach (var (name, child) in compound)
                {
                    w.Write(TagType(child));
                    WriteString(w, name);
                    WritePayload(w, child);
                }
                w.Write(End);
                break;
            case int[] ints:
                WriteInt(w, ints.Length);
                foreach (var i in ints) WriteInt(w, i);
                break;
            case long[] longs:
                WriteInt(w, longs.Length);
                foreach (var l in longs) { BinaryPrimitives.WriteInt64BigEndian(buffer, l); w.Write(buffer); }
                break;
            default:
                throw new ArgumentException($"{value.GetType().Name} can't be stored in NBT.");
        }
    }

    private static int ReadInt(BinaryReader r) => BinaryPrimitives.ReadInt32BigEndian(r.ReadBytes(4));

    private static void WriteInt(BinaryWriter w, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, value);
        w.Write(buffer);
    }

    // NBT strings are "modified UTF-8" with a 2-byte length; plain UTF-8 matches for all practical text.
    private static string ReadString(BinaryReader r)
    {
        var length = BinaryPrimitives.ReadUInt16BigEndian(r.ReadBytes(2));
        return Encoding.UTF8.GetString(r.ReadBytes(length));
    }

    private static void WriteString(BinaryWriter w, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        Span<byte> buffer = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(buffer, (ushort)Math.Min(bytes.Length, ushort.MaxValue));
        w.Write(buffer);
        w.Write(bytes, 0, Math.Min(bytes.Length, ushort.MaxValue));
    }
}
