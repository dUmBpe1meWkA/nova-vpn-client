using System.Runtime.InteropServices;
using System.Text;

namespace MyVpn.Transport.Security;

internal static class DpapiStringProtector
{
    private const string Prefix = "dpapi:";
    private const int CryptProtectUiForbidden = 0x1;

    public static string Protect(string value)
    {
        if (string.IsNullOrEmpty(value) || IsProtected(value) || !OperatingSystem.IsWindows())
            return value;

        var protectedBytes = ProtectBytes(Encoding.UTF8.GetBytes(value));
        return Prefix + Convert.ToBase64String(protectedBytes);
    }

    public static string Unprotect(string value)
    {
        if (!IsProtected(value) || !OperatingSystem.IsWindows())
            return value;

        var payload = value[Prefix.Length..];
        var bytes = Convert.FromBase64String(payload);
        return Encoding.UTF8.GetString(UnprotectBytes(bytes));
    }

    public static bool IsProtected(string value) =>
        value.StartsWith(Prefix, StringComparison.Ordinal);

    private static byte[] ProtectBytes(byte[] bytes) =>
        CryptTransform(bytes, protect: true);

    private static byte[] UnprotectBytes(byte[] bytes) =>
        CryptTransform(bytes, protect: false);

    private static byte[] CryptTransform(byte[] bytes, bool protect)
    {
        var input = default(DataBlob);
        var output = default(DataBlob);

        try
        {
            input.cbData = bytes.Length;
            input.pbData = Marshal.AllocHGlobal(bytes.Length);
            Marshal.Copy(bytes, 0, input.pbData, bytes.Length);

            var ok = protect
                ? CryptProtectData(ref input, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output);

            if (!ok)
                throw new InvalidOperationException($"DPAPI {(protect ? "protect" : "unprotect")} failed with error {Marshal.GetLastWin32Error()}.");

            var result = new byte[output.cbData];
            Marshal.Copy(output.pbData, result, 0, output.cbData);
            return result;
        }
        finally
        {
            if (input.pbData != IntPtr.Zero)
                Marshal.FreeHGlobal(input.pbData);
            if (output.pbData != IntPtr.Zero)
                LocalFree(output.pbData);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
