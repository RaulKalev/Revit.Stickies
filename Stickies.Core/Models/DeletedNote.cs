using System;
using Newtonsoft.Json;

namespace Stickies.Core.Models
{
    /// <summary>
    /// <c>_stickies/deleted/&lt;id&gt;.json</c>: somebody deleted this note on purpose. Kept only in folders with a web copy, so
    /// that the copy can tell it from a file that is merely missing.
    /// </summary>
    public class DeletedNote
    {
        public const int CurrentSchemaVersion = 1;

        [JsonProperty(Order = -10)] public int SchemaVersion { get; set; } = CurrentSchemaVersion;
        public string Id { get; set; }
        public DateTimeOffset At { get; set; }
    }
}
