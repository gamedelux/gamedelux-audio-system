using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using GdlStudio.Core.Update;

// gas-release keygen --pub <Datei>
//   Legt beim ersten Mal den Signierschlüssel im Windows-Schlüsselspeicher des Benutzers an (nicht exportierbar:
//   er verlässt diesen PC nie) und schreibt den öffentlichen Schlüssel für die App nach <Datei>.
// gas-release publish --setup <Setup.exe> --app <GdlAudioStudio.exe> --target <Ordner> [--notes <Text>]
//   Signiert und legt Setup + gas-update.json in <Ordner> (zuerst das Setup, dann das Manifest).

const string KeyName = "GameDeLux Audio System Update Signing";

string? Arg(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }

ECDsaCng OpenOrCreateKey(out bool created)
{
    created = false;
    CngKey key;
    if (CngKey.Exists(KeyName)) key = CngKey.Open(KeyName);
    else
    {
        key = CngKey.Create(CngAlgorithm.ECDsaP256, KeyName, new CngKeyCreationParameters
        {
            ExportPolicy = CngExportPolicies.None,
            KeyCreationOptions = CngKeyCreationOptions.None,
            Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider,
        });
        created = true;
    }
    return new ECDsaCng(key);
}

try
{
    switch (args.FirstOrDefault())
    {
        case "keygen":
        {
            var pub = Arg("--pub") ?? throw new ArgumentException("--pub fehlt");
            using var key = OpenOrCreateKey(out var created);
            var text = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
            var old = File.Exists(pub) ? File.ReadAllText(pub).Trim() : "";
            if (old != text) File.WriteAllText(pub, text + Environment.NewLine);
            Console.WriteLine(created ? "Neuer Update-Schlüssel angelegt (bleibt auf diesem PC)." : "Update-Schlüssel vorhanden.");
            Console.WriteLine("Öffentlicher Schlüssel: " + pub);
            return 0;
        }
        case "publish":
        {
            var setup = Arg("--setup") ?? throw new ArgumentException("--setup fehlt");
            var app = Arg("--app") ?? throw new ArgumentException("--app fehlt");
            var target = Arg("--target") ?? throw new ArgumentException("--target fehlt");
            var notes = Arg("--notes") ?? "";
            if (!CngKey.Exists(KeyName)) throw new InvalidOperationException("Kein Update-Schlüssel – zuerst: gas-release keygen");
            var info = FileVersionInfo.GetVersionInfo(app);
            var product = info.ProductVersion ?? "";
            var build = product.Contains('+') ? product[(product.IndexOf('+') + 1)..] : "";
            if (build.Length < 12) throw new InvalidOperationException("Build-Stempel fehlt in " + app + " (" + product + ")");
            build = build[..12];
            var fi = new FileInfo(setup);
            string sha;
            using (var s = fi.OpenRead()) sha = Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
            using var key = OpenOrCreateKey(out _);
            var m = new UpdateManifest
            {
                Build = build,
                Version = product.Split('+')[0],
                File = fi.Name,
                Size = fi.Length,
                Sha256 = sha,
                Notes = notes,
                Published = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            }.Sign(key);
            if (m.Problem() is { } p) throw new InvalidOperationException(p);
            if (!m.Verify(key.ExportSubjectPublicKeyInfo())) throw new CryptographicException("Signatur lässt sich nicht prüfen");
            Directory.CreateDirectory(target);
            // erst das Setup (unter Zwischennamen), dann das Manifest: wer gerade sucht, sieht nie ein halbes Update
            var dest = Path.Combine(target, fi.Name);
            File.Copy(setup, dest + ".part", true);
            File.Move(dest + ".part", dest, true);
            var mf = Path.Combine(target, UpdateManifest.FileName);
            File.WriteAllText(mf + ".part", m.ToJson());
            File.Move(mf + ".part", mf, true);
            Console.WriteLine($"Veröffentlicht: Stand {build} ({fi.Length / 1048576.0:0.0} MB) → {target}");
            Console.WriteLine("PUBLISH_OK");
            return 0;
        }
        default:
            Console.WriteLine("gas-release keygen --pub <Datei> | publish --setup <exe> --app <exe> --target <Ordner> [--notes <Text>]");
            return 2;
    }
}
catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or CryptographicException or UnauthorizedAccessException)
{
    Console.Error.WriteLine("FEHLER: " + ex.Message);
    return 1;
}
