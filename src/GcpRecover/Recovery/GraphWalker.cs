using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace GcpRecover.Recovery
{
    /// <summary>
    /// Depth-first walk of the decoded Extron object graph. Builds a tree for the UI,
    /// a flat text dump, a device/config list, and every recovered credential.
    /// Follows only Extron-namespace objects so it stays inside the asset model, and skips
    /// the ParentAsset back-reference so each object sits under the asset that owns it.
    /// </summary>
    internal sealed class GraphWalker
    {
        private const int NodeCap = 4_000_000;
        private readonly HashSet<object> _visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        private readonly StringBuilder _dump = new StringBuilder();
        private int _nodeCount;
        private bool _capHit;

        private static readonly string[] NetKeywords =
            { "ip", "address", "host", "port", "model", "mac", "subnet", "gateway", "hostname", "serial", "username", "user", "enabled" };

        private struct Frame
        {
            public object Obj;
            public RecoveredNode Parent;
            public object Owner;   // the object whose property led here
            public string Edge;    // that property's name
            public int Depth;
        }

        // Every asset points back at its parent, and an asset enumerates its children, so
        // following this property walks from a child to all of its siblings.
        private const string BackReference = "ParentAsset";

        // GCP's cached copies of driver files (CachedDriverFileAsset, DriverFileAsset): templates for
        // every model and protocol a driver supports, not devices in the project. Walking them makes
        // the dump several times larger and turns up template logins that look like real ones.
        private static bool IsDriverFile(Type t) => t.Name.EndsWith("DriverFileAsset", StringComparison.Ordinal);

        public RecoveryResult Walk(object root, string inputPath)
        {
            var result = new RecoveryResult { InputPath = inputPath };
            var stack = new Stack<Frame>();
            stack.Push(new Frame { Obj = root, Parent = null, Depth = 0 });

            while (stack.Count > 0)
            {
                if (_nodeCount >= NodeCap) { _capHit = true; break; }
                var frame = stack.Pop();
                object o = frame.Obj;
                if (o == null) continue;
                Type t = o.GetType();
                if (IsScalar(t) || IsDriverFile(t)) continue;
                if (!_visited.Add(o)) continue;
                _nodeCount++;

                string name = TryStringProp(o, "Name");
                string label = name != null ? name + "  [" + t.Name + "]" : t.Name;
                string nodePath = frame.Parent == null ? label : frame.Parent.Path + " / " + label;

                var node = new RecoveredNode
                {
                    Label = label,
                    TypeName = t.Name,
                    Path = nodePath,
                    IsDevice = LooksLikeDevice(t.Name),
                };
                if (frame.Parent == null) result.Root = node;
                else frame.Parent.Children.Add(node);

                // Credential by duck typing.
                var dp = t.GetProperty("DecryptedPassword");
                if (dp != null && dp.CanRead && dp.GetIndexParameters().Length == 0)
                {
                    string pass = SafeGetString(dp, o);
                    if (pass != null)
                    {
                        var cred = new Credential { Password = pass };
                        bool unused = Describe(o, cred, frame.Owner, frame.Edge);
                        // An empty login on a protocol the device doesn't use is a driver default, not a setting.
                        if (!(unused && pass.Length == 0)) result.Credentials.Add(cred);
                    }
                }

                var children = new List<KeyValuePair<object, string>>();
                foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (p.GetIndexParameters().Length != 0 || !p.CanRead || p.Name == BackReference) continue;
                    object val;
                    try { val = p.GetValue(o, null); } catch { continue; }
                    if (val == null) continue;
                    Type vt = val.GetType();
                    if (IsScalar(vt))
                    {
                        string low = p.Name.ToLowerInvariant();
                        if (node.IsDevice || NetKeywords.Any(k => low.Contains(k)))
                            node.Scalars.Add(new KeyValuePair<string, string>(p.Name, Convert.ToString(val)));
                        continue;
                    }
                    if (val is string) continue;
                    EnqueueChildren(val, p.Name, children);
                }
                // An asset enumerates its children. Some, like touch panels in their container, are
                // reachable no other way.
                if (o is IEnumerable) EnqueueChildren(o, null, children);

                _dump.Append(new string(' ', Math.Min(frame.Depth, 40) * 2)).Append(label);
                if (node.Scalars.Count > 0)
                    _dump.Append("  {").Append(string.Join(", ", node.Scalars.Select(s => s.Key + "=" + s.Value))).Append("}");
                _dump.Append('\n');

                if (node.IsDevice) result.Devices.Add(node);

                for (int i = children.Count - 1; i >= 0; i--)
                    stack.Push(new Frame { Obj = children[i].Key, Edge = children[i].Value, Owner = o, Parent = node, Depth = frame.Depth + 1 });
            }

            result.DumpText = _dump.ToString();
            result.NodeCount = _nodeCount;
            result.CapHit = _capHit;
            result.RootTypeName = result.Root?.TypeName;
            return result;
        }

        private static void EnqueueChildren(object val, string edge, List<KeyValuePair<object, string>> into)
        {
            if (val is IEnumerable en && !(val is string))
            {
                foreach (var item in en)
                    if (item != null && IsDomain(item.GetType())) into.Add(new KeyValuePair<object, string>(item, edge));
                return;
            }
            if (IsDomain(val.GetType())) into.Add(new KeyValuePair<object, string>(val, edge));
        }

        /// <summary>
        /// Fills in where a login is used, from the assets above it. A device driver's login sits
        /// under the driver's protocol (address, port, connection type), then the driver model,
        /// then the driver as named in the project, then the processor port it's on. A processor's
        /// own logins sit under the processor (address, hostname, model). Anything else falls back
        /// to the object and property that hold it. Returns true when the login belongs to a
        /// protocol the device's port doesn't use.
        /// </summary>
        private static bool Describe(object cred, Credential c, object owner, string edge)
        {
            object protocol = null, model = null, driver = null, slot = null, controller = null;
            object a = cred;
            for (int i = 0; i < 12 && (a = GetProp(a, BackReference)) != null; i++)
            {
                string tn = a.GetType().Name;
                if (protocol == null && tn.EndsWith("ProtocolAsset", StringComparison.Ordinal)) protocol = a;
                else if (model == null && tn.EndsWith("DriverModelAsset", StringComparison.Ordinal)) model = a;
                else if (driver == null && tn.EndsWith("DriverInstanceAsset", StringComparison.Ordinal)) driver = a;
                else if (slot == null && tn.EndsWith("PortAsset", StringComparison.Ordinal)) slot = a;
                else if (driver == null && TryStringProp(a, "ModelName") != null && TryStringProp(a, "Address") != null)
                {
                    controller = a;
                    break;
                }
                if (driver != null && slot != null) break;
            }

            string name = TryStringProp(cred, "Name");
            if (driver != null)
            {
                c.Device = WithModel(TryStringProp(driver, "Name"), TryStringProp(model, "Name"));
                string kind = Kind(GetProp(protocol, "Compatibility"));
                string address = TryStringProp(protocol, "Address");
                // A driver can offer more than one protocol; the port uses the one selected on it.
                object selected = GetProp(slot, "SelectedProtocol");
                bool unused = protocol != null && selected != null && !ReferenceEquals(selected, protocol);
                if (address != null)
                {
                    c.Address = address;
                    c.Port = Words(kind, Positive(GetProp(protocol, "Port")));           // "SSH 22023"
                }
                else
                {
                    string slotName = unused ? null : TryStringProp(slot, "Name");
                    c.Port = kind == null ? slotName : Words(kind, slotName == null ? null : "on " + slotName); // "RS232 on Serial Port 5"
                }
                if (unused) c.Port = string.IsNullOrEmpty(c.Port) ? "not selected" : c.Port + ", not selected";
                // A driver that takes only a password still stores a placeholder name.
                c.Username = Equals(GetProp(protocol, "ShowUsername"), false) ? null : name;
                return unused;
            }
            if (controller != null)
            {
                // Processors and touch panels. eBUS panels and Control for Web have no address of their own.
                c.Device = WithModel(TryStringProp(controller, "Name"), TryStringProp(controller, "ModelName"));
                string address = TryStringProp(controller, "Address");
                c.Address = Join(address, TryStringProp(controller, "Hostname"));
                if (!string.IsNullOrEmpty(address)) c.Port = Positive(GetProp(controller, "Port"));
                c.Username = name;
                return false;
            }
            string ownerName = owner == null ? null : TryStringProp(owner, "Name") ?? owner.GetType().Name;
            c.Device = ownerName == null ? name : Join(ownerName, edge);
            c.Username = TryStringProp(cred, "Username") ?? TryStringProp(cred, "UserName");
            return false;
        }

        // "Presenter" + "IV-CAM-I20" -> "Presenter (IV-CAM-I20)"; a name that already has the model stays as it is.
        private static string WithModel(string name, string model)
        {
            if (string.IsNullOrEmpty(model) || (name != null && name.IndexOf(model, StringComparison.OrdinalIgnoreCase) >= 0))
                return name;
            return string.IsNullOrEmpty(name) ? model : name + " (" + model + ")";
        }

        // Address + hostname -> "address (hostname)"; either part can be missing.
        private static string Join(string main, string extra)
        {
            if (string.IsNullOrEmpty(extra)) return main;
            return string.IsNullOrEmpty(main) ? extra : main + " (" + extra + ")";
        }

        private static string Words(string a, string b)
        {
            if (string.IsNullOrEmpty(a)) return b;
            return string.IsNullOrEmpty(b) ? a : a + " " + b;
        }

        // GCP's connection type: Ethernet_SSH -> SSH, Serial_RS232 -> RS232, Embedded_Driver -> Embedded Driver.
        private static string Kind(object compatibility)
        {
            string s = compatibility?.ToString();
            if (string.IsNullOrEmpty(s) || s == "0" || s == "None") return null;
            return Regex.Replace(s, @"\b(Ethernet|Serial)_", "").Replace('_', ' ');
        }

        private static string Positive(object port)
        {
            return port is int n && n > 0 ? n.ToString() : null;
        }

        // Some Extron assets redeclare a property in a subclass, so look it up from the most derived type down.
        private static object GetProp(object o, string prop)
        {
            if (o == null) return null;
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                var p = t.GetProperty(prop, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (p == null || !p.CanRead || p.GetIndexParameters().Length != 0) continue;
                try { return p.GetValue(o, null); } catch { return null; }
            }
            return null;
        }

        private static bool IsDomain(Type t)
        {
            string ns = t.Namespace ?? "";
            return ns.StartsWith("Extron", StringComparison.Ordinal);
        }

        private static bool LooksLikeDevice(string typeName)
        {
            string n = typeName.ToLowerInvariant();
            return n.Contains("controller") || n.Contains("system") || n.Contains("device")
                || n.Contains("processor") || n.Contains("touchpanel") || n.Contains("panel")
                || n.Contains("adapter") || n.Contains("ethernetprotocol") || n.Contains("stream");
        }

        private static bool IsScalar(Type t)
        {
            return t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal)
                || t == typeof(DateTime) || t == typeof(DateTimeOffset) || t == typeof(TimeSpan)
                || t == typeof(Guid) || t == typeof(byte[]);
        }

        private static string TryStringProp(object o, string prop)
        {
            return GetProp(o, prop) as string;
        }

        private static string SafeGetString(PropertyInfo p, object o)
        {
            try { var v = p.GetValue(o, null); return v?.ToString() ?? ""; } catch { return null; }
        }
    }

    internal sealed class ReferenceEqualityComparer : IEqualityComparer<object>
    {
        public static readonly ReferenceEqualityComparer Instance = new ReferenceEqualityComparer();
        public new bool Equals(object x, object y) => ReferenceEquals(x, y);
        public int GetHashCode(object obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }
}
