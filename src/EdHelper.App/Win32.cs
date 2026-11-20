using System.Runtime.InteropServices;

namespace EdHelper.App;

/// <summary>Minimal Win32 interop. Only called on Windows.</summary>
internal static class Win32
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_BASIC_INFORMATION
    {
        public IntPtr ExitStatus;
        public IntPtr PebBaseAddress;
        public IntPtr AffinityMask;
        public IntPtr BasePriority;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr processHandle, int processInformationClass,
        ref PROCESS_BASIC_INFORMATION processInformation, int processInformationLength, out int returnLength);

    /// <summary>Process id of the process that started this one, or null if unknown.</summary>
    public static int? GetParentProcessId()
    {
        var info = new PROCESS_BASIC_INFORMATION();
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        var status = NtQueryInformationProcess(self.Handle, 0, ref info, Marshal.SizeOf(info), out _);
        return status == 0 ? (int)info.InheritedFromUniqueProcessId : null;
    }
}
