using System;
using System.Runtime.InteropServices;

namespace GcpRecover.Recovery
{
    /// <summary>
    /// Reads a process's mandatory integrity level. Windows won't let a process automate one
    /// at a higher level (UIPI hides its controls from UI Automation and drops injected
    /// input), so GcpRecover compares its own level with GCP's before driving it.
    /// </summary>
    internal static class ProcessIntegrity
    {
        /// <summary>The integrity RID of a process (0x2000 Medium, 0x3000 High, ...), or null if it can't be read.</summary>
        public static int? Of(int pid)
        {
            IntPtr process = OpenProcess(ProcessQueryLimitedInformation, false, pid);
            if (process == IntPtr.Zero) return null;
            try { return OfProcessHandle(process); }
            finally { CloseHandle(process); }
        }

        public static int? OfCurrentProcess() => OfProcessHandle(GetCurrentProcess());

        private static int? OfProcessHandle(IntPtr process)
        {
            if (!OpenProcessToken(process, TokenQuery, out IntPtr token)) return null;
            try
            {
                GetTokenInformation(token, TokenIntegrityLevel, IntPtr.Zero, 0, out int size);
                if (size <= 0) return null;
                IntPtr buf = Marshal.AllocHGlobal(size);
                try
                {
                    if (!GetTokenInformation(token, TokenIntegrityLevel, buf, size, out size)) return null;
                    IntPtr sid = Marshal.ReadIntPtr(buf); // TOKEN_MANDATORY_LABEL.Label.Sid
                    int count = Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                    return Marshal.ReadInt32(GetSidSubAuthority(sid, (uint)(count - 1)));
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
            finally { CloseHandle(token); }
        }

        private const uint ProcessQueryLimitedInformation = 0x1000;
        private const uint TokenQuery = 0x0008;
        private const int TokenIntegrityLevel = 25;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool GetTokenInformation(IntPtr token, int infoClass, IntPtr info, int length, out int returnLength);
        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthority(IntPtr sid, uint index);
        [DllImport("advapi32.dll")]
        private static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
    }

    /// <summary>GCP runs at a higher integrity level than GcpRecover, so it can't be driven.</summary>
    public sealed class GcpElevatedException : Exception
    {
        public GcpElevatedException()
            : base("GCP is running as administrator and GCPRecover isn't. GCPRecover cannot proceed unless it is run as administrator.")
        {
        }
    }
}
