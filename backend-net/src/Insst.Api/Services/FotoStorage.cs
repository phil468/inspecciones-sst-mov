using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Insst.Api.Services;

/// <summary>
/// Guarda las fotos de los hallazgos en una carpeta privada (no servida como estática),
/// con las mismas reglas que ImageHelper de Laravel: solo JPEG, PNG o WebP de hasta 10 MB,
/// comprobando el contenido real del archivo y no la extensión que dice el cliente.
/// </summary>
public partial class FotoStorage(IConfiguration config, IWebHostEnvironment env, ILogger<FotoStorage> log)
{
    private const int MaxBytes = 10 * 1024 * 1024;
    private const string Letras = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    [GeneratedRegex(@"^[A-Za-z0-9_-]+(?:/[A-Za-z0-9_.-]+)*\.(?:jpe?g|png|webp)$", RegexOptions.IgnoreCase)]
    private static partial Regex RutaSegura();

    [GeneratedRegex(@"\.(jpg|jpeg|png|gif|webp)$", RegexOptions.IgnoreCase)]
    private static partial Regex TerminaEnImagen();

    [GeneratedRegex(@"^data:image/[^;,]+;base64,", RegexOptions.IgnoreCase)]
    private static partial Regex PrefijoDataUrl();

    /// <summary>Carpeta raíz. En desarrollo apunta a la de Laravel (storage/app/fotos) para compartir las fotos.</summary>
    public string Raiz => Path.GetFullPath(Path.Combine(env.ContentRootPath,
        config.GetValue<string>("Storage:FotosRoot") ?? "storage/fotos"));

    public static bool EsBase64(string? valor) =>
        !string.IsNullOrEmpty(valor)
        && (valor.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)
            || (valor.Length > 1000 && !TerminaEnImagen().IsMatch(valor)));

    /// <summary>Guarda una imagen en base64 y devuelve su ruta relativa, o null si no es una imagen permitida.</summary>
    public async Task<string?> GuardarAsync(string base64, string carpeta, string prefijo, CancellationToken ct)
    {
        var contenido = PrefijoDataUrl().Replace(base64, string.Empty, 1);
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(contenido);
        }
        catch (FormatException)
        {
            log.LogWarning("Imagen base64 rechazada: no es base64 válido");
            return null;
        }

        var extension = bytes.Length is > 0 and <= MaxBytes ? DetectarTipo(bytes) : null;
        if (extension is null)
        {
            log.LogWarning("Imagen base64 rechazada: contenido no permitido");
            return null;
        }

        var nombre = $"{prefijo}_{RandomNumberGenerator.GetString(Letras, 10)}.{extension}";
        var relativa = $"{carpeta.Trim('/')}/{nombre}";
        var absoluta = Path.Combine(Raiz, relativa);
        Directory.CreateDirectory(Path.GetDirectoryName(absoluta)!);
        await File.WriteAllBytesAsync(absoluta, bytes, ct);
        return relativa;
    }

    /// <summary>Normaliza una ruta ya guardada ("storage/x.jpg", "/storage/x.jpg"); null si no es segura.</summary>
    public static string? NormalizarRuta(string? valor)
    {
        var ruta = (valor ?? string.Empty).Trim();
        if (ruta.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || ruta.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            // Las URL completas no se aceptan: el servidor siempre devuelve rutas relativas.
            return null;
        }
        if (ruta.StartsWith("/")) ruta = ruta[1..];
        if (ruta.StartsWith("storage/", StringComparison.Ordinal)) ruta = ruta["storage/".Length..];
        return ruta.Contains("..") || !RutaSegura().IsMatch(ruta) ? null : ruta;
    }

    /// <summary>
    /// Bytes de una imagen guardada (ruta relativa dentro de <see cref="Raiz"/>) o en base64, como
    /// resolveImagePath de Laravel. Null si no existe, sale de la carpeta o no es JPEG, PNG o WebP.
    /// </summary>
    public async Task<byte[]?> LeerImagenAsync(string? valor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        byte[] bytes;
        if (EsBase64(valor))
        {
            try { bytes = Convert.FromBase64String(PrefijoDataUrl().Replace(valor.Trim(), string.Empty, 1)); }
            catch (FormatException) { return null; }
        }
        else
        {
            var ruta = NormalizarRuta(valor);
            if (ruta is null) return null;
            var raiz = Raiz;
            var absoluta = Path.GetFullPath(Path.Combine(raiz, ruta));
            if (!absoluta.StartsWith(raiz + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return null;
            var archivo = new FileInfo(absoluta);
            if (!archivo.Exists || archivo.Length > MaxBytes) return null;
            bytes = await File.ReadAllBytesAsync(absoluta, ct);
        }
        return bytes.Length is > 0 and <= MaxBytes && DetectarTipo(bytes) is not null ? bytes : null;
    }

    /// <summary>Tipo real por la firma del archivo (magic bytes) y una cabecera mínima válida.</summary>
    private static string? DetectarTipo(byte[] b)
    {
        // JPEG: empieza por FF D8 FF.
        if (b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "jpg";
        // PNG: firma de 8 bytes seguida del bloque IHDR.
        if (b.Length > 24 && b.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })
            && b.AsSpan(12, 4).SequenceEqual("IHDR"u8)) return "png";
        // WebP: "RIFF" + tamaño + "WEBP".
        if (b.Length > 16 && b.AsSpan(0, 4).SequenceEqual("RIFF"u8) && b.AsSpan(8, 4).SequenceEqual("WEBP"u8)) return "webp";
        return null;
    }
}
