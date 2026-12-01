using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace RuBackend.Harness.Plugins;

/// <summary>
/// Checks that an executable carries a valid embedded Authenticode signature made by a named publisher.
/// It uses <c>WinVerifyTrust</c> (no UI, no revocation network calls) for the signature itself, then reads the
/// signer's simple name; a runtime's SHA-256 pin is the primary check and this is the second.
/// </summary>
public static class AuthenticodeVerifier
{
    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    public static bool IsSignedBy(string path, string signerSimpleName)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(path)) return false;
        try
        {
            if (!SignatureIsValid(path)) return false;
            // CreateFromSignedFile is the one .NET call that reads a PE file's embedded signer; its
            // obsolescence note is about loading certificate files, which this does not do. The signature
            // itself was already verified by WinVerifyTrust above.
#pragma warning disable SYSLIB0057
            using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            return string.Equals(certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false), signerSimpleName, StringComparison.Ordinal);
        }
        catch (Exception error) when (error is System.Security.Cryptography.CryptographicException or IOException or ArgumentException)
        {
            return false;
        }
    }

    private static bool SignatureIsValid(string path)
    {
        var file = new WintrustFileInfo { cbStruct = (uint)Marshal.SizeOf<WintrustFileInfo>(), pcwszFilePath = path };
        var filePointer = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustFileInfo>());
        var dataPointer = IntPtr.Zero;
        try
        {
            Marshal.StructureToPtr(file, filePointer, fDeleteOld: false);
            var data = new WintrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WintrustData>(),
                dwUIChoice = 2,            // WTD_UI_NONE
                fdwRevocationChecks = 0,   // WTD_REVOKE_NONE: no network
                dwUnionChoice = 1,         // WTD_CHOICE_FILE
                pFile = filePointer,
                dwStateAction = 0,         // WTD_STATEACTION_IGNORE
                dwProvFlags = 0x10 | 0x1000, // WTD_REVOCATION_CHECK_NONE | WTD_CACHE_ONLY_URL_RETRIEVAL
            };
            dataPointer = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustData>());
            Marshal.StructureToPtr(data, dataPointer, fDeleteOld: false);
            var action = GenericVerifyV2;
            return WinVerifyTrust(IntPtr.Zero, ref action, dataPointer) == 0;
        }
        finally
        {
            if (dataPointer != IntPtr.Zero) Marshal.FreeHGlobal(dataPointer);
            Marshal.FreeHGlobal(filePointer);
        }
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid actionId, IntPtr data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WintrustFileInfo
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }
}
