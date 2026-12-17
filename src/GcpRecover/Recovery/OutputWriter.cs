using System;
using System.IO;
using System.Text;

namespace GcpRecover.Recovery
{
    /// <summary>Writes the recovery artifacts (dump / devices / credentials) to disk.</summary>
    public sealed class OutputWriter
    {
        public string DumpPath { get; private set; }
        public string DevicesPath { get; private set; }
        public string CredentialsPath { get; private set; }
        public string OutDir { get; private set; }

        public void Write(RecoveryResult r, string outDir)
        {
            OutDir = outDir;
            Directory.CreateDirectory(outDir);
            string baseName = Path.GetFileNameWithoutExtension(r.InputPath);
            var enc = new UTF8Encoding(false);

            DumpPath = Path.Combine(outDir, baseName + ".dump.txt");
            DevicesPath = Path.Combine(outDir, baseName + ".devices.txt");
            CredentialsPath = Path.Combine(outDir, baseName + ".credentials.txt");

            File.WriteAllText(DumpPath, r.DumpText ?? "", enc);
            File.WriteAllText(DevicesPath, DevicesText(r), enc);
            File.WriteAllText(CredentialsPath, CredentialsText(r), enc);
        }

        public static string DevicesText(RecoveryResult r)
        {
            var sb = new StringBuilder();
            sb.Append("Devices and settings (").Append(r.Devices.Count).Append(" found)\n");
            sb.Append(new string('=', 60)).Append('\n');
            foreach (var d in r.Devices)
            {
                sb.Append(d.Path);
                if (d.Scalars.Count > 0)
                {
                    sb.Append("  {");
                    for (int i = 0; i < d.Scalars.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        sb.Append(d.Scalars[i].Key).Append('=').Append(d.Scalars[i].Value);
                    }
                    sb.Append('}');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        public static string CredentialsText(RecoveryResult r)
        {
            var sb = new StringBuilder();
            sb.Append("Saved logins recovered from: ").Append(r.InputPath).Append('\n');
            sb.Append("Recovered: ").Append(DateTime.Now.ToString("u")).Append('\n');
            sb.Append("Passwords come back in plain text.\n");
            sb.Append(new string('=', 60)).Append('\n');
            foreach (var c in r.Credentials)
            {
                Line(sb, "device  : ", c.Device);
                Line(sb, "address : ", c.Address);
                Line(sb, "port    : ", c.Port);
                Line(sb, "username: ", c.Username);
                sb.Append("password: ").Append(string.IsNullOrEmpty(c.Password) ? "<empty>" : c.Password).Append('\n');
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private static void Line(StringBuilder sb, string label, string value)
        {
            if (!string.IsNullOrEmpty(value)) sb.Append(label).Append(value).Append('\n');
        }

        public static string Mask(string s)
        {
            if (string.IsNullOrEmpty(s)) return "<empty>";
            if (s.Length == 1) return "*";
            return s[0] + new string('*', s.Length - 1);
        }
    }
}
