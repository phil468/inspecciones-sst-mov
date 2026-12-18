using Insst.Api.Data;
using Insst.Api.Services.Notificaciones;
using Microsoft.AspNetCore.Mvc;

namespace Insst.Api.Controllers;

/// <summary>Comprueba que la API responde y que llega a la base de datos, y dice en qué entorno está.</summary>
[ApiController]
[Route("api/health")]
public class HealthController(AppDbContext db, IConfiguration config) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var baseDeDatos = await db.Database.CanConnectAsync(ct);
        // entorno: null en producción; "Pruebas" en el sitio de pruebas (la app muestra la cinta de aviso).
        var cuerpo = new { status = baseDeDatos ? "ok" : "degradado", base_de_datos = baseDeDatos, entorno = EntornoApp.Nombre(config) };
        return baseDeDatos ? Ok(cuerpo) : StatusCode(StatusCodes.Status503ServiceUnavailable, cuerpo);
    }
}
