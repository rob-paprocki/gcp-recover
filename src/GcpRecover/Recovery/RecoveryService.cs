using System;
using System.IO;

namespace GcpRecover.Recovery
{
    /// <summary>Top-level orchestration: pick the right path for the file type, decode, write artifacts.</summary>
    public sealed class RecoveryService
    {
        private readonly string _gcpDir;
        private readonly ProjectReader _reader;

        public RecoveryService(string gcpDir)
        {
            _gcpDir = gcpDir;
            _reader = new ProjectReader(gcpDir);
        }

        public static bool IsEncrypted(string path)
        {
            string ext = Path.GetExtension(path ?? "").ToLowerInvariant();
            return ext == ".gcpro" || ext == ".gcplus";
        }

        public RecoveryResult Recover(string path, Action<string> log, out OutputWriter writer)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant().TrimStart('.');
            string gcpToRead = path;

            if (IsEncrypted(path))
            {
                log?.Invoke("Encrypted project. Driving GCP to produce a .gcp...");
                gcpToRead = new GcpProDriver(_gcpDir, log).ProduceGcpFromEncrypted(path);
            }

            RecoveryResult result = _reader.ReadGcpFile(gcpToRead, log);
            if (!string.IsNullOrEmpty(ext)) result.Format = ext;
            if (!string.Equals(gcpToRead, path, StringComparison.OrdinalIgnoreCase))
                result.ProducedGcpPath = gcpToRead;
            result.InputPath = path;

            writer = new OutputWriter();
            string outDir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), "recovered");
            writer.Write(result, outDir);
            log?.Invoke("Wrote artifacts to " + outDir);
            return result;
        }
    }
}
