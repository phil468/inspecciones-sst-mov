using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Insst.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

/// <summary>Usos registrados desde el QR: la inspectora los valida o los rechaza con un motivo.</summary>
[ApiController]
[Authorize]
[Route("api/v1/botiquin-usos")]
public class BotiquinUsosController(AppDbContext db) : ControllerBase
{
    private const string Validar = "botiquines.validar";
    private const int Maximo = 200;

    /// <summary>Filtros: estado (pendiente, validado, rechazado) y botiquinId. Los 200 más recientes.</summary>
    [HttpGet]
    [RequierePermiso("botiquines.view", Validar)]
    public async Task<IActionResult> Lista([FromQuery] string? estado, [FromQuery] long? botiquinId, CancellationToken ct)
    {
        IQueryable<BotiquinUso> q = db.BotiquinUsos;
        if (!string.IsNullOrWhiteSpace(estado)) q = q.Where(u => u.Estado == estado);
        if (botiquinId is not null) q = q.Where(u => u.BotiquinId == botiquinId);
        var data = await CargarAsync(q.OrderByDescending(u => u.CreatedAt).ThenByDescending(u => u.Id).Take(Maximo), ct);
        var pendientes = await db.BotiquinUsos.CountAsync(u => u.Estado == ValoresBotiquin.UsoPendiente, ct);
        return Ok(new { success = true, data, pendientes });
    }

    [HttpGet("{id:long}")]
    [RequierePermiso("botiquines.view", Validar)]
    public async Task<IActionResult> Detalle(long id, CancellationToken ct)
    {
        var data = (await CargarAsync(db.BotiquinUsos.Where(u => u.Id == id), ct)).FirstOrDefault();
        return data is null ? NotFound(new { success = false, message = "Registro no encontrado" }) : Ok(new { success = true, data });
    }

    [HttpPost("{id:long}/validar")]
    [RequierePermiso(Validar)]
    public Task<IActionResult> ValidarUso(long id, CancellationToken ct) => Resolver(id, ValoresBotiquin.UsoValidado, null, ct);

    /// <summary>Cuerpo: motivo (obligatorio).</summary>
    [HttpPost("{id:long}/rechazar")]
    [RequierePermiso(Validar)]
    public async Task<IActionResult> Rechazar(long id, [FromBody] JsonElement cuerpo, CancellationToken ct)
    {
        var motivo = new Entrada(cuerpo, "", []).Texto("motivo")?.Trim();
        if (string.IsNullOrEmpty(motivo) || motivo.Length > 500)
            return UnprocessableEntity(new { success = false, errors = new { motivo = new[] { "Escribe el motivo del rechazo (hasta 500 caracteres)." } } });
        return await Resolver(id, ValoresBotiquin.UsoRechazado, motivo, ct);
    }

    private async Task<IActionResult> Resolver(long id, string estado, string? motivo, CancellationToken ct)
    {
        var ahora = DateTime.UtcNow;
        var userId = User.UserId();
        // Solo si sigue pendiente: dos personas no pueden resolver el mismo registro.
        var n = await db.BotiquinUsos.Where(u => u.Id == id && u.Estado == ValoresBotiquin.UsoPendiente)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Estado, estado).SetProperty(u => u.MotivoRechazo, motivo)
                .SetProperty(u => u.ValidadoPorUserId, userId).SetProperty(u => u.ValidadoAt, ahora)
                .SetProperty(u => u.UpdatedAt, ahora), ct);
        if (n == 0)
            return await db.BotiquinUsos.AnyAsync(u => u.Id == id, ct)
                ? Conflict(new { success = false, message = "Otra persona ya revisó este registro." })
                : NotFound(new { success = false, message = "Registro no encontrado" });
        return Ok(new { success = true, message = estado == ValoresBotiquin.UsoValidado ? "Uso validado" : "Uso rechazado" });
    }

    private async Task<List<object>> CargarAsync(IQueryable<BotiquinUso> q, CancellationToken ct)
    {
        // Sin filtro de borrados en el botiquín: el historial se conserva aunque se elimine.
        var lista = await q.AsNoTracking().Include(u => u.Items).Include(u => u.Personal).ThenInclude(p => p!.Cargo).ToListAsync(ct);
        var botiquinIds = lista.Select(u => u.BotiquinId).Distinct().ToList();
        var botiquines = await db.Botiquines.IgnoreQueryFilters().AsNoTracking().Include(b => b.Fundo).Include(b => b.Area)
            .Where(b => botiquinIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);
        var userIds = lista.Where(u => u.ValidadoPorUserId != null).Select(u => u.ValidadoPorUserId!.Value).Distinct().ToList();
        var usuarios = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        return lista.Select(u =>
        {
            var b = botiquines.GetValueOrDefault(u.BotiquinId);
            return (object)new
            {
                u.Id, u.BotiquinId, Codigo = b?.Codigo, BotiquinDescripcion = b is null ? null : BotiquinMapa.Descripcion(b),
                Persona = string.Join(' ', new[] { u.Personal?.Nombres, u.Personal?.ApellidoPaterno, u.Personal?.ApellidoMaterno }
                    .Where(t => !string.IsNullOrWhiteSpace(t))),
                Cargo = u.Personal?.Cargo?.Name,
                u.Descripcion, u.Estado, u.CreatedAt, u.ValidadoAt, u.MotivoRechazo,
                ValidadoPor = u.ValidadoPorUserId is { } v ? usuarios.GetValueOrDefault(v) : null,
                items = u.Items.OrderBy(i => i.Id).Select(i => new { i.NombreInsumo, i.Cantidad }),
            };
        }).ToList();
    }
}
