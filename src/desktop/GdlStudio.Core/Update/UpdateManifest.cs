using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GdlStudio.Core.Update;

/// <summary>
/// Beschreibung eines Updates (gas-update.json). Signiert mit dem Schlüssel des Herausgebers (ECDSA P-256, SHA-256):
/// nur Updates mit gültiger Signatur, passender Größe und passendem SHA-256 werden installiert.
/// </summary>
public sealed record UpdateManifest
{
    public const string FileName = "gas-update.json";
    /// <summary>Build-Stempel (UTC, yyyyMMddHHmm) – größer = neuer.</summary>
    public string Build { get; init; } = "";
    public string Version { get; init; } = "";
    /// <summary>Dateiname des Setups neben dem Manifest.</summary>
    public string File { get; init; } = "";
    public long Size { get; init; }
    public string Sha256 { get; init; } = "";
    public string Notes { get; init; } = "";
    public string Published { get; init; } = "";
    public string Signature { get; init; } = "";

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    /// <summary>Die signierten Bytes: alle Felder außer der Signatur, in fester Reihenfolge.</summary>
    public byte[] Payload() => Encoding.UTF8.GetBytes(string.Join("\n", "GAS-UPDATE-1", Build, Version, File,
        Size.ToString(CultureInfo.InvariantCulture), Sha256.ToLowerInvariant(), Notes, Published));

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static UpdateManifest? Parse(string json)
    {
        try { return JsonSerializer.Deserialize<UpdateManifest>(json, Json); }
        catch (JsonException) { return null; }
    }

    public UpdateManifest Sign(ECDsa key) => this with { Signature = Convert.ToBase64String(key.SignData(Payload(), HashAlgorithmName.SHA256)) };

    public bool Verify(byte[] publicKeySpki)
    {
        if (Signature.Length == 0 || publicKeySpki.Length == 0) return false;
        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(publicKeySpki, out _);
            return key.VerifyData(Payload(), Convert.FromBase64String(Signature), HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException) { return false; }
    }

    /// <summary>Gültiger Inhalt (Dateiname ohne Pfad, Build-Stempel, Hash-Format) – vor dem Herunterladen prüfen.</summary>
    public string? Problem()
    {
        if (Build.Length != 12 || !Build.All(char.IsAsciiDigit)) return "Ungültiger Build-Stempel";
        // nur ein reiner Dateiname: kein Pfad, kein Laufwerk, kein "..", egal auf welchem System geprüft wird
        if (File.Length == 0 || File.IndexOfAny(['/', '\\', ':']) >= 0 || File.Contains("..", StringComparison.Ordinal)
            || File.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || !File.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return "Ungültiger Dateiname";
        if (Sha256.Length != 64 || !Sha256.All(Uri.IsHexDigit)) return "Ungültige Prüfsumme";
        if (Size <= 0 || Size > 2L * 1024 * 1024 * 1024) return "Ungültige Größe";
        return null;
    }

    /// <summary>Build-Stempel einer Assembly aus "2.0.0+202612291530".</summary>
    public static string BuildOf(Assembly assembly)
    {
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        var plus = info.IndexOf('+');
        var stamp = plus >= 0 ? info[(plus + 1)..] : "";
        if (stamp.StartsWith("build", StringComparison.Ordinal)) stamp = stamp[5..];
        return stamp.Length >= 12 && stamp[..12].All(char.IsAsciiDigit) ? stamp[..12] : "";
    }

    /// <summary>Lesbares Datum aus dem Build-Stempel (lokale Zeit).</summary>
    public static string BuildText(string build) =>
        DateTime.TryParseExact(build, "yyyyMMddHHmm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)
            ? t.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.GetCultureInfo("de-DE")) : "unbekannt";
}

public sealed record UpdateCheck(UpdateManifest? Manifest, bool Available, string Message);

/// <summary>Sucht, lädt und prüft Updates aus einem Ordner (lokal, Netzwerk, OneDrive) oder über HTTPS.</summary>
public sealed class UpdateService
{
    private readonly byte[] _publicKey;
    private readonly HttpClient _http;

    public UpdateService(byte[] publicKey, HttpClient? http = null)
    {
        _publicKey = publicKey;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    }

    public bool HasKey => _publicKey.Length > 0;

