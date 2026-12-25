using System;
using System.Security.Cryptography;
using System.Text;

namespace PocketXR.Core;

/// <summary>
/// PC helper protocol v2 (pocket-xr's pc-helper/PROTOCOL-V2.md, Dec 2026): after pairing, a token never crosses the
/// network. The asking side says {"op":"hello","v":2}, the helper answers with a nonce, and the request goes as
/// {"v":2,"id":TokenId(token),"body":request JSON string,"auth":Sign(token, nonce, body)}. The same hashes as the phone's
/// PcVrHelper and the Windows, Linux and Deck helpers.
/// </summary>
public static class HelperProtocolV2
{
    public static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();

    /// <summary>Which phone or PC: the SHA-256 of its token, which says nothing of the token itself.</summary>
    public static string TokenId(string token) => Hex(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>HMAC-SHA256 keyed by the token over the nonce, a newline and the request as sent.</summary>
    public static string Sign(string token, string nonce, string body) =>
        Hex(HMACSHA256.HashData(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(nonce + "\n" + body)));

    public static string Nonce() => Hex(RandomNumberGenerator.GetBytes(16));

    /// <summary>Constant time, so a wrong guess says nothing of how close it was.</summary>
    public static bool Same(string? a, string? b) =>
        a != null && b != null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(a.ToLowerInvariant()), Encoding.ASCII.GetBytes(b.ToLowerInvariant()));
}
