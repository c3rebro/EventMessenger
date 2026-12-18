using System.Text.Json;
using System.Text.Json.Serialization;

namespace EventMessenger.Configuration
{
    /// <summary>The configuration could not be read. The file itself is left untouched.</summary>
    public sealed class ConfigLoadException : Exception
    {
        public ConfigLoadException(string message, Exception? inner = null) : base(message, inner)
        {
        }
    }

    public sealed record ConfigLoadResult(AppConfig Config, IReadOnlyList<string> Warnings, bool FileExisted);

    /// <summary>
    /// Reads and writes <c>config.json</c>. Writing is atomic (temp file + replace) and keeps the previous version as
    /// <c>.bak</c>; a damaged or newer file is reported, never overwritten or deleted.
    /// </summary>
    public sealed class ConfigStore
    {
        public const int CurrentSchemaVersion = 1;

        private readonly ISecretProtector protector;

        public ConfigStore(string filePath, ISecretProtector protector)
        {
            FilePath = filePath;
            this.protector = protector;
        }

        public string FilePath { get; }

        private JsonSerializerOptions CreateOptions(List<string> warnings)
        {
            return new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                Converters =
                {
                    new JsonStringEnumConverter(JsonNamingPolicy.CamelCase),
                    new SecretJsonConverter(protector, warnings)
                }
            };
        }

        /// <summary>A missing file yields an empty default configuration.</summary>
        /// <exception cref="ConfigLoadException">the file is damaged or was written by a newer version</exception>
        public ConfigLoadResult Load()
        {
            if (!File.Exists(FilePath))
                return new ConfigLoadResult(new AppConfig(), Array.Empty<string>(), false);

            var warnings = new List<string>();

            try
            {
                var bytes = File.ReadAllBytes(FilePath);

                using (var document = JsonDocument.Parse(bytes))
                {
                    if (document.RootElement.ValueKind == JsonValueKind.Object
                        && document.RootElement.TryGetProperty("schemaVersion", out var version)
                        && version.ValueKind == JsonValueKind.Number
                        && version.GetInt32() > CurrentSchemaVersion)
                    {
                        throw new ConfigLoadException(string.Format(
                            "{0} was written by a newer version of EventMessenger (schema {1}, this version understands {2}).",
                            FilePath, version.GetInt32(), CurrentSchemaVersion));
                    }
                }

                var config = JsonSerializer.Deserialize<AppConfig>(bytes, CreateOptions(warnings));

                if (config is null)
                    throw new ConfigLoadException(FilePath + " is empty.");

                return new ConfigLoadResult(config, warnings, true);
            }
            catch (JsonException ex)
            {
                throw new ConfigLoadException(string.Format("{0} is damaged and could not be read: {1}", FilePath, ex.Message), ex);
            }
            catch (IOException ex)
            {
                throw new ConfigLoadException(string.Format("{0} could not be read: {1}", FilePath, ex.Message), ex);
            }
        }

        public void Save(AppConfig config)
        {
            config.SchemaVersion = CurrentSchemaVersion;

            var directory = Path.GetDirectoryName(Path.GetFullPath(FilePath));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var temp = FilePath + ".tmp";
            var backup = FilePath + ".bak";

            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(config, CreateOptions(new List<string>())));

            if (File.Exists(FilePath))
                File.Replace(temp, FilePath, backup);
            else
                File.Move(temp, FilePath);
        }
    }
}
