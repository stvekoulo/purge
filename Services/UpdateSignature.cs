using System.Security.Cryptography;

namespace PurgeWin.Services;

/// The SHA-256 digest published on GitHub comes from the same place as the
/// installer, so it only proves the download was not corrupted. The local
/// release script (scripts/Sign-Update.ps1) signs "asset name + digest" with an
/// ECDSA P-256 key kept outside GitHub. The name carries version and architecture,
/// so an old signed installer cannot be replayed under a newer tag or another CPU.
public static class UpdateSignature
{
    public const string ReleasePublicKey = """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEyFAGwpSg9uRAECQvRILS5EfttlgF
        ypdrIciqxHte5ipzzvdQpsZr9Ypy8GsRarNkZK0RDZufKCcNfZBen3e1CA==
        -----END PUBLIC KEY-----
        """;

    /// A P-256 signature is 64 bytes, base64 text is 88 characters.
    public const int MaxSignatureBytes = 512;

    public static string SignaturePath(string installerPath) => installerPath + ".sig";

    /// Exactly what Sign-Update.ps1 signs: "<asset name>\n<UPPERCASE HEX SHA-256>".
    public static byte[] Message(string assetName, byte[] sha256) =>
        System.Text.Encoding.UTF8.GetBytes(assetName + "\n" + Convert.ToHexString(sha256));

    /// <param name="assetName">Installer file name as published, e.g. Purge-1.0.18-win-x64-Setup.exe.</param>
    /// <param name="sha256">Digest of the installer bytes actually on disk.</param>
    /// <param name="signatureText">Base64 signature from the release's .sig asset.</param>
    public static bool Verify(string assetName, byte[] sha256, string signatureText, string publicKeyPem = ReleasePublicKey)
    {
        if (sha256.Length != 32 || string.IsNullOrWhiteSpace(assetName) || string.IsNullOrWhiteSpace(signatureText)) return false;
        try
        {
            var signature = Convert.FromBase64String(signatureText.Trim());
            using var key = ECDsa.Create();
            key.ImportFromPem(publicKeyPem);
            return key.VerifyData(Message(assetName, sha256), signature, HashAlgorithmName.SHA256);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or CryptographicException)
        {
            return false;
        }
    }
}
