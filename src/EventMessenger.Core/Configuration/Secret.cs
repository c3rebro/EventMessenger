using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EventMessenger.Configuration
{
    /// <summary>
    /// A confidential value (bot token, password). Holds the plain text in memory only; <see cref="ToString"/> never shows it
    /// and the JSON converter stores it protected.
    /// </summary>
    public readonly struct Secret : IEquatable<Secret>
    {
        public Secret(string? value)
        {
            Value = string.IsNullOrEmpty(value) ? null : value;
        }

        public string? Value { get; }

        public bool HasValue => Value is not null;

        public static implicit operator Secret(string? value) => new(value);

        public bool Equals(Secret other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is Secret other && Equals(other);

        public override int GetHashCode() => Value is null ? 0 : StringComparer.Ordinal.GetHashCode(Value);

        public override string ToString() => HasValue ? "***" : string.Empty;
    }

    /// <summary>Encrypts/decrypts secrets for storage.</summary>
    public interface ISecretProtector
    {
        string Protect(string plainText);

        /// <exception cref="CryptographicException">the text was not protected for this user/machine or is damaged</exception>
        string Unprotect(string protectedText);
    }

    /// <summary>Windows DPAPI, bound to the current user: the file only opens for the account that wrote it.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public sealed class DpapiSecretProtector : ISecretProtector
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("EventMessenger.Config.v1");

        public string Protect(string plainText)
        {
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(plainText), Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(bytes);
        }

        public string Unprotect(string protectedText)
        {
            try
            {
                var bytes = ProtectedData.Unprotect(Convert.FromBase64String(protectedText), Entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(bytes);
            }
            catch (FormatException ex)
            {
                throw new CryptographicException("The stored secret is not valid base64.", ex);
            }
        }
    }

    /// <summary>Stores secrets as <c>"enc:v1:&lt;protected&gt;"</c>. Plain text written by hand is accepted and protected on the next save.</summary>
    internal sealed class SecretJsonConverter : JsonConverter<Secret>
    {
        private const string Prefix = "enc:v1:";

        private readonly ISecretProtector protector;
        private readonly List<string> warnings;

        public SecretJsonConverter(ISecretProtector protector, List<string> warnings)
        {
            this.protector = protector;
            this.warnings = warnings;
        }

        public override Secret Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var text = reader.TokenType == JsonTokenType.Null ? null : reader.GetString();

            if (string.IsNullOrEmpty(text))
                return default;

            if (!text.StartsWith(Prefix, StringComparison.Ordinal))
                return new Secret(text);

            try
            {
                return new Secret(protector.Unprotect(text.Substring(Prefix.Length)));
            }
            catch (CryptographicException)
            {
                warnings.Add("A stored secret (token or password) could not be decrypted. It was probably saved by another Windows user or on another PC; please enter it again.");
                return default;
            }
        }

        public override void Write(Utf8JsonWriter writer, Secret value, JsonSerializerOptions options)
        {
            if (!value.HasValue)
                writer.WriteStringValue(string.Empty);
            else
                writer.WriteStringValue(Prefix + protector.Protect(value.Value!));
        }
    }
}
