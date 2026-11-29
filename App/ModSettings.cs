using System.Formats.Nrbf;
using System.IO;
using System.Text;

namespace LoRModManager;

internal sealed record Selection(string[] Orders, string[] Enabled);

internal static class ModSettings
{
    private const string GameAssembly = "Assembly-CSharp, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null";

    internal static Selection Read(string path)
    {
        if (!File.Exists(path)) return new([], []);
        using var stream = File.OpenRead(path);
        var root = NrbfDecoder.DecodeClassRecord(stream);
        if (root.TypeName.FullName != "Sd.Di") throw new InvalidDataException("ModSetting.save 的根类型不正确。");
        var lists = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var entry in (root.GetArrayRecord("li") ?? throw new InvalidDataException("缺少 MOD 设置列表。")).GetArray(typeof(Sd.Kv[])))
        {
            if (entry is not ClassRecord item || item.TypeName.FullName != "Sd.Kv")
                throw new InvalidDataException("ModSetting.save 的列表结构不正确。");
            string key = item.GetString("k")!;
            if (key is "orders" or "lastActivated")
                lists[key] = (item.GetArrayRecord("b") ?? throw new InvalidDataException($"缺少 {key} 列表。")).GetArray(typeof(object[])).Cast<PrimitiveTypeRecord<string>>().Select(record => record.Value).ToArray();
        }
        return new(lists["orders"], lists["lastActivated"]);
    }

    // The game accepts these two string lists in its original Sd.Di / Sd.Kv NRBF layout.
    internal static byte[] Encode(Selection selection)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        void Record(byte kind, int id) { w.Write(kind); w.Write(id); }
        void Reference(int id) => Record(9, id);
        void String(int id, string value) { Record(6, id); w.Write(value); }
        void Array(int id, string[] values, ref int nextId)
        {
            Record(16, id);
            w.Write(values.Length);
            foreach (string value in values) String(nextId++, value);
        }

        Record(0, 1); w.Write(-1); w.Write(1); w.Write(0);       // SerializedStreamHeader
        Record(12, 2); w.Write(GameAssembly);                   // BinaryLibrary
        Record(5, 1); w.Write("Sd.Di"); w.Write(1); w.Write("li");
        w.Write((byte)4); w.Write("Sd.Kv[]"); w.Write(2); w.Write(2);
        Reference(3);
        Record(7, 3); w.Write((byte)0); w.Write(1); w.Write(2); // Single custom-class array
        w.Write((byte)4); w.Write("Sd.Kv"); w.Write(2);
        Reference(4); Reference(5);
        Record(5, 4); w.Write("Sd.Kv"); w.Write(2); w.Write("k"); w.Write("b");
        w.Write((byte)1); w.Write((byte)2); w.Write(2);         // String and Object members
        String(6, "orders"); Reference(7);
        Record(1, 5); w.Write(4);                              // Reuse the Sd.Kv class metadata
        String(8, "lastActivated"); Reference(9);
        int nextId = 10;
        Array(7, selection.Orders, ref nextId);
        Array(9, selection.Enabled, ref nextId);
        w.Write((byte)11);                                     // MessageEnd
        return stream.ToArray();
    }

    // Used only to match the on-disk class name in NrbfDecoder; no game code is loaded.
    private sealed class KvPlaceholder { }
}
