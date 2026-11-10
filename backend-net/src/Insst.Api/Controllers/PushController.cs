using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services;
using Insst.Api.Services.Notificaciones;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

public record PushTokenDto(long Id, long UserId, string Token, string Platform, string? DeviceId, bool Active,
    DateTime? LastUsedAt, DateTime? CreatedAt, DateTime? UpdatedAt)
{
    public static PushTokenDto De(PushNotificationToken t) =>
        new(t.Id, t.UserId, t.Token, t.Platform, t.DeviceId, t.Active, t.LastUsedAt, t.CreatedAt, t.UpdatedAt);
}

/// <summary>Dispositivos para avisos push del usuario autenticado. Equivale a PushNotificationController de Laravel.</summary>
[ApiController]
[Authorize]
[Route("api/v1/push-notifications")]
public class PushController(AppDbContext db, IEnvioPush push) : ControllerBase
{
    private static readonly HashSet<string> Plataformas = ["ios", "android", "web"];

    [HttpPost("register")]
    public async Task<IActionResult> Registrar([FromBody] JsonElement cuerpo, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        var entrada = new Entrada(cuerpo, "", errores);
        var token = entrada.Texto("token", requerido: true, max: 500);
        var plataforma = entrada.Texto("platform", requerido: true);
        var dispositivo = entrada.Texto("device_id", max: 255);
        if (plataforma is not null && !Plataformas.Contains(plataforma))
            entrada.Error("platform", "El campo platform seleccionado no es válido.");
        if (errores.Count > 0) return Invalido(errores);

        var userId = User.UserId();
        var ahora = DateTime.UtcNow;

        // Un dispositivo pertenece a quien inició sesión por última vez en él. En Laravel seguía
        // activo también para el usuario anterior, que recibía los avisos del nuevo.
        await db.PushNotificationTokens.Where(t => t.Token == token && t.UserId != userId && t.Active)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Active, false).SetProperty(t => t.UpdatedAt, ahora), ct);

        var registro = await db.PushNotificationTokens
            .FirstOrDefaultAsync(t => t.UserId == userId && t.Token == token && t.Platform == plataforma, ct);
        if (registro is null)
        {
            registro = new PushNotificationToken { UserId = userId, Token = token!, Platform = plataforma! };
            db.PushNotificationTokens.Add(registro);
        }
        registro.DeviceId = dispositivo;
        registro.Active = true;
        registro.LastUsedAt = ahora;
        await db.SaveChangesAsync(ct);

        return Ok(new { success = true, message = "Token registrado correctamente", data = PushTokenDto.De(registro) });
    }

    [HttpPost("deactivate")]
    public async Task<IActionResult> Desactivar([FromBody] JsonElement cuerpo, CancellationToken ct)
    {
        var errores = new Dictionary<string, string[]>();
        var token = new Entrada(cuerpo, "", errores).Texto("token", requerido: true);
        if (errores.Count > 0) return Invalido(errores);

        var userId = User.UserId();
        var cambiados = await db.PushNotificationTokens.Where(t => t.Token == token && t.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Active, false).SetProperty(t => t.UpdatedAt, DateTime.UtcNow), ct);

        return Ok(new { success = true, message = cambiados > 0 ? "Token desactivado" : "Token no encontrado" });
    }

    [HttpGet("tokens")]
    public async Task<IActionResult> Tokens(CancellationToken ct)
    {
        var userId = User.UserId();
        var tokens = await db.PushNotificationTokens.AsNoTracking()
            .Where(t => t.UserId == userId && t.Active).OrderBy(t => t.Id).ToListAsync(ct);
        return Ok(new { success = true, data = tokens.Select(PushTokenDto.De) });
    }

    [HttpPost("test")]
    [EnableRateLimiting(NotificacionesController.LimiteNotificaciones)]
    public async Task<IActionResult> Prueba(CancellationToken ct)
    {
        var resultados = await push.EnviarAUsuarioAsync(User.UserId(), "Notificación de Prueba",
            "Esta es una notificación de prueba del sistema de inspecciones SST",
            new Dictionary<string, string> { ["type"] = "test" }, ct);
        return Ok(new { success = true, message = "Notificación enviada", results = resultados });
    }

    private UnprocessableEntityObjectResult Invalido(Dictionary<string, string[]> errores) =>
        UnprocessableEntity(new
        {
            success = false,
            errors = errores.ToDictionary(e => e.Key.TrimStart('.'), e => e.Value),
        });
}
