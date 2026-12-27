using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Stickies.Core.Persistence;

namespace Stickies.Core.Web
{
    /// <summary>This computer's connection to the web copy: made once with a <see cref="ConnectCode"/>.</summary>
    public sealed class WebAccount
    {
        [JsonProperty(Order = -10)] public int SchemaVersion { get; set; } = 1;
        public string Address { get; set; }
        public string PublicKey { get; set; }
        public string ServiceName { get; set; }

        /// <summary>Whose account the computer was connected with, as the web calls them.</summary>
        public string Person { get; set; }

        /// <summary>This computer's own key, as it is on disk: only this Windows user can read it.</summary>
        public string ProtectedKey { get; set; }

        /// <summary>The key itself. Never written anywhere.</summary>
        [JsonIgnore] public string Key { get; set; }
    }

    /// <summary><c>%AppData%\Stickies\web.json</c>. The key in it is encrypted by what the store is given.</summary>
    public sealed class WebAccountStore
    {
        private readonly string _path;
        private readonly Func<byte[], byte[]> _protect, _unprotect;

        public WebAccountStore(string path, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect)
        {
            _path = path ?? throw new ArgumentNullException(nameof(path));
            _protect = protect ?? throw new ArgumentNullException(nameof(protect));
            _unprotect = unprotect ?? throw new ArgumentNullException(nameof(unprotect));
        }

        /// <summary>The connection, or null when there is none (or it was made by another Windows user or computer).</summary>
        public WebAccount Load()
        {
            try
            {
                if (!File.Exists(_path)) return null;
                var account = MarkupJson.Deserialize<WebAccount>(File.ReadAllText(_path));
                if (string.IsNullOrWhiteSpace(account?.Address) || string.IsNullOrWhiteSpace(account.ProtectedKey)) return null;
                account.Key = Encoding.UTF8.GetString(_unprotect(Convert.FromBase64String(account.ProtectedKey)));
                return account;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public void Save(WebAccount account)
        {
            account.ProtectedKey = Convert.ToBase64String(_protect(Encoding.UTF8.GetBytes(account.Key)));
            AtomicFile.WriteAllText(_path, MarkupJson.Serialize(account));
        }

        public void Delete()
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
    }
}
