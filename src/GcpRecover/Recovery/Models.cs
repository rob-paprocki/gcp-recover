using System.Collections.Generic;

namespace GcpRecover.Recovery
{
    /// <summary>A recovered login and the device it belongs to.</summary>
    public sealed class Credential
    {
        public string Device;    // "Presenter (IV-CAM-I20)", or the processor's name
        public string Address;   // IP address or hostname; empty for a serial device
        public string Port;      // "SSH 22023", or "RS232 on Serial Port 5" for a serial device
        public string Username;  // empty when the device takes only a password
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