    /// <summary>Öffentlicher Schlüssel aus der eingebetteten Ressource "update-key.pub" (Base64), leer wenn keiner.</summary>
    public static byte[] EmbeddedKey()
    {
        using var s = typeof(UpdateService).Assembly.GetManifestResourceStream("update-key.pub");
        if (s is null) return [];
        using var r = new StreamReader(s);
        try { return Convert.FromBase64String(r.ReadToEnd().Trim()); }
        catch (FormatException) { return []; }
    }

    public static bool IsUrl(string source) => source.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || source.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    /// <summary>Ort des Manifests: Ordner → Ordner/gas-update.json; URL/Datei so wie angegeben (ohne .json: + /gas-update.json).</summary>
    public static string ManifestLocation(string source)
    {
        source = source.Trim();
        if (IsUrl(source)) return source.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? source : source.TrimEnd('/') + "/" + UpdateManifest.FileName;
        return source.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? source : Path.Combine(source, UpdateManifest.FileName);
    }

    public static string SetupLocation(string manifestLocation, string file) =>
        IsUrl(manifestLocation) ? new Uri(new Uri(manifestLocation), Uri.EscapeDataString(file)).AbsoluteUri
                                : Path.Combine(Path.GetDirectoryName(manifestLocation) ?? "", file);

    public async Task<UpdateCheck> CheckAsync(string source, string currentBuild, CancellationToken ct = default)
    {
        if (!HasKey) return new(null, false, "In dieser Version ist kein Update-Schlüssel hinterlegt – Updates sind aus.");
        if (string.IsNullOrWhiteSpace(source)) return new(null, false, "Keine Update-Quelle eingestellt.");
        if (source.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return new(null, false, "Nur HTTPS-Adressen sind erlaubt (http ist unsicher).");
        var where = ManifestLocation(source);
        string json;
        try
        {
            json = IsUrl(where) ? await _http.GetStringAsync(where, ct) : await System.IO.File.ReadAllTextAsync(where, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException or ArgumentException or NotSupportedException)
        {
            return new(null, false, "Update-Quelle nicht erreichbar: " + ex.Message);
        }
        var m = UpdateManifest.Parse(json);
        if (m is null) return new(null, false, "Update-Beschreibung ist beschädigt.");
        if (m.Problem() is { } p) return new(null, false, "Update-Beschreibung ungültig: " + p);
        if (!m.Verify(_publicKey)) return new(null, false, "Signatur ungültig – das Update stammt nicht vom Herausgeber und wird nicht installiert.");
        var newer = string.CompareOrdinal(m.Build, currentBuild) > 0;
        return new(m, newer, newer
            ? $"Update verfügbar: Stand {UpdateManifest.BuildText(m.Build)}" + (m.Notes.Length > 0 ? " – " + m.Notes : "")
            : "GAS ist aktuell.");
    }

    /// <summary>Lädt das Setup in einen Temp-Ordner und prüft Größe und SHA-256. Liefert den Pfad oder wirft.</summary>
    public async Task<string> DownloadAsync(string source, UpdateManifest m, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var from = SetupLocation(ManifestLocation(source), m.File);
        var dir = Path.Combine(Path.GetTempPath(), "GAS-Update");
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, m.File);
        try
        {
            await using (var outFile = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                Stream input = IsUrl(from) ? await _http.GetStreamAsync(from, ct) : new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read);
                await using (input)
                {
                    var buf = new byte[1 << 16];
                    long done = 0;
                    int n;
                    while ((n = await input.ReadAsync(buf, ct)) > 0)
                    {
                        done += n;
                        if (done > m.Size) throw new InvalidDataException("Datei größer als angegeben – abgebrochen.");
                        await outFile.WriteAsync(buf.AsMemory(0, n), ct);
                        progress?.Report((double)done / m.Size);
                    }
                    if (done != m.Size) throw new InvalidDataException("Datei unvollständig heruntergeladen.");
                }
            }
            string hash;
            // Datei erst schließen, dann gegebenenfalls löschen (Windows sperrt offene Dateien).
            await using (var check = System.IO.File.OpenRead(target))
                hash = Convert.ToHexString(await SHA256.HashDataAsync(check, ct)).ToLowerInvariant();
            if (hash != m.Sha256.ToLowerInvariant())
                throw new InvalidDataException("Prüfsumme stimmt nicht – Datei verworfen.");
        }
        catch
        {
            // Unvollständige oder falsche Datei nie liegen lassen.
            try { System.IO.File.Delete(target); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
        return target;
    }
}
