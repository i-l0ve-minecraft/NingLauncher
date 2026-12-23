using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace NingLauncher;

internal sealed class NbtEntry
{
    public byte[] Name;
    public byte Type;
    public object Payload;

    public NbtEntry(byte[] name, byte type, object payload)
    {
        Name = name;
        Type = type;
        Payload = payload;
    }
}

internal sealed class NbtList
{
    public byte ElemType;
    public List<object> Items;

    public NbtList(byte elemType, List<object> items)
    {
        ElemType = elemType;
        Items = items;
    }
}

/// <summary>Минимальный NBT-ридер/райтер без потерь (хранит сырые байты), чтобы не портить чужие данные.</summary>
internal static class Nbt
{
    private static readonly Dictionary<byte, int> Fixed = new()
    {
        [1] = 1, [2] = 2, [3] = 4, [4] = 8, [5] = 4, [6] = 8,
    };

    private sealed class Reader
    {
        private readonly byte[] _d;
        private int _i;

        public Reader(byte[] d) { _d = d; }

        public byte[] Take(int n)
        {
            if (n < 0 || _i + n > _d.Length) throw new InvalidDataException("unexpected end of NBT data");
            var v = new byte[n];
            Buffer.BlockCopy(_d, _i, v, 0, n);
            _i += n;
            return v;
        }

        public byte U8() => Take(1)[0];
        public int U16() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));
        public int I32() => BinaryPrimitives.ReadInt32BigEndian(Take(4));
    }

    private static object ReadPayload(byte t, Reader r, int depth)
    {
        if (depth > 512) throw new InvalidDataException("NBT is nested too deeply");
        if (Fixed.TryGetValue(t, out var size)) return r.Take(size);

        switch (t)
        {
            case 7:
                return r.Take(r.I32());
            case 8:
                return r.Take(r.U16());
            case 9:
            {
                byte et = r.U8();
                int n = r.I32();
                if (n < 0) throw new InvalidDataException("negative list length");
                var items = new List<object>();
                for (int k = 0; k < n; k++) items.Add(ReadPayload(et, r, depth + 1));
                return new NbtList(et, items);
            }
            case 10:
            {
                var entries = new List<NbtEntry>();
                while (true)
                {
                    byte tt = r.U8();
                    if (tt == 0) break;
                    var name = r.Take(r.U16());
                    entries.Add(new NbtEntry(name, tt, ReadPayload(tt, r, depth + 1)));
                }
                return entries;
            }
            case 11:
                return r.Take(4 * r.I32());
            case 12:
                return r.Take(8 * r.I32());
            default:
                throw new InvalidDataException($"unknown NBT tag {t}");
        }
    }

    private static void WriteI32(List<byte> o, int v)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(b, v);
        o.AddRange(b);
    }

    private static void WriteU16(List<byte> o, int v)
    {
        var b = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)v);
        o.AddRange(b);
    }

    private static void WritePayload(byte t, object v, List<byte> o)
    {
        if (Fixed.ContainsKey(t))
        {
            o.AddRange((byte[])v);
            return;
        }

        switch (t)
        {
            case 7:
            {
                var b = (byte[])v;
                WriteI32(o, b.Length);
                o.AddRange(b);
                break;
            }
            case 8:
            {
                var b = (byte[])v;
                WriteU16(o, b.Length);
                o.AddRange(b);
                break;
            }
            case 9:
            {
                var l = (NbtList)v;
                o.Add(l.ElemType);
                WriteI32(o, l.Items.Count);
                foreach (var it in l.Items) WritePayload(l.ElemType, it, o);
                break;
            }
            case 10:
            {
                foreach (var e in (List<NbtEntry>)v)
                {
                    o.Add(e.Type);
                    WriteU16(o, e.Name.Length);
                    o.AddRange(e.Name);
                    WritePayload(e.Type, e.Payload, o);
                }
                o.Add(0);
                break;
            }
            case 11:
            {
                var b = (byte[])v;
                WriteI32(o, b.Length / 4);
                o.AddRange(b);
                break;
            }
            case 12:
            {
                var b = (byte[])v;
                WriteI32(o, b.Length / 8);
                o.AddRange(b);
                break;
            }
            default:
                throw new InvalidDataException($"unknown NBT tag {t}");
        }
    }

    public static (byte[] RootName, List<NbtEntry> Entries) Loads(byte[] data)
    {
        if (data.Length > 2 && data[0] == 0x1F && data[1] == 0x8B)
        {
            using var ms = new MemoryStream(data);
            using var gz = new GZipStream(ms, CompressionMode.Decompress);
            using var outp = new MemoryStream();
            gz.CopyTo(outp);
            data = outp.ToArray();
        }

        var r = new Reader(data);
        if (r.U8() != 10) throw new InvalidDataException("root tag is not a compound");
        var name = r.Take(r.U16());
        var entries = (List<NbtEntry>)ReadPayload(10, r, 0);
        return (name, entries);
    }

    public static byte[] Dumps(byte[] rootName, List<NbtEntry> entries)
    {
        var o = new List<byte> { 10 };
        WriteU16(o, rootName.Length);
        o.AddRange(rootName);
        WritePayload(10, entries, o);
        return o.ToArray();
    }
}

/// <summary>Работа с servers.dat (список серверов в игре).</summary>
public static class ServersDat
{
    private static bool NameIs(NbtEntry e, string s) => Encoding.UTF8.GetString(e.Name) == s;

    /// <summary>Гарантирует, что сервер есть в списке (первым). Чужие записи не трогаются.
    /// Возвращает true, если сервер был добавлен.</summary>
    public static bool EnsureServer(string gameDir, string name, string ip)
    {
        Directory.CreateDirectory(gameDir);
        var path = Path.Combine(gameDir, "servers.dat");

        byte[] rootName = Array.Empty<byte>();
        var entries = new List<NbtEntry>();
        if (File.Exists(path))
        {
            try
            {
                var (rn, en) = Nbt.Loads(File.ReadAllBytes(path));
                rootName = rn;
                entries = en;
            }
            catch
            {
                try { File.Move(path, path + ".bak", true); } catch { }
                rootName = Array.Empty<byte>();
                entries = new List<NbtEntry>();
            }
        }

        var nameB = Encoding.UTF8.GetBytes(name);
        var ipB = Encoding.UTF8.GetBytes(ip);

        int pos = entries.FindIndex(e => e.Type == 9 && NameIs(e, "servers"));
        if (pos < 0)
        {
            entries.Add(new NbtEntry(Encoding.UTF8.GetBytes("servers"), 9, new NbtList(10, new List<object>())));
            pos = entries.Count - 1;
        }

        var list = (NbtList)entries[pos].Payload;
        if (list.ElemType != 0 && list.ElemType != 10) list = new NbtList(10, new List<object>());

        foreach (var item in list.Items)
        {
            foreach (var field in (List<NbtEntry>)item)
            {
                if (field.Type == 8 && NameIs(field, "ip") && ((byte[])field.Payload).AsSpan().SequenceEqual(ipB))
                    return false;
            }
        }

        var server = new List<NbtEntry>
        {
            new NbtEntry(Encoding.UTF8.GetBytes("ip"), 8, ipB),
            new NbtEntry(Encoding.UTF8.GetBytes("name"), 8, nameB),
        };
        list.Items.Insert(0, server);
        entries[pos] = new NbtEntry(Encoding.UTF8.GetBytes("servers"), 9, new NbtList(10, list.Items));

        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, Nbt.Dumps(rootName, entries));
        File.Move(tmp, path, true);
        return true;
    }
}
