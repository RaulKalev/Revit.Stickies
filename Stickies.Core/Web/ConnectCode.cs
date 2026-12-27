using System;
using System.Text;
using Newtonsoft.Json;

namespace Stickies.Core.Web
{
    /// <summary>
    /// The code a person copies from their account page on the web and pastes into Stickies once per computer. It says where
    /// the web copy is kept, so Stickies itself knows no address: <c>stickies1_</c> followed by base64url JSON.
    /// </summary>
    public sealed class ConnectCode
    {
        public const string Prefix = "stickies1_";

        /// <summary>Where the functions are called, ending with a slash.</summary>
        [JsonProperty("u")] public string Address { get; set; }

        /// <summary>The key every caller sends along; it is public and opens nothing by itself.</summary>
        [JsonProperty("k")] public string PublicKey { get; set; }

        /// <summary>The one-time code this computer gets its own key for.</summary>
        [JsonProperty("c")] public string Code { get; set; }

        /// <summary>What people call the place where the notes show up.</summary>
        [JsonProperty("n")] public string ServiceName { get; set; }

        public override string ToString() =>
            Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(this))).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        /// <summary>Reads a pasted code; null when it is not one. Spaces and line breaks from copying do not matter.</summary>
        public static ConnectCode Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var clean = new StringBuilder(text.Length);
            foreach (var c in text)
                if (!char.IsWhiteSpace(c) && c != '"' && c != '\'') clean.Append(c);
            var s = clean.ToString();
            if (!s.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                s = s.Substring(Prefix.Length).Replace('-', '+').Replace('_', '/');
                var json = Encoding.UTF8.GetString(Convert.FromBase64String(s.PadRight((s.Length + 3) / 4 * 4, '=')));
                var code = JsonConvert.DeserializeObject<ConnectCode>(json);
                return code != null && !string.IsNullOrWhiteSpace(code.Code) && !string.IsNullOrWhiteSpace(code.PublicKey) && IsSafe(code.Address) ? code : null;
            }
            catch (Exception)
            {
                return null; // cut off or changed on the way
            }
        }

        /// <summary>The notes and the key never go over an unencrypted connection (this computer itself is fine, for tests).</summary>
        private static bool IsSafe(string address) =>
            Uri.TryCreate(address, UriKind.Absolute, out var uri) && string.IsNullOrEmpty(uri.UserInfo) &&
            (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));
    }
}
