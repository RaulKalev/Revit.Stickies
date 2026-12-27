using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Stickies.Core.Models;

namespace Stickies.Core.Web
{
    /// <summary>What the web copy has of a folder: a note's id and the second it was last changed (Unix time).</summary>
    public sealed class WebState
    {
        public WebProject Project { get; set; }
        public Dictionary<string, long> Notes { get; set; } = new Dictionary<string, long>();
        public Dictionary<string, long> Deleted { get; set; } = new Dictionary<string, long>();

        /// <summary>How many cards the web still has to bring up to date by itself: keep calling until it is 0.</summary>
        public int Left { get; set; }
    }

    public sealed class WebPushResult
    {
        public int Changed { get; set; }
        public int Left { get; set; }
        public List<WebFailure> Failed { get; set; } = new List<WebFailure>();
    }

    public sealed class WebFailure
    {
        public string Id { get; set; }
        public string Error { get; set; }
    }

    public sealed class WebConnection
    {
        public string Key { get; set; }
        public string Person { get; set; }
    }

    /// <summary>The web copy's functions. Every call may take seconds or fail: never call them on the UI thread.</summary>
    public interface IWebApi
    {
        Task<WebConnection> ConnectAsync(string code, string computer, string windowsUser, string version);
        Task DisconnectAsync(string key);
        Task<List<WebProject>> ProjectsAsync(string key);
        Task<WebState> LinkAsync(string key, Guid folder, string project, string name);
        Task UnlinkAsync(string key, Guid folder);
        Task<WebState> StateAsync(string key, Guid folder, string version);
        Task<WebPushResult> PushAsync(string key, Guid folder, IReadOnlyList<Issue> notes, IReadOnlyDictionary<string, string> people, IReadOnlyList<DeletedNote> deleted);
    }

    public enum WebFault
    {
        /// <summary>No network, the service is down or too busy: try again later.</summary>
        Unreachable,

        /// <summary>The code has expired, or this computer's key was taken away.</summary>
        Refused,

        /// <summary>The web knows nothing of this folder (its link was removed).</summary>
        NotLinked,

        /// <summary>The service answered, and said no.</summary>
        Failed
    }

    public sealed class WebCopyException : Exception
    {
        public WebCopyException(WebFault fault, string message, Exception inner = null) : base(message, inner) => Fault = fault;

        public WebFault Fault { get; }
    }
}
