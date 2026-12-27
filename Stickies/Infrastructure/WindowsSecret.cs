using System;
using System.IO;
using System.Security.Cryptography;
using Stickies.Core.Web;

namespace Stickies.Infrastructure
{
    /// <summary>Encrypts with Windows' own key for the signed-in user (DPAPI): nobody else, and no other computer, can read it.</summary>
    public static class WindowsSecret
    {
        private static readonly byte[] Purpose = System.Text.Encoding.UTF8.GetBytes("Stickies web copy");

        public static byte[] Protect(byte[] secret) => ProtectedData.Protect(secret, Purpose, DataProtectionScope.CurrentUser);
        public static byte[] Unprotect(byte[] secret) => ProtectedData.Unprotect(secret, Purpose, DataProtectionScope.CurrentUser);

        public static WebAccountStore AccountStore() => new WebAccountStore(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Stickies", "web.json"), Protect, Unprotect);
    }
}
