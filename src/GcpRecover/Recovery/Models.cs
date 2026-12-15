using System.Collections.Generic;

namespace GcpRecover.Recovery
{
    /// <summary>A recovered login (processor / touch panel / stream / email, etc.).</summary>
    public sealed class Credential
    {
        public string Path;
        public string Username;
        public string Password;
    }

    /// <summary>One node in the decoded project tree, for the UI.</summary>
    public sealed class RecoveredNode
    {
        public string Label;
        public string TypeName;
        public bool IsDevice;
        public string Path;
        public readonly List<KeyValuePair<string, string>> Scalars = new List<KeyValuePair<string, string>>();
        public readonly List<RecoveredNode> Children = new List<RecoveredNode>();
    }

    /// <summary>Everything pulled out of one project file.</summary>
    public sealed class RecoveryResult
    {
        public RecoveredNode Root;
        public readonly List<RecoveredNode> Devices = new List<RecoveredNode>();
        public readonly List<Credential> Credentials = new List<Credential>();
        public string DumpText;
        public int NodeCount;
        public bool CapHit;
        public string RootTypeName;
        public string InputPath;
        public string Format;          // "gcp" | "gcpro" | "gcplus"
        public string ProducedGcpPath; // set when an encrypted file was routed through GC Pro
    }
}
