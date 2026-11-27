using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Insst.Api.Controllers;

/// <summary>
/// Versión publicada de la app Android. El APK y su version.json están en la carpeta «descargas»
/// junto a la API (fuera de wwwroot, para que un despliegue no los borre) y se descargan desde
/// /descargas/inspecciones-sst.apk. La app pregunta al abrir y avisa si hay una más nueva.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/v1/app")]
public class AppMovilController(IWebHostEnvironment env, ILogger<AppMovilController> log) : ControllerBase
{
    public const string Carpeta = "descargas";
    public const string ArchivoVersion = "version.json";

    public static string RutaCarpeta(IWebHostEnvironment env) => Path.Combine(env.ContentRootPath, Carpeta);

    [HttpGet("android")]
    public async Task<IActionResult> Android(CancellationToken ct)
    {
        var ruta = Path.Combine(RutaCarpeta(env), ArchivoVersion);
        if (!System.IO.File.Exists(ruta))
            return Ok(new { success = true, data = (object?)null });
        try
        {
            await using var archivo = System.IO.File.OpenRead(ruta);
            var v = await JsonSerializer.DeserializeAsync<JsonElement>(archivo, cancellationToken: ct);
            string? Texto(string campo) => v.TryGetProperty(campo, out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() : null;
            int? Numero(string campo) => v.TryGetProperty(campo, out var x) && x.TryGetInt32(out var n) ? n : null;
            var nombre = Path.GetFileName(Texto("archivo") ?? "inspecciones-sst.apk");
            Response.Headers.CacheControl = "no-cache";
            return Ok(new
            {
                success = true,
                data = new
                {
                    version = Texto("version"),
                    codigo = Numero("codigo"),
                    url = $"/{Carpeta}/{Uri.EscapeDataString(nombre)}",
                    notas = Texto("notas"),
                    fecha = Texto("fecha"),
                    tamano_mb = v.TryGetProperty("tamano_mb", out var t) && t.TryGetDouble(out var mb) ? mb : (double?)null,
                },
            });
        }
        catch (JsonException e)
        {
            log.LogWarning("descargas/version.json no es válido: {Error}", e.Message);
            return Ok(new { success = true, data = (object?)null });
        }
    }
}
