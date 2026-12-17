using System.Security.Cryptography;
using PurgeWin.Services;

internal static class SignatureTests
{
    public static async Task Run(Action<string, bool> check)
    {
        var digest = SHA256.HashData([1, 2, 3]);
        const string name = "Purge-1.0.18-win-x64-Setup.exe";
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pem = key.ExportSubjectPublicKeyInfoPem();
        var signed = Convert.ToBase64String(key.SignData(UpdateSignature.Message(name, digest), HashAlgorithmName.SHA256));
        check("Embedded release key parses and rejects a foreign signature", !UpdateSignature.Verify(name, digest, signed));
        check("Garbage signature text is rejected", !UpdateSignature.Verify(name, digest, "not base64!"));
        check("Signature verifies for its own asset name", UpdateSignature.Verify(name, digest, signed, pem));
        check("Old signed installer cannot be replayed under a newer version",
            !UpdateSignature.Verify("Purge-1.0.99-win-x64-Setup.exe", digest, signed, pem));
        check("Signed x86 installer cannot be served as arm64",
            !UpdateSignature.Verify("Purge-1.0.18-win-arm64-Setup.exe", digest, signed, pem));

        var missing = new UpdateScenarios { MissingSignature = true };
        try
        {
            UpdateRelease.Parse(missing.Release(), "1.0.3", "x64");
            check("Release without signature asset is refused", false);
        }
        catch (UpdateException e) { check("Release without signature asset is refused", e.Error == UpdateError.Integrity); }

        var forged = new UpdateScenarios { ForgedSignature = true };
        try
        {
            var updater = forged.Create();
            await updater.CheckAsync();
            await updater.DownloadAsync();
            check("Installer signed by another key never becomes ready",
                updater.State.Error == UpdateError.Integrity && updater.State.Stage != UpdateStage.Ready);
            check("Rejected signed download leaves no installer behind",
                !Directory.EnumerateFiles(forged.Folder, "*Setup.exe*").Any());
        }
        finally { forged.Cleanup(); }

        var swapped = new UpdateScenarios();
        try
        {
            var updater = swapped.Create();
            await updater.CheckAsync();
            await updater.DownloadAsync();
            var path = updater.State.InstallerPath!;
            check("Signed download is stored beside its signature", File.Exists(UpdateSignature.SignaturePath(path)));
            File.WriteAllText(UpdateSignature.SignaturePath(path), Convert.ToBase64String(new byte[64]));
            check("Replaced signature blocks the install handoff",
                !await updater.RestartToInstallAsync(@"C:\Purge Test", 123) && swapped.Launches == 0);
        }
        finally { swapped.Cleanup(); }
    }
}
