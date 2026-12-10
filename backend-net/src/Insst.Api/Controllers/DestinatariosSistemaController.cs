using System.ComponentModel.DataAnnotations;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

public record DestinatarioRequest(string? Email, string? Nombre, bool? Activo,
    bool? ReporteSistema = null, bool? AvisosBotiquin = null);

/// <summary>
/// Responsables del sistema: correos que reciben el reporte diario y los avisos de salud.
/// Solo el administrador los ve y los cambia.
/// </summary>
[ApiController]
[Authorize(Roles = Privilegios.RolAdministrador)]
[Route("api/v1/destinatarios-sistema")]
public class DestinatariosSistemaController(AppDbContext db, ILogger<DestinatariosSistemaController> log) : ControllerBase
{
    private static object Dto(DestinatarioSistema d) => new
    {
        id = d.Id, email = d.Email, nombre = d.Nombre, activo = d.Activo,
        reporte_sistema = d.ReporteSistema, avisos_botiquin = d.AvisosBotiquin, created_at = d.CreatedAt is { } c ? Fechas.IsoUtc(c) : null,
    };

    [HttpGet]
    public async Task<IActionResult> Listar(CancellationToken ct)
    {
        var lista = await db.DestinatariosSistema.AsNoTracking().OrderBy(d => d.Email).ToListAsync(ct);
        return Ok(new { success = true, data = lista.Select(Dto) });
    }

    [HttpPost]
    public Task<IActionResult> Crear([FromBody] DestinatarioRequest? body, CancellationToken ct) => GuardarAsync(null, body, ct);

    [HttpPut("{id:long}")]
    public Task<IActionResult> Editar(long id, [FromBody] DestinatarioRequest? body, CancellationToken ct) => GuardarAsync(id, body, ct);

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Borrar(long id, CancellationToken ct)
    {
        var borrados = await db.DestinatariosSistema.Where(d => d.Id == id).ExecuteDeleteAsync(ct);
        return borrados == 0
            ? NotFound(new { success = false, message = "No encontrado" })
            : Ok(new { success = true, message = "Correo quitado de los responsables del sistema" });
    }

    private async Task<IActionResult> GuardarAsync(long? id, DestinatarioRequest? body, CancellationToken ct)
    {
        DestinatarioSistema? d = null;
        if (id is not null)
        {
            d = await db.DestinatariosSistema.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (d is null) return NotFound(new { success = false, message = "No encontrado" });
        }

        var email = body?.Email?.Trim().ToLowerInvariant();
        if (d is null || email is not null)
        {
            if (string.IsNullOrEmpty(email) || email.Length > 250 || !new EmailAddressAttribute().IsValid(email))
                return UnprocessableEntity(new { success = false, message = "Ingresa un correo válido." });
            if (await db.DestinatariosSistema.AnyAsync(x => x.Email == email && x.Id != (id ?? 0), ct))
                return UnprocessableEntity(new { success = false, message = "Ese correo ya está en la lista." });
        }

        if (d is null)
        {
            d = new DestinatarioSistema();
            db.DestinatariosSistema.Add(d);
        }
        if (email is not null) d.Email = email;
        if (body?.Nombre is not null) d.Nombre = string.IsNullOrWhiteSpace(body.Nombre) ? null : body.Nombre.Trim()[..Math.Min(150, body.Nombre.Trim().Length)];
        if (body?.Activo is { } activo) d.Activo = activo;
        if (body?.ReporteSistema is { } reporte) d.ReporteSistema = reporte;
        if (body?.AvisosBotiquin is { } botiquin) d.AvisosBotiquin = botiquin;
        await db.SaveChangesAsync(ct);
        log.LogInformation("Responsables del sistema: {Accion} {Id}", id is null ? "agregado" : "actualizado", d.Id);
        return Ok(new { success = true, message = id is null ? "Correo agregado" : "Correo actualizado", data = Dto(d) });
    }
}
