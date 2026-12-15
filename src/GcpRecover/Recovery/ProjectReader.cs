using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace GcpRecover.Recovery
{
    /// <summary>
    /// Reads an unencrypted .gcp (gzip + .NET BinaryFormatter) by reusing the installed
    /// GC Pro assemblies (DataStoreSerializer). Encrypted .gcpro/.gcplus never reach here
    /// directly — they are routed through <see cref="GcpProDriver"/> first, which has a
    /// running GC Pro produce an unencrypted .gcp.
    /// </summary>
    public sealed class ProjectReader
    {
        private readonly string _gcpDir;
        private static bool _resolverHooked;
        private static string _resolveDir;

        public ProjectReader(string gcpDir)
        {
            _gcpDir = gcpDir;
            _resolveDir = gcpDir;
            if (!_resolverHooked)
            {
                AppDomain.CurrentDomain.AssemblyResolve += ResolveFromGcpDir;
                _resolverHooked = true;
            }
        }

        private static Assembly ResolveFromGcpDir(object sender, ResolveEventArgs e)
        {
            try
            {
                string simple = new AssemblyName(e.Name).Name;
                string path = Path.Combine(_resolveDir, simple + ".dll");
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            catch { }
            return null;
        }

        /// <summary>Decode a .gcp file into a RecoveryResult.</summary>
        public RecoveryResult ReadGcpFile(string path, Action<string> log)
        {
            byte[] raw = File.ReadAllBytes(path);
            bool looksGzip = raw.Length > 2 && raw[0] == 0x1f && raw[1] == 0x8b;
            log?.Invoke("Decoding " + Path.GetFileName(path) + " (" + raw.Length + " bytes, " +
                        (looksGzip ? "gzip" : "non-gzip") + ")");

            object root = LoadProject(raw, looksGzip, log);
            if (root == null)
                throw new InvalidDataException("Could not decode the project (deserialization failed).");

            log?.Invoke("Decoded root: " + root.GetType().FullName);
            var result = new GraphWalker().Walk(root, path);
            result.Format = "gcp";
            log?.Invoke("Walked " + result.NodeCount + " nodes; " +
                        result.Devices.Count + " device/config items; " +
                        result.Credentials.Count + " credential(s).");
            return result;
        }

        private object LoadProject(byte[] raw, bool looksGzip, Action<string> log)
        {
            Assembly core = Assembly.LoadFrom(Path.Combine(_gcpDir, "Extron.Configuration.Core.dll"));
            Type tDss = core.GetType("Extron.Configuration.Core.Serialization.DataStoreSerializer", true);
            MethodInfo deserialize = tDss.GetMethod("Deserialize", new[] { typeof(Stream) });

            Func<object> plain = () =>
            {
                object dss = Activator.CreateInstance(tDss);
                using (var ms = new MemoryStream(raw))
                    return deserialize.Invoke(dss, new object[] { ms });
            };

            try { var r = plain(); if (r != null) return r; }
            catch (Exception ex) { log?.Invoke("  (decode failed: " + Flatten(ex) + ")"); }
            return null;
        }

        internal static string Flatten(Exception ex)
        {
            var sb = new StringBuilder();
            for (var e = ex; e != null; e = e.InnerException)
                sb.Append(e.GetType().Name).Append(": ").Append(e.Message).Append(e.InnerException != null ? " -> " : "");
            return sb.ToString();
        }
    }
}
