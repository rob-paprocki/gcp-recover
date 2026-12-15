using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;

namespace GcpRecover.Recovery
{
    /// <summary>
    /// Breadth-first walk of the decoded Extron object graph. Builds a tree for the UI,
    /// a flat text dump, a device/config list, and every recovered credential.
    /// Follows only Extron-namespace objects so it stays inside the asset model.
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
            public int Depth;
        }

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
                if (IsScalar(t)) continue;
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
                        string user = TryStringProp(o, "Username") ?? TryStringProp(o, "UserName");
                        result.Credentials.Add(new Credential { Path = nodePath, Username = user, Password = pass });
                    }
                }

                var children = new List<object>();
                foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (p.GetIndexParameters().Length != 0 || !p.CanRead) continue;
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
                    EnqueueChildren(val, children);
                }

                _dump.Append(new string(' ', Math.Min(frame.Depth, 40) * 2)).Append(label);
                if (node.Scalars.Count > 0)
                    _dump.Append("  {").Append(string.Join(", ", node.Scalars.Select(s => s.Key + "=" + s.Value))).Append("}");
                _dump.Append('\n');

                if (node.IsDevice) result.Devices.Add(node);

                for (int i = children.Count - 1; i >= 0; i--)
                    stack.Push(new Frame { Obj = children[i], Parent = node, Depth = frame.Depth + 1 });
            }

            result.DumpText = _dump.ToString();
            result.NodeCount = _nodeCount;
            result.CapHit = _capHit;
            result.RootTypeName = result.Root?.TypeName;
            return result;
        }

        private static void EnqueueChildren(object val, List<object> into)
        {
            if (val is IEnumerable en && !(val is string))
            {
                foreach (var item in en)
                    if (item != null && IsDomain(item.GetType())) into.Add(item);
                return;
            }
            if (IsDomain(val.GetType())) into.Add(val);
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
            var p = o.GetType().GetProperty(prop, BindingFlags.Public | BindingFlags.Instance);
            if (p == null || !p.CanRead || p.GetIndexParameters().Length != 0 || p.PropertyType != typeof(string)) return null;
            try { return (string)p.GetValue(o, null); } catch { return null; }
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
