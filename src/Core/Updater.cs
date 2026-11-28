using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace IvaroVolt.Core;

/// <summary>
/// Actualización desde la propia app, usando las versiones publicadas en GitHub. Solo se conecta cuando el usuario
/// lo pide (o si activó el aviso automático). No envía ningún dato: es una consulta pública a la API de GitHub.
///
/// 1. Lee la última versión (api.github.com/repos/…/releases/latest) y compara con la versión instalada.
/// 2. Descarga «IvaroVolt.exe» y comprueba su SHA-256 con el que publica GitHub para ese archivo.
/// 3. Renombra el .exe en uso a «.old» (Windows lo permite aunque esté abierto), pone el nuevo en su lugar,
///    lo abre con «--updated» y cierra la versión antigua. La nueva borra el «.old» al arrancar.
/// </summary>
public static class Updater
{
    const string Repo = "fernandorc021-web/IvaroVolt";
    const string AssetName = "IvaroVolt.exe";

    public sealed record Release(Version Version, string Tag, string Notes, string DownloadUrl, long Size, string? Sha256, string PageUrl);

    public static Version CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);

    static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("IvaroVolt-Updater", CurrentVersion.ToString()));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    /// <summary>La última versión publicada, o null si no hay ninguna más nueva que la instalada.</summary>
    public static async Task<Release?> CheckAsync(CancellationToken ct = default)
    {
        using var client = CreateClient();
        using var response = await client.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest", ct);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var version)) return null;
        version = new Version(version.Major, version.Minor, Math.Max(0, version.Build));
        Log.Info($"Actualizaciones: instalada {CurrentVersion}, publicada {version}");
        if (version <= CurrentVersion) return null;

        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (!string.Equals(asset.GetProperty("name").GetString(), AssetName, StringComparison.OrdinalIgnoreCase)) continue;
            string? sha = asset.TryGetProperty("digest", out var d) && d.GetString() is string digest
                          && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                ? digest[7..].ToLowerInvariant()
                : null;
            return new Release(version, tag,
                root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "",
                asset.GetProperty("browser_download_url").GetString() ?? "",
                asset.GetProperty("size").GetInt64(),
                sha,
                root.GetProperty("html_url").GetString() ?? $"https://github.com/{Repo}/releases/latest");
        }
        return null;
    }

    /// <summary>Descarga, verifica y deja la versión nueva en el lugar del .exe actual. Devuelve la ruta del .exe.</summary>
    public static async Task<string> DownloadAndReplaceAsync(Release release, IProgress<int>? progress, CancellationToken ct = default)
    {
        string current = Environment.ProcessPath ?? throw new InvalidOperationException("No se encuentra el .exe en uso.");
        string folder = Path.Combine(Log.DataDir, "update");
        Directory.CreateDirectory(folder);
        string download = Path.Combine(folder, $"IvaroVolt-{release.Version}.exe");

        using (var client = CreateClient())
        using (var response = await client.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            await using var input = await response.Content.ReadAsStreamAsync(ct);
            await using var output = File.Create(download);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, ct)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                total += read;
                if (release.Size > 0) progress?.Report((int)(total * 100 / release.Size));
            }
        }

        // Integridad: tamaño y SHA-256 publicados por GitHub para este archivo.
        var info = new FileInfo(download);
        if (release.Size > 0 && info.Length != release.Size)
            throw new InvalidDataException("La descarga está incompleta. Inténtalo de nuevo.");
        if (release.Sha256 is string expected)
        {
            await using var stream = File.OpenRead(download);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)).ToLowerInvariant();
            if (actual != expected) throw new InvalidDataException("La descarga no coincide con la publicada (SHA-256). No se instaló.");
        }

        string old = current + ".old";
        if (File.Exists(old)) File.Delete(old);
        File.Move(current, old);              // el .exe en uso se puede renombrar
        try
        {
            File.Move(download, current);
        }
        catch
        {
            File.Move(old, current);          // si algo falla, se deja todo como estaba
            throw;
        }
        Log.Info($"Actualizado a {release.Version}; se reinicia");
        return current;
    }

    /// <summary>Abre la versión nueva; la actual debe cerrarse justo después.</summary>
    public static void Restart(string exe) =>
        Process.Start(new ProcessStartInfo(exe, "--updated") { UseShellExecute = false });

    /// <summary>Al arrancar tras una actualización: borra la versión anterior.</summary>
    public static void CleanUpOldVersion()
    {
        try
        {
            if (Environment.ProcessPath is string exe && File.Exists(exe + ".old"))
            {
                File.Delete(exe + ".old");
                Log.Info("Versión anterior eliminada tras la actualización");
            }
        }
        catch (Exception e)
        {
            Log.Debug($"No se pudo borrar la versión anterior todavía: {e.Message}");
        }
    }
}
