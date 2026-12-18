using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace RimTaiName.Core
{
    /// <summary>
    /// Windows DPAPI (CryptProtectData / CryptUnprotectData) for the current user, called directly in crypt32.dll.
    /// Reads and writes the same blobs as <c>ProtectedData</c> with <c>DataProtectionScope.CurrentUser</c>, which
    /// is part of net472 but not of the .NET 10 shared framework that RimWorld 1.7 runs on.
    /// No game types: builds for net472 (Mono) and net10.0 (tests and RimWorld 1.7).
    /// </summary>
    internal static class DpapiNative
    {
        /// <summary>Never show a prompt; ProtectedData passes the same flag.</summary>
        private const int CryptProtectUiForbidden = 0x1;

        /// <summary>Encrypts <paramref name="data"/> for the current Windows user. Empty data is allowed.</summary>
        /// <exception cref="PlatformNotSupportedException">Not running on Windows.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="data"/> is null.</exception>
        /// <exception cref="CryptographicException">DPAPI reported an error.</exception>
        public static byte[] Protect(byte[] data, byte[] entropy) => Run(data, nameof(data), entropy, protect: true);

        /// <summary>
        /// Decrypts a blob made by <see cref="Protect"/> or ProtectedData. The caller should clear the returned
        /// plain bytes when done with them.
        /// </summary>
        /// <exception cref="PlatformNotSupportedException">Not running on Windows.</exception>
        /// <exception cref="ArgumentNullException"><paramref name="blob"/> is null.</exception>
        /// <exception cref="CryptographicException">Wrong user or entropy, or a damaged blob.</exception>
        public static byte[] Unprotect(byte[] blob, byte[] entropy) => Run(blob, nameof(blob), entropy, protect: false);

        private static byte[] Run(byte[] input, string inputName, byte[] entropy, bool protect)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT)
                throw new PlatformNotSupportedException("DPAPI is available only on Windows.");
            if (input == null)
                throw new ArgumentNullException(inputName);

            GCHandle inputHandle = default(GCHandle);
            GCHandle entropyHandle = default(GCHandle);
            IntPtr entropyBlob = IntPtr.Zero;
            DataBlob output = default(DataBlob);
            try
            {
                inputHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
                var inputBlob = new DataBlob { Length = input.Length, Pointer = inputHandle.AddrOfPinnedObject() };

                // No entropy (null or empty) is passed as a null pointer.
                if (entropy != null && entropy.Length > 0)
                {
                    entropyHandle = GCHandle.Alloc(entropy, GCHandleType.Pinned);
                    entropyBlob = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(DataBlob)));
                    var blob = new DataBlob { Length = entropy.Length, Pointer = entropyHandle.AddrOfPinnedObject() };
                    Marshal.StructureToPtr(blob, entropyBlob, false);
                }

                bool ok = protect
                    ? CryptProtectData(ref inputBlob, null, entropyBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output)
                    : CryptUnprotectData(ref inputBlob, IntPtr.Zero, entropyBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output);
                if (!ok)
                {
                    int error = Marshal.GetLastWin32Error();
                    throw new CryptographicException(string.Format(
                        CultureInfo.InvariantCulture,
                        "{0} failed (Win32 error 0x{1:X8})",
                        protect ? "CryptProtectData" : "CryptUnprotectData",
                        error));
                }

                var result = new byte[output.Length];
                if (output.Length > 0)
                    Marshal.Copy(output.Pointer, result, 0, output.Length);
                return result;
            }
            finally
            {
                if (output.Pointer != IntPtr.Zero)
                {
                    // The buffer holds the plain text after CryptUnprotectData: clear it before handing it back.
                    // Byte by byte, so nothing is allocated here and the frees below always run.
                    for (int i = 0; i < output.Length; i++)
                        Marshal.WriteByte(output.Pointer, i, 0);
                    LocalFree(output.Pointer);
                }
                if (entropyBlob != IntPtr.Zero)
                    Marshal.FreeHGlobal(entropyBlob);
                if (entropyHandle.IsAllocated)
                    entropyHandle.Free();
                if (inputHandle.IsAllocated)
                    inputHandle.Free();
            }
        }

        /// <summary>DATA_BLOB: a byte count and a pointer.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public int Length;
            public IntPtr Pointer;
        }

        // System DLLs are loaded from System32 only, never from the mod or game folder.
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptProtectData(
            ref DataBlob pDataIn,
            [MarshalAs(UnmanagedType.LPWStr)] string szDataDescr,
            IntPtr pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            int dwFlags,
            out DataBlob pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptUnprotectData(
            ref DataBlob pDataIn,
            IntPtr ppszDataDescr,
            IntPtr pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            int dwFlags,
            out DataBlob pDataOut);

        [DllImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr LocalFree(IntPtr hMem);
    }
}
