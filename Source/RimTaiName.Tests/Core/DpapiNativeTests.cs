using System;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using RimTaiName.Core;
using Xunit;

namespace RimTaiName.Tests.Core
{
    /// <summary>
    /// DpapiNative must read and write the same blobs as ProtectedData (CurrentUser), so a key saved by
    /// RimTaiName 1.0.x on RimWorld 1.6 still loads after the switch, and the other way around.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public class DpapiNativeTests
    {
        private static readonly byte[] Plain = Encoding.UTF8.GetBytes("RimTaiName DPAPI test text 臺灣譯名");

        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RimTaiName.Tests.Entropy");

        private static void RequireWindows() => Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI exists only on Windows");

        [Fact]
        public void RoundTrip_ReturnsOriginalBytes()
        {
            RequireWindows();
            byte[] blob = DpapiNative.Protect(Plain, Entropy);
            Assert.NotEqual(Plain, blob);
            Assert.Equal(Plain, DpapiNative.Unprotect(blob, Entropy));
        }

        [Fact]
        public void Unprotect_ReadsProtectedDataBlob()
        {
            RequireWindows();
            byte[] blob = ProtectedData.Protect(Plain, Entropy, DataProtectionScope.CurrentUser);
            Assert.Equal(Plain, DpapiNative.Unprotect(blob, Entropy));
        }

        [Fact]
        public void Protect_BlobIsReadByProtectedData()
        {
            RequireWindows();
            byte[] blob = DpapiNative.Protect(Plain, Entropy);
            Assert.Equal(Plain, ProtectedData.Unprotect(blob, Entropy, DataProtectionScope.CurrentUser));
        }

        [Fact]
        public void NoEntropy_RoundTripsAndMatchesProtectedData()
        {
            RequireWindows();
            Assert.Equal(Plain, DpapiNative.Unprotect(DpapiNative.Protect(Plain, null), null));
            Assert.Equal(Plain, ProtectedData.Unprotect(DpapiNative.Protect(Plain, null), null, DataProtectionScope.CurrentUser));
            Assert.Equal(Plain, DpapiNative.Unprotect(ProtectedData.Protect(Plain, null, DataProtectionScope.CurrentUser), null));

            // An empty entropy array means no entropy, as with ProtectedData.
            Assert.Equal(Plain, DpapiNative.Unprotect(DpapiNative.Protect(Plain, new byte[0]), null));
        }

        [Fact]
        public void EmptyData_RoundTrips()
        {
            RequireWindows();
            byte[] blob = DpapiNative.Protect(new byte[0], Entropy);
            Assert.NotEmpty(blob);
            Assert.Empty(DpapiNative.Unprotect(blob, Entropy));
            Assert.Empty(ProtectedData.Unprotect(blob, Entropy, DataProtectionScope.CurrentUser));
        }

        [Fact]
        public void Unprotect_WrongEntropy_Throws()
        {
            RequireWindows();
            byte[] blob = DpapiNative.Protect(Plain, Entropy);
            Assert.Throws<CryptographicException>(() => DpapiNative.Unprotect(blob, Encoding.UTF8.GetBytes("other entropy")));
            Assert.Throws<CryptographicException>(() => DpapiNative.Unprotect(blob, null));
        }

        [Fact]
        public void Unprotect_DamagedBlob_Throws()
        {
            RequireWindows();
            byte[] blob = DpapiNative.Protect(Plain, Entropy);
            blob[blob.Length - 1] ^= 0xFF;
            Assert.Throws<CryptographicException>(() => DpapiNative.Unprotect(blob, Entropy));
            Assert.Throws<CryptographicException>(() => DpapiNative.Unprotect(new byte[] { 1, 2, 3, 4 }, Entropy));
        }

        [Fact]
        public void NullInput_Throws()
        {
            RequireWindows();
            Assert.Equal("data", Assert.Throws<ArgumentNullException>(() => DpapiNative.Protect(null, Entropy)).ParamName);
            Assert.Equal("blob", Assert.Throws<ArgumentNullException>(() => DpapiNative.Unprotect(null, Entropy)).ParamName);
        }
    }
}
