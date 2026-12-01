using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Academy.Api.SecureChannel;
using Xunit;

namespace Academy.Api.Tests;

/// <summary>
/// The interop gate of ADR 0019: the known-answer vector. Every expected value below is copied from the ADR (computed with another
/// implementation), never from the code under test, so a match proves game-api and the browser derive the same keys.
/// </summary>
public class SecureChannelCryptoTests
{
    private const string clientPublicKey = "BAIX5hfwtkQ5KCePlpmeaaI6TywVK99tbN9m5bgCgtTtGUp968uXcS0t2jyoWqh2Wlb0X8dYWZZS8ol8ZTBuV5Q";
    private const string serverPublicKey = "BNZak5d8qj0bCBhS_1ennkZfFmBXcwS66tUF3TpIWJzzUBheiVNy32Ih6joTdVfkc_3bZ1XwW9UHw8Uz_OnJEoU";
    private const string expectedSharedSecret = "zPwmH1gZPJjKStSlO7rG8O4pvE1IQ4CQRGkIYiynmvY";
    private const string expectedRequestKey = "1VcXVSOLJy_ONc_q8-fzA6WbRRn4uaEcW9KQMuRxqQs";
    private const string expectedResponseKey = "IvTpL8JM3blum5DpWhLutkGxg9E1AMuLoSg3Ygwoeio";
    private const string expectedCiphertext = "a3kIbys7DJfk7Y9O2ydr4gucYlwQ-6rqWAc2Y0XL-sXm_tDlplbeG0_VleFkvhPlY9I";
    private const string vectorIfMatch = "\"7\"";
    private const string vectorIdempotencyKey = "11111111-1111-4111-8111-111111111111";
    private const string secureSessionId = "00112233445566778899aabbccddeeff";
    private const string plaintext = "{\"type\":\"move\",\"direction\":\"east\"}";

    private static readonly byte[] salt = Enumerable.Repeat((byte)0x33, 32).ToArray();
    private static readonly byte[] iv = Enumerable.Repeat((byte)0x44, 12).ToArray();

    private static ECDiffieHellman KeyFrom(byte fill, string publicKey)
    {
        var point = Base64Url.DecodeFromChars(publicKey);
        return ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            D = Enumerable.Repeat(fill, 32).ToArray(),
            Q = new ECPoint { X = point[1..33], Y = point[33..65] },
        });
    }

    [Fact]
    public void Private_keys_of_the_vector_belong_to_the_public_keys_of_the_vector()
    {
        using var client = KeyFrom(0x11, clientPublicKey);
        using var server = KeyFrom(0x22, serverPublicKey);

        Assert.Equal(clientPublicKey, Base64Url.EncodeToString(SecureChannelCrypto.PublicKeyOf(client)));
        Assert.Equal(serverPublicKey, Base64Url.EncodeToString(SecureChannelCrypto.PublicKeyOf(server)));
    }

    [Fact]
    public void Both_sides_derive_the_vector_shared_secret_and_the_two_keys()
    {
        using var client = KeyFrom(0x11, clientPublicKey);
        using var server = KeyFrom(0x22, serverPublicKey);

        Assert.True(SecureChannelCrypto.TryDeriveSharedSecret(server, Base64Url.DecodeFromChars(clientPublicKey), out var serverSide));
        Assert.True(SecureChannelCrypto.TryDeriveSharedSecret(client, Base64Url.DecodeFromChars(serverPublicKey), out var clientSide));
        var keys = SecureChannelCrypto.DeriveKeys(serverSide, salt, secureSessionId);

        Assert.Equal(expectedSharedSecret, Base64Url.EncodeToString(serverSide));
        Assert.Equal(expectedSharedSecret, Base64Url.EncodeToString(clientSide));
        Assert.Equal(expectedRequestKey, Base64Url.EncodeToString(keys.Request));
        Assert.Equal(expectedResponseKey, Base64Url.EncodeToString(keys.Response));
    }

    [Fact]
    public void Encrypting_the_vector_plaintext_gives_the_vector_ciphertext_and_decrypts_back()
    {
        var requestKey = Base64Url.DecodeFromChars(expectedRequestKey);
        var aad = SecureChannelCrypto.RequestAad("POST", "/api/sessions/s1/actions", vectorIfMatch, vectorIdempotencyKey);

        var ciphertext = SecureChannelCrypto.Encrypt(requestKey, iv, aad, Encoding.UTF8.GetBytes(plaintext));

        Assert.Equal(expectedCiphertext, Base64Url.EncodeToString(ciphertext));
        Assert.True(SecureChannelCrypto.TryDecrypt(requestKey, iv, ciphertext, aad, out var plain));
        Assert.Equal(plaintext, Encoding.UTF8.GetString(plain));
    }

    [Fact]
    public void Decrypting_fails_for_another_route_a_flipped_bit_or_a_short_body()
    {
        var requestKey = Base64Url.DecodeFromChars(expectedRequestKey);
        var ciphertext = Base64Url.DecodeFromChars(expectedCiphertext);
        var flipped = (byte[])ciphertext.Clone();
        flipped[0] ^= 1;

        Assert.False(SecureChannelCrypto.TryDecrypt(requestKey, iv, ciphertext, SecureChannelCrypto.RequestAad("POST", "/api/sessions/s2/actions", vectorIfMatch, vectorIdempotencyKey), out _));
        Assert.False(SecureChannelCrypto.TryDecrypt(requestKey, iv, flipped, SecureChannelCrypto.RequestAad("POST", "/api/sessions/s1/actions", vectorIfMatch, vectorIdempotencyKey), out _));
        Assert.False(SecureChannelCrypto.TryDecrypt(requestKey, iv, new byte[15], SecureChannelCrypto.RequestAad("POST", "/api/sessions/s1/actions", vectorIfMatch, vectorIdempotencyKey), out _));
    }

    [Fact]
    public void A_public_key_that_is_not_on_the_curve_or_not_65_bytes_is_refused()
    {
        using var server = KeyFrom(0x22, serverPublicKey);
        var offCurve = Base64Url.DecodeFromChars(clientPublicKey);
        offCurve[64] ^= 1;

        Assert.False(SecureChannelCrypto.TryDeriveSharedSecret(server, offCurve, out _));
        Assert.False(SecureChannelCrypto.TryDeriveSharedSecret(server, new byte[64], out _));
        Assert.False(SecureChannelCrypto.TryDeriveSharedSecret(server, new byte[65], out _));
    }
}
