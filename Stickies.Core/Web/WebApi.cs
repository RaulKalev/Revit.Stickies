using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Stickies.Core.Models;
using Stickies.Core.Persistence;

namespace Stickies.Core.Web
{
    /// <summary>
    /// Calls the web copy's functions over HTTPS: one POST with a JSON object per call. The address and the public key come
    /// from the <see cref="ConnectCode"/>; what each function does is in docs/WEB-COPY.md.
    /// </summary>
    public sealed class WebApi : IWebApi
    {
        private static readonly Lazy<HttpClient> Client = new Lazy<HttpClient>(CreateClient);

        private readonly Uri _address;
        private readonly string _publicKey;

        public WebApi(string address, string publicKey)
        {
            _address = new Uri(address.EndsWith("/", StringComparison.Ordinal) ? address : address + "/");
            _publicKey = publicKey;
        }

        private static HttpClient CreateClient()
        {
#pragma warning disable SYSLIB0014 // only .NET Framework looks at it; there, an older host may have left TLS 1.2 out
            var protocols = ServicePointManager.SecurityProtocol;
            if (protocols != 0 && (protocols & SecurityProtocolType.Tls12) == 0) ServicePointManager.SecurityProtocol = protocols | SecurityProtocolType.Tls12;
#pragma warning restore SYSLIB0014
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                AllowAutoRedirect = false, // the key goes only where the code said
                UseCookies = false,
                DefaultProxyCredentials = CredentialCache.DefaultCredentials
            };
            return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        }

        public async Task<WebConnection> ConnectAsync(string code, string computer, string windowsUser, string version)
        {
            var json = await CallAsync("stickies_connect", new { p_code = code, p_computer = computer, p_windows_user = windowsUser, p_version = version }).ConfigureAwait(false);
            return Read<WebConnection>(json);
        }

        public Task DisconnectAsync(string key) => CallAsync("stickies_disconnect", new { p_key = key });

        public async Task<List<WebProject>> ProjectsAsync(string key) =>
            Read<List<WebProject>>(await CallAsync("stickies_projects", new { p_key = key }).ConfigureAwait(false));

        public async Task<WebState> LinkAsync(string key, Guid folder, string project, string name) =>
            Read<WebState>(await CallAsync("stickies_link", new { p_key = key, p_folder = folder, p_project = project, p_name = name }).ConfigureAwait(false));

        public Task UnlinkAsync(string key, Guid folder) => CallAsync("stickies_unlink", new { p_key = key, p_folder = folder });

        public async Task<WebState> StateAsync(string key, Guid folder, string version) =>
            Read<WebState>(await CallAsync("stickies_state", new { p_key = key, p_folder = folder, p_version = version }).ConfigureAwait(false));

        public async Task<WebPushResult> PushAsync(string key, Guid folder, IReadOnlyList<Issue> notes, IReadOnlyDictionary<string, string> people, IReadOnlyList<DeletedNote> deleted) =>
            Read<WebPushResult>(await CallAsync("stickies_push", new { p_key = key, p_folder = folder, p_notes = notes, p_people = people, p_deleted = deleted }).ConfigureAwait(false));

        private async Task<string> CallAsync(string function, object body)
        {
            // Notes go as they are in their files. Every property is written, so the web can tell "nobody" from "not said".
            var text = JsonConvert.SerializeObject(body, Formatting.None, MarkupJson.Settings);
            using (var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_address, function)))
            {
                request.Headers.TryAddWithoutValidation("apikey", _publicKey);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                request.Content = new StringContent(text, new UTF8Encoding(false), "application/json");
                HttpStatusCode status;
                string answer;
                try
                {
                    using (var response = await Client.Value.SendAsync(request).ConfigureAwait(false))
                    {
                        status = response.StatusCode;
                        answer = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException || ex is IOException)
                {
                    throw new WebCopyException(WebFault.Unreachable, "The web cannot be reached: " + ex.GetBaseException().Message, ex);
                }
                if ((int)status >= 200 && (int)status < 300) return answer;
                throw Explain(status, answer);
            }
        }

        private static WebCopyException Explain(HttpStatusCode status, string answer)
        {
            string code = null, message = null;
            try
            {
                var json = JObject.Parse(answer);
                code = (string)json["code"];
                message = (string)json["message"];
            }
            catch (Exception)
            {
                // Not from the service: a proxy's or a gateway's own page.
            }
            if (code == "28000") return new WebCopyException(WebFault.Refused, message);
            if (code == "STK01") return new WebCopyException(WebFault.NotLinked, message);
            var number = (int)status;
            // A limit, an outage, a timeout in the database (57014), or something in between that is not the service.
            var later = code == null || code == "57014" || number == 402 || number == 408 || number == 429 || number >= 500;
            return new WebCopyException(later ? WebFault.Unreachable : WebFault.Failed, "HTTP " + number + (message == null ? "" : ": " + message));
        }

        private static T Read<T>(string json) where T : class
        {
            try
            {
                return MarkupJson.Deserialize<T>(json) ?? throw new JsonException("empty");
            }
            catch (JsonException ex)
            {
                throw new WebCopyException(WebFault.Unreachable, "The web gave an answer that cannot be read.", ex);
            }
        }
    }
}
