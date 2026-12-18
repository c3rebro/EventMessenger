using System.Security.Cryptography;
using System.Text;

namespace EventMessenger.Legacy
{
    /// <summary>
    /// Reads the SMTP passwords that the original application stored in database.xml: AES-256-CBC + HMAC-SHA256 with PBKDF2(SHA-1,
    /// 10000 iterations) keys, derived from a passphrase that was hard-coded in the original program. Decrypt only: new data is
    /// protected with DPAPI (<see cref="Configuration.DpapiSecretProtector"/>).
    /// </summary>
    internal static class LegacyPasswordCrypto
    {
        /// <summary>The passphrase that was compiled into the original program (not a secret any more; it only lets us read old files).</summary>
        public const string LegacyPassphrase = "1q2w3e4r5t6z7u";

        private const int KeyBytes = 32;
        private const int SaltBytes = 8;
        private const int IvBytes = 16;
        private const int TagBytes = 32;
        private const int Iterations = 10000;

        /// <returns>the plain text, or null when the value is damaged or was encrypted with another passphrase</returns>
        public static string? Decrypt(string base64, string password = LegacyPassphrase)
        {
            byte[] message;

            try
            {
                message = Convert.FromBase64String(base64.Trim());
            }
            catch (FormatException)
            {
                return null;
            }

            var plain = DecryptBytes(message, password);
            return plain is null ? null : Encoding.UTF8.GetString(plain);
        }

        private static byte[]? DecryptBytes(byte[] message, string password)
        {
            // layout: cryptSalt(8) | authSalt(8) | iv(16) | cipher | hmac(32)
            if (message.Length < 2 * SaltBytes + IvBytes + TagBytes)
                return null;

            var cryptSalt = message.AsSpan(0, SaltBytes).ToArray();
            var authSalt = message.AsSpan(SaltBytes, SaltBytes).ToArray();

            var cryptKey = Rfc2898DeriveBytes.Pbkdf2(password, cryptSalt, Iterations, HashAlgorithmName.SHA1, KeyBytes);
            var authKey = Rfc2898DeriveBytes.Pbkdf2(password, authSalt, Iterations, HashAlgorithmName.SHA1, KeyBytes);

            var tag = message.AsSpan(message.Length - TagBytes);
            var expected = HMACSHA256.HashData(authKey, message.AsSpan(0, message.Length - TagBytes));

            if (!CryptographicOperations.FixedTimeEquals(tag, expected))
                return null;

            var payload = 2 * SaltBytes;
            var iv = message.AsSpan(payload, IvBytes).ToArray();
            var cipher = message.AsSpan(payload + IvBytes, message.Length - payload - IvBytes - TagBytes);

            using (var aes = Aes.Create())
            {
                aes.KeySize = KeyBytes * 8;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                aes.Key = cryptKey;

                try
                {
                    return aes.DecryptCbc(cipher, iv, PaddingMode.PKCS7);
                }
                catch (CryptographicException)
                {
                    return null;
                }
            }
        }
    }
}
