// Schema-driven reading and writing of Telegram API objects. Every constructor and method of the
// current API layer is described in TlSchema.g.cs (generated from schema/api.tl), so any object
// the server sends can be read field by field, and any call can be written, without hand-written
// parsers. Values:
//   int -> int, long -> long, double -> double, string -> string, bytes -> byte[],
//   int128/int256 -> byte[], true (flag) -> bool, Bool -> bool, Vector<T> -> List<object>,
//   any other type -> TlObject.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MetroTelegram.TL
{
    /// <summary>One Telegram API object (or a call): its constructor name and its fields.</summary>
    public sealed class TlObject
    {
        public uint Id { get; internal set; }
        public string Name { get; internal set; }
        public string Type { get; internal set; }
        public readonly Dictionary<string, object> Fields = new Dictionary<string, object>();

        public object this[string key]
        {
            get { object v; return Fields.TryGetValue(key, out v) ? v : null; }
            set { if (value == null) Fields.Remove(key); else Fields[key] = value; }
        }

        public bool Is(string name) { return Name == name; }
        public bool Has(string key) { return Fields.ContainsKey(key); }

        public int Int(string key) { var v = this[key]; return v == null ? 0 : Convert.ToInt32(v); }
        public long Long(string key) { var v = this[key]; return v == null ? 0 : Convert.ToInt64(v); }
        public double Double(string key) { var v = this[key]; return v == null ? 0 : Convert.ToDouble(v); }
        public string Str(string key) { return this[key] as string ?? ""; }
        public byte[] Bytes(string key) { return this[key] as byte[]; }
        public bool Flag(string key) { var v = this[key]; return v is bool && (bool)v; }
        public TlObject Obj(string key) { return this[key] as TlObject; }

        public List<object> Vec(string key) { return this[key] as List<object> ?? new List<object>(); }

        public IEnumerable<TlObject> Objs(string key)
        {
            foreach (var o in Vec(key)) { var t = o as TlObject; if (t != null) yield return t; }
        }

        public override string ToString() { return Name; }
    }

    /// <summary>A Telegram error answer (rpc_error), such as FLOOD_WAIT_30.</summary>
    public sealed class TlRpcException : InvalidOperationException
    {
        public int Code { get; private set; }
        public TlRpcException(int code, string message) : base(message) { Code = code; }
    }

    public static class Tl
    {
        public const uint VectorId = 0x1cb5c415, BoolTrueId = 0x997275b5, BoolFalseId = 0xbc799737,
                          GzipPackedId = 0x3072cfa1, RpcErrorId = 0x2144ca19;

        public static int Layer { get { return TlSchema.Layer; } }

        /// <summary>Makes an object or a call: Tl.New("inputPeerUser", "user_id", 5, "access_hash", 7L).</summary>
        public static TlObject New(string name, params object[] keysAndValues)
        {
            var c = TlSchema.ByName(name);
            if (c == null) throw new ArgumentException("Unknown Telegram constructor or method: " + name);
            var o = new TlObject { Id = c.Id, Name = c.Name, Type = c.Type };
            for (int i = 0; i + 1 < keysAndValues.Length; i += 2)
                o[(string)keysAndValues[i]] = keysAndValues[i + 1];
            return o;
        }

        // ---------------- writing ----------------

        public static byte[] Serialize(TlObject o)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                WriteObject(w, o);
                w.Flush();
                return ms.ToArray();
            }
        }

        static void WriteObject(BinaryWriter w, TlObject o)
        {
            var c = TlSchema.ById(o.Id) ?? TlSchema.ByName(o.Name);
            if (c == null) throw new ArgumentException("Unknown Telegram constructor: " + o.Name);
            w.Write(c.Id);
            WriteFields(w, c, o);
        }

        static void WriteFields(BinaryWriter w, TlCombinator c, TlObject o)
        {
            foreach (var p in c.Params)
            {
                if (p.Kind == TlKind.Flags)
                {
                    int flags = 0;
                    foreach (var q in c.Params)
                        if (q.FlagField == p.Name && IsSet(q, o[q.Name])) flags |= 1 << q.FlagBit;
                    w.Write(flags);
                    continue;
                }
                object v = o[p.Name];
                if (p.FlagField != null && !IsSet(p, v)) continue;
                if (p.Kind == TlKind.True) continue;
                if (v == null) throw new ArgumentException(c.Name + ": " + p.Name + " is required");
                WriteValue(w, p.Type, v);
            }
        }

        static bool IsSet(TlParam p, object v)
        {
            if (v == null) return false;
            if (p.Kind == TlKind.True) return v is bool && (bool)v;
            return true;
        }

        static void WriteValue(BinaryWriter w, TlTypeRef t, object v)
        {
            switch (t.Kind)
            {
                case TlKind.Int: w.Write(Convert.ToInt32(v)); break;
                case TlKind.Long: w.Write(Convert.ToInt64(v)); break;
                case TlKind.Double: w.Write(Convert.ToDouble(v)); break;
                case TlKind.Int128: case TlKind.Int256: w.Write((byte[])v); break;
                case TlKind.String:
                    WriteBytes(w, v is string ? Encoding.UTF8.GetBytes((string)v) : (byte[])v); break;
                case TlKind.Bytes:
                    WriteBytes(w, v is string ? Encoding.UTF8.GetBytes((string)v) : (byte[])v); break;
                case TlKind.Bool: w.Write((bool)v ? BoolTrueId : BoolFalseId); break;
                case TlKind.Vector:
                case TlKind.BareVector:
                    var list = (System.Collections.IList)v;
                    if (t.Kind == TlKind.Vector) w.Write(VectorId);
                    w.Write(list.Count);
                    foreach (var item in list) WriteValue(w, t.Element, item);
                    break;
                case TlKind.Any:      // !X: a whole call
                case TlKind.Object:
                    if (v is byte[]) { w.Write((byte[])v); break; }     // already serialized
                    WriteObject(w, (TlObject)v); break;
                case TlKind.BareObject:
                    var o = (TlObject)v;
                    WriteFields(w, TlSchema.ByName(t.Name), o); break;
                default: throw new ArgumentException("Can't write " + t.Kind);
            }
        }

        static void WriteBytes(BinaryWriter w, byte[] b)
        {
            int len = b.Length, pad;
            if (len < 254) { w.Write((byte)len); pad = (4 - (len + 1) % 4) % 4; }
            else { w.Write((byte)254); w.Write((byte)(len & 0xff)); w.Write((byte)((len >> 8) & 0xff)); w.Write((byte)((len >> 16) & 0xff)); pad = (4 - len % 4) % 4; }
            w.Write(b);
            for (int i = 0; i < pad; i++) w.Write((byte)0);
        }

        // ---------------- reading ----------------

        /// <summary>Reads one boxed value (an object, a Bool or a vector) from a server answer.</summary>
        public static object Deserialize(byte[] data)
        {
            using (var r = new BinaryReader(new MemoryStream(data)))
                return ReadBoxed(r, null);
        }

        /// <summary>Reads a server answer that is an object; throws on an rpc_error answer.</summary>
        public static TlObject DeserializeObject(byte[] data)
        {
            var v = Deserialize(data);
            var o = v as TlObject;
            if (o != null && o.Name == "rpc_error") throw new TlRpcException(o.Int("error_code"), o.Str("error_message"));
            if (o == null) throw new InvalidDataException("Expected an object from Telegram, got " + (v == null ? "nothing" : v.GetType().Name));
            return o;
        }

        /// <summary>Reads the answer to a call, using the call's declared result type (so that a
        /// Vector&lt;long&gt; answer reads as longs). Throws TlRpcException on an rpc_error answer.</summary>
        public static object DeserializeResult(byte[] data, TlObject call)
        {
            var c = TlSchema.ById(call.Id) ?? TlSchema.ByName(call.Name);
            var expected = c == null ? null : TlSchema.TypeOf(c.Type);
            object v;
            using (var r = new BinaryReader(new MemoryStream(data)))
                v = ReadBoxed(r, expected);
            var o = v as TlObject;
            if (o != null && o.Name == "rpc_error") throw new TlRpcException(o.Int("error_code"), o.Str("error_message"));
            return v;
        }

        static object ReadBoxed(BinaryReader r, TlTypeRef expected)
        {
            uint id = r.ReadUInt32();
            if (id == BoolTrueId) return true;
            if (id == BoolFalseId) return false;
            if (id == VectorId)
            {
                var elem = expected != null && expected.Element != null ? expected.Element : null;
                return ReadVectorBody(r, elem);
            }
            if (id == GzipPackedId)
            {
                byte[] packed = ReadBytes(r);
                using (var inner = new BinaryReader(new MemoryStream(Gunzip(packed))))
                    return ReadBoxed(inner, expected);
            }
            if (id == RpcErrorId)
            {
                var err = new TlObject { Id = id, Name = "rpc_error", Type = "RpcError" };
                err["error_code"] = r.ReadInt32();
                err["error_message"] = ReadString(r);
                return err;
            }
            var c = TlSchema.ById(id);
            if (c == null) throw new InvalidDataException(string.Format("Unknown constructor 0x{0:x8} from Telegram", id));
            return ReadFields(r, c);
        }

        static TlObject ReadFields(BinaryReader r, TlCombinator c)
        {
            var o = new TlObject { Id = c.Id, Name = c.Name, Type = c.Type };
            var flagValues = new Dictionary<string, int>();
            foreach (var p in c.Params)
            {
                if (p.Kind == TlKind.Flags) { int f = r.ReadInt32(); flagValues[p.Name] = f; o.Fields[p.Name] = f; continue; }
                if (p.FlagField != null)
                {
                    int f; flagValues.TryGetValue(p.FlagField, out f);
                    bool set = (f & (1 << p.FlagBit)) != 0;
                    if (p.Kind == TlKind.True) { if (set) o.Fields[p.Name] = true; continue; }
                    if (!set) continue;
                }
                o.Fields[p.Name] = ReadValue(r, p.Type);
            }
            return o;
        }

        static object ReadValue(BinaryReader r, TlTypeRef t)
        {
            switch (t.Kind)
            {
                case TlKind.Int: return r.ReadInt32();
                case TlKind.Long: return r.ReadInt64();
                case TlKind.Double: return r.ReadDouble();
                case TlKind.Int128: return r.ReadBytes(16);
                case TlKind.Int256: return r.ReadBytes(32);
                case TlKind.String: return ReadString(r);
                case TlKind.Bytes: return ReadBytes(r);
                case TlKind.True: return true;
                case TlKind.BareVector: return ReadVectorBody(r, t.Element);
                case TlKind.BareObject: return ReadFields(r, TlSchema.ByName(t.Name));
                default: return ReadBoxed(r, t);   // Object, Bool, Vector
            }
        }

        static List<object> ReadVectorBody(BinaryReader r, TlTypeRef elem)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > 1000000) throw new InvalidDataException("Bad vector length " + n);
            var list = new List<object>(n);
            for (int i = 0; i < n; i++)
                list.Add(elem == null ? ReadBoxed(r, null) : ReadValue(r, elem));
            return list;
        }

        static byte[] ReadBytes(BinaryReader r)
        {
            int len = r.ReadByte(), pad;
            if (len == 254) { len = r.ReadByte() | (r.ReadByte() << 8) | (r.ReadByte() << 16); pad = (4 - len % 4) % 4; }
            else pad = (4 - (len + 1) % 4) % 4;
            byte[] b = r.ReadBytes(len);
            if (b.Length != len) throw new EndOfStreamException();
            if (pad > 0) r.ReadBytes(pad);
            return b;
        }

        static string ReadString(BinaryReader r) { var b = ReadBytes(r); return Encoding.UTF8.GetString(b, 0, b.Length); }

        /// <summary>Unpacks gzip_packed data (Bouncy Castle's zlib, available on both platforms).</summary>
        public static byte[] Gunzip(byte[] gz)
        {
            int offset = 0;
            if (gz.Length >= 10 && gz[0] == 0x1F && gz[1] == 0x8B)
            {
                offset = 10;
                byte flg = gz[3];
                if ((flg & 4) != 0) offset += 2 + (gz[offset] | (gz[offset + 1] << 8));   // FEXTRA
                if ((flg & 8) != 0) { while (gz[offset] != 0) offset++; offset++; }        // FNAME
                if ((flg & 16) != 0) { while (gz[offset] != 0) offset++; offset++; }       // FCOMMENT
                if ((flg & 2) != 0) offset += 2;                                           // FHCRC
            }
            using (var input = new MemoryStream(gz, offset, gz.Length - offset))
            using (var z = new Org.BouncyCastle.Utilities.Zlib.ZInputStream(input, true))
            using (var output = new MemoryStream())
            {
                byte[] buf = new byte[8192];
                int n;
                while ((n = z.Read(buf, 0, buf.Length)) > 0) output.Write(buf, 0, n);
                return output.ToArray();
            }
        }
    }

    // ---------------- the schema, parsed on first use ----------------

    internal enum TlKind { Int, Long, Double, String, Bytes, Int128, Int256, True, Flags, Bool, Vector, BareVector, Object, BareObject, Any }

    internal sealed class TlTypeRef
    {
        public TlKind Kind;
        public string Name;        // the type or bare constructor name
        public TlTypeRef Element;  // vectors
    }

    internal sealed class TlParam
    {
        public string Name;
        public TlKind Kind { get { return Type.Kind; } }
        public TlTypeRef Type;
        public string FlagField;   // "flags" / "flags2" when conditional
        public int FlagBit;
    }

    internal sealed class TlCombinator
    {
        public uint Id;
        public string Name;
        public string Type;
        public List<TlParam> Params = new List<TlParam>();
    }

    internal static partial class TlSchema
    {
        static readonly object _lock = new object();
        static Dictionary<uint, TlCombinator> _byId;
        static Dictionary<string, TlCombinator> _byName;
        static Dictionary<string, string> _raw;   // name -> definition, parsed on first use

        static void Load()
        {
            if (_byId != null) return;
            lock (_lock)
            {
                if (_byId != null) return;
                var byId = new Dictionary<uint, TlCombinator>();
                var raw = new Dictionary<string, string>();
                var rawById = new Dictionary<uint, string>();
                foreach (var list in new[] { Constructors, Methods })
                    foreach (var line in list)
                    {
                        int sp = line.IndexOf(' '), sp2 = line.IndexOf(' ', sp + 1);
                        uint id = Convert.ToUInt32(line.Substring(0, sp), 16);
                        string name = line.Substring(sp + 1, sp2 - sp - 1);
                        if (!rawById.ContainsKey(id)) rawById[id] = line;
                        if (!raw.ContainsKey(name)) raw[name] = line;
                    }
                _raw = raw;
                _rawById = rawById;
                _byName = new Dictionary<string, TlCombinator>();
                _byId = byId;
            }
        }

        static Dictionary<uint, string> _rawById;

        public static TlCombinator ById(uint id)
        {
            Load();
            lock (_lock)
            {
                TlCombinator c;
                if (_byId.TryGetValue(id, out c)) return c;
                string line;
                if (!_rawById.TryGetValue(id, out line)) return null;
                c = Parse(line);
                _byId[id] = c;
                return c;
            }
        }

        public static TlCombinator ByName(string name)
        {
            Load();
            lock (_lock)
            {
                TlCombinator c;
                if (_byName.TryGetValue(name, out c)) return c;
                string line;
                if (!_raw.TryGetValue(name, out line)) return null;
                c = Parse(line);
                _byName[name] = c;
                return c;
            }
        }

        static TlCombinator Parse(string line)
        {
            // "7600b9d3 message flags:# out:flags.1?true ... = Message"
            int eq = line.LastIndexOf(" = ", StringComparison.Ordinal);
            var head = line.Substring(0, eq).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var c = new TlCombinator { Id = Convert.ToUInt32(head[0], 16), Name = head[1], Type = line.Substring(eq + 3).Trim() };
            for (int i = 2; i < head.Length; i++)
            {
                string part = head[i];
                int colon = part.IndexOf(':');
                var p = new TlParam { Name = part.Substring(0, colon) };
                string type = part.Substring(colon + 1);
                int q = type.IndexOf('?');
                if (q > 0)
                {
                    string cond = type.Substring(0, q);
                    int dot = cond.IndexOf('.');
                    p.FlagField = cond.Substring(0, dot);
                    p.FlagBit = int.Parse(cond.Substring(dot + 1));
                    type = type.Substring(q + 1);
                }
                p.Type = ParseType(type);
                c.Params.Add(p);
            }
            return c;
        }

        public static TlTypeRef TypeOf(string t) { return ParseType(t); }

        static TlTypeRef ParseType(string t)
        {
            switch (t)
            {
                case "#": return new TlTypeRef { Kind = TlKind.Flags };
                case "int": return new TlTypeRef { Kind = TlKind.Int };
                case "long": return new TlTypeRef { Kind = TlKind.Long };
                case "double": return new TlTypeRef { Kind = TlKind.Double };
                case "string": return new TlTypeRef { Kind = TlKind.String };
                case "bytes": return new TlTypeRef { Kind = TlKind.Bytes };
                case "int128": return new TlTypeRef { Kind = TlKind.Int128 };
                case "int256": return new TlTypeRef { Kind = TlKind.Int256 };
                case "true": return new TlTypeRef { Kind = TlKind.True };
                case "Bool": return new TlTypeRef { Kind = TlKind.Bool };
                case "!X": return new TlTypeRef { Kind = TlKind.Any };
            }
            if (t.StartsWith("Vector<", StringComparison.Ordinal))
                return new TlTypeRef { Kind = TlKind.Vector, Element = ParseType(t.Substring(7, t.Length - 8)) };
            if (t.StartsWith("vector<", StringComparison.Ordinal))
                return new TlTypeRef { Kind = TlKind.BareVector, Element = ParseType(t.Substring(7, t.Length - 8)) };
            // a bare constructor name starts with a lower-case letter after any namespace
            string local = t.Substring(t.LastIndexOf('.') + 1);
            if (local.Length > 0 && char.IsLower(local[0])) return new TlTypeRef { Kind = TlKind.BareObject, Name = t };
            return new TlTypeRef { Kind = TlKind.Object, Name = t };
        }
    }
}
