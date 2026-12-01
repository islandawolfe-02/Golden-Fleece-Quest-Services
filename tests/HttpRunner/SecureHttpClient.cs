using System.Buffers.Text;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

// >>> P5 owned: ADR 0019, the runner talks to game-api like the browser does: a handshake once, then every body of the five required
// routes is encrypted and every encrypted answer is decrypted, so the checks in Program.cs still read plain JSON. This file does
// not use game-api's code: it is a second, independent implementation of the wire contract.

/// <summary>Builds the runner's HTTP client with the secure channel in front of it.</summary>
public static class SecureHttpClient
{
    public static HttpClient Create()
    {
        var plain = FixtureSupport.CreateClient();
        return new HttpClient(new SecureHandler(new HttpClientHandler())) { BaseAddress = plain.BaseAddress, Timeout = plain.Timeout };
    }

    private sealed class SecureHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private const string mediaType = "application/vnd.gfq.secure+json";
        private const string sessionHeader = "X-Secure-Session";

        private static readonly Regex requiredPost = new(@"^/api/(sessions|sessions/[^/]+/actions|sessions/[^/]+/hint)/?$", RegexOptions.IgnoreCase);
        private static readonly Regex requiredGet = new(@"^/api/(sessions|boards)/[^/]+/?$", RegexOptions.IgnoreCase);

        private string? secureSessionId;
        private byte[] requestKey = [];
        private byte[] responseKey = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var required = request.Method == HttpMethod.Post ? requiredPost.IsMatch(path) : request.Method == HttpMethod.Get && requiredGet.IsMatch(path);
            if (!required)
            {
                return await base.SendAsync(request, cancellationToken);
            }

            if (secureSessionId is null)
            {
                await HandshakeAsync(request.RequestUri, cancellationToken);
            }

            if (request.Method == HttpMethod.Post)
            {
                var plain = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
                var iv = RandomNumberGenerator.GetBytes(12);
                var ct = Seal(requestKey, iv, RequestAad(request, path), plain.Length == 0 ? Encoding.UTF8.GetBytes("{}") : plain);
                var envelope = new JsonObject { ["v"] = 1, ["iv"] = Base64Url.EncodeToString(iv), ["ct"] = Base64Url.EncodeToString(ct) };
                request.Content = new StringContent(envelope.ToJsonString(), Encoding.UTF8, mediaType);
            }

            request.Headers.Add(sessionHeader, secureSessionId);
            var response = await base.SendAsync(request, cancellationToken);
            if (response.Content.Headers.ContentType?.MediaType != mediaType)
            {
                return response;
            }

            var answer = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))!;
            var plainAnswer = Open(responseKey, Base64Url.DecodeFromChars(answer["iv"]!.GetValue<string>()), Base64Url.DecodeFromChars(answer["ct"]!.GetValue<string>()), Aad(request.Method.Method, path));
            response.Content = new ByteArrayContent(plainAnswer);
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            return response;
        }

        private async Task HandshakeAsync(Uri requestUri, CancellationToken cancellationToken)
        {
            using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            var point = key.ExportParameters(false).Q;
            var publicKey = new byte[65];
            publicKey[0] = 0x04;
            point.X!.CopyTo(publicKey, 1);
            point.Y!.CopyTo(publicKey, 33);
            var body = new JsonObject { ["v"] = 1, ["clientPublicKey"] = Base64Url.EncodeToString(publicKey) };
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(requestUri, "/api/secure/handshake")) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
            using var response = await base.SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            var reply = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken))!;

            var serverKey = Base64Url.DecodeFromChars(reply["serverPublicKey"]!.GetValue<string>());
            using var server = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = serverKey[1..33], Y = serverKey[33..65] },
            });
            var secret = key.DeriveRawSecretAgreement(server.PublicKey);
            var id = reply["secureSessionId"]!.GetValue<string>();
            var salt = Base64Url.DecodeFromChars(reply["salt"]!.GetValue<string>());
            requestKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, salt, Encoding.UTF8.GetBytes("golden-fleece-quest/secure-channel/v1|" + id + "|req"));
            responseKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, salt, Encoding.UTF8.GetBytes("golden-fleece-quest/secure-channel/v1|" + id + "|res"));
            secureSessionId = id;
        }

        private static byte[] Aad(string method, string path) => Encoding.UTF8.GetBytes("GFQ1\n" + method + "\n" + path);

        // The request also binds the exact If-Match and Idempotency-Key values (absent = empty), ADR 0019 amendment 2.
        private static byte[] RequestAad(HttpRequestMessage request, string path)
        {
            string Header(string name) => request.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : "";
            return Encoding.UTF8.GetBytes("GFQ1\n" + request.Method.Method + "\n" + path + "\n" + Header("If-Match") + "\n" + Header("Idempotency-Key"));
        }

        private static byte[] Seal(byte[] key, byte[] iv, byte[] aad, byte[] plain)
        {
            var output = new byte[plain.Length + 16];
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(iv, plain, output.AsSpan(0, plain.Length), output.AsSpan(plain.Length), aad);
            return output;
        }

        private static byte[] Open(byte[] key, byte[] iv, byte[] ciphertextWithTag, byte[] aad)
        {
            var length = ciphertextWithTag.Length - 16;
            var plain = new byte[length];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(iv, ciphertextWithTag.AsSpan(0, length), ciphertextWithTag.AsSpan(length), plain, aad);
            return plain;
        }
    }
}
// <<< P5 owned
