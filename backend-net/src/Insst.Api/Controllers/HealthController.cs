using Insst.Api.Data;
using Microsoft.AspNetCore.Mvc;

namespace Insst.Api.Controllers;

/// <summary>Comprueba que la API responde y que llega a la base de datos.</summary>
[ApiController]
[Route("api/health")]
public class HealthController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var baseDeDatos = await db.Database.CanConnectAsync(ct);
        var cuerpo = new { status = baseDeDatos ? "ok" : "degradado", base_de_datos = baseDeDatos };
        return baseDeDatos ? Ok(cuerpo) : StatusCode(StatusCodes.Status503ServiceUnavailable, cuerpo);
    }
}
