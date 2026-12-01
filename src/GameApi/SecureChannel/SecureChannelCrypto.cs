using System.Security.Cryptography;
using System.Text;

namespace Academy.Api.SecureChannel;

/// <summary>The two AES keys of one secure session: one for requests (browser to server) and one for responses.</summary>
public sealed record SecureKeys(byte[] Request, byte[] Response);

/// <summary>
/// The pure crypto of the secure channel (ADR 0019): key agreement, key derivation and AES-256-GCM. No I/O and no clock; the random
/// bytes (salt, iv) come in as arguments, so a test can use the known-answer vector. Only cross-platform .NET crypto is used.
/// </summary>
public static class SecureChannelCrypto
{
    public const int KeyBytes = 32;
    public const int IvBytes = 12;
    public const int TagBytes = 16;
    public const int SaltBytes = 32;
    public const int PublicKeyBytes = 65;

    private const byte uncompressedPointMarker = 0x04;
    private const int coordinateBytes = 32;
    private const string infoPrefix = "golden-fleece-quest/secure-channel/v1|";

    /// <summary>The additional data of a RESPONSE body: it ties the ciphertext to one method and path, so it cannot be replayed elsewhere.</summary>
    public static byte[] Aad(string method, string path) => Encoding.UTF8.GetBytes("GFQ1\n" + method.ToUpperInvariant() + "\n" + path);

    /// <summary>
    /// The additional data of a REQUEST body (ADR 0019 amendment 2): the response data plus the exact If-Match and Idempotency-Key values
    /// (an absent header is an empty field), so changing either header, or replaying the body under a new key, breaks decryption.
    /// </summary>
    public static byte[] RequestAad(string method, string path, string ifMatch, string idempotencyKey)
        => Encoding.UTF8.GetBytes("GFQ1\n" + method.ToUpperInvariant() + "\n" + path + "\n" + ifMatch + "\n" + idempotencyKey);

    /// <summary>The public key as 65 bytes: 0x04, X, Y.</summary>
    public static byte[] PublicKeyOf(ECDiffieHellman key)
    {
        var point = key.ExportParameters(false).Q;
        var bytes = new byte[PublicKeyBytes];
        bytes[0] = uncompressedPointMarker;
        point.X!.CopyTo(bytes, 1);
        point.Y!.CopyTo(bytes, 1 + coordinateBytes);
        return bytes;
    }

    /// <summary>The shared secret (the raw X coordinate, 32 bytes). False when the other key is not a valid P-256 point.</summary>
    public static bool TryDeriveSharedSecret(ECDiffieHellman own, byte[] otherPublicKey, out byte[] secret)
    {
        secret = [];
        if (otherPublicKey.Length != PublicKeyBytes || otherPublicKey[0] != uncompressedPointMarker)
        {
            return false;
        }

        try
        {
            using var other = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = otherPublicKey[1..(1 + coordinateBytes)], Y = otherPublicKey[(1 + coordinateBytes)..] },
            });
            secret = own.DeriveRawSecretAgreement(other.PublicKey);
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            return false; // the point is not on the curve (the macOS backend may throw ArgumentException instead)
        }
    }

    /// <summary>HKDF-SHA256 of the shared secret with the server's salt; the info text names the direction.</summary>
    public static SecureKeys DeriveKeys(byte[] sharedSecret, byte[] salt, string secureSessionId)
    {
        return new SecureKeys(Derive(sharedSecret, salt, secureSessionId, "req"), Derive(sharedSecret, salt, secureSessionId, "res"));
    }

    /// <summary>AES-256-GCM: returns the ciphertext followed by the 16-byte tag.</summary>
    public static byte[] Encrypt(byte[] key, byte[] iv, byte[] aad, byte[] plain)
    {
        var output = new byte[plain.Length + TagBytes];
        using var aes = new AesGcm(key, TagBytes);
        aes.Encrypt(iv, plain, output.AsSpan(0, plain.Length), output.AsSpan(plain.Length, TagBytes), aad);
        return output;
    }

    /// <summary>Decrypts ciphertext-then-tag. False for any failure (short body, wrong key, wrong route, tampering), one answer for all.</summary>
    public static bool TryDecrypt(byte[] key, byte[] iv, byte[] ciphertextWithTag, byte[] aad, out byte[] plain)
    {
        plain = [];
        if (iv.Length != IvBytes || ciphertextWithTag.Length < TagBytes)
        {
            return false;
        }

        var length = ciphertextWithTag.Length - TagBytes;
        var output = new byte[length];
        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(iv, ciphertextWithTag.AsSpan(0, length), ciphertextWithTag.AsSpan(length, TagBytes), output, aad);
        }
        catch (CryptographicException)
        {
            return false;
        }

        plain = output;
        return true;
    }

    private static byte[] Derive(byte[] sharedSecret, byte[] salt, string secureSessionId, string direction)
    {
        var info = Encoding.UTF8.GetBytes(infoPrefix + secureSessionId + "|" + direction);
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, sharedSecret, KeyBytes, salt, info);
    }
}
