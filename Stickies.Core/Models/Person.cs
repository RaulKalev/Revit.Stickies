using Newtonsoft.Json;

namespace Stickies.Core.Models
{
    /// <summary>Someone who works on the project (<c>people/&lt;user&gt;.json</c>), so that notes can show real names.</summary>
    public class Person
    {
        public const int CurrentSchemaVersion = 1;

        [JsonProperty(Order = -10)] public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        /// <summary>The Windows user name: what notes and comments refer to people by.</summary>
        public string User { get; set; }

        /// <summary>The person's name as Windows shows it, or null when Windows does not know it.</summary>
        public string Name { get; set; }
    }
}
