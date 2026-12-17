using System.Diagnostics;
using System.Security.Cryptography;

namespace PurgeWin.Services;

public sealed class UpdateDownloader(HttpClient http, string folder, string publicKeyPem = UpdateSignature.ReleasePublicKey)
{
    /// True only when the file matches the published size and digest AND the
    /// signature stored beside it verifies against the release public key.
    public async Task<bool> IsVerifiedAsync(string path, UpdateAsset asset, CancellationToken token)
    {
        var signaturePath = UpdateSignature.SignaturePath(path);
        if (!File.Exists(path) || new FileInfo(path).Length != asset.Size || !File.Exists(signaturePath)
            || new FileInfo(signaturePath).Length > UpdateSignature.MaxSignatureBytes) return false;
        return await IsAuthenticAsync(path, asset, await File.ReadAllTextAsync(signaturePath, token), token);
    }

    private async Task<bool> IsAuthenticAsync(string path, UpdateAsset asset, string signature, CancellationToken token)
    {
        byte[] digest;
        await using (var file = File.OpenRead(path)) digest = await SHA256.HashDataAsync(file, token);
        return Convert.ToHexString(digest).Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase)
            && UpdateSignature.Verify(asset.Name, digest, signature, publicKeyPem);
    }

    public string GetPath(UpdateAsset asset) => Path.Combine(folder, Path.GetFileName(asset.Name));

    public async Task<string> DownloadAsync(UpdateAsset asset, Action<long> progress,
        Action verifying, CancellationToken token)
    {
        if (!UpdateRelease.IsTrustedUrl(asset.Url) || !UpdateRelease.IsTrustedUrl(asset.SignatureUrl)
            || asset.SignatureUrl != asset.Url + ".sig" || Path.GetFileName(asset.Name) != asset.Name)
            throw new UpdateException(UpdateError.Integrity);
        Directory.CreateDirectory(folder);
        var path = GetPath(asset);
        if (await IsVerifiedAsync(path, asset, token)) return path;
        var signature = await DownloadSignatureAsync(asset, token);
        var partial = path + ".partial-" + Guid.NewGuid().ToString("N");
        try
        {
            using var response = await http.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is { } length && length != asset.Size)
                throw new UpdateException(UpdateError.Integrity);
            await using (var input = await response.Content.ReadAsStreamAsync(token))
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 81920, FileOptions.Asynchronous))
            {
                byte[] buffer = new byte[81920];
                long total = 0;
                var timer = Stopwatch.StartNew();
                int read;
                while ((read = await input.ReadAsync(buffer, token)) != 0)
                {
                    total += read;
                    if (total > asset.Size) throw new UpdateException(UpdateError.Integrity);
                    await output.WriteAsync(buffer.AsMemory(0, read), token);
                    if (timer.ElapsedMilliseconds >= 100) { progress(total); timer.Restart(); }
                }
                progress(total);
                if (total != asset.Size) throw new UpdateException(UpdateError.Integrity);
            }
            verifying();
            if (!await IsAuthenticAsync(partial, asset, signature, token)) throw new UpdateException(UpdateError.Integrity);
            await File.WriteAllTextAsync(UpdateSignature.SignaturePath(path), signature, token);
            File.Move(partial, path, overwrite: true);
            return path;
        }
        finally
        {
            if (File.Exists(partial)) File.Delete(partial);
        }
    }

    private async Task<string> DownloadSignatureAsync(UpdateAsset asset, CancellationToken token)
    {
        using var response = await http.GetAsync(asset.SignatureUrl, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(token);
        var buffer = new byte[UpdateSignature.MaxSignatureBytes + 1];
        int total = 0, read;
        while (total < buffer.Length && (read = await input.ReadAsync(buffer.AsMemory(total), token)) != 0) total += read;
        if (total == 0 || total > UpdateSignature.MaxSignatureBytes) throw new UpdateException(UpdateError.Integrity);
        return System.Text.Encoding.ASCII.GetString(buffer, 0, total).Trim();
    }
}
