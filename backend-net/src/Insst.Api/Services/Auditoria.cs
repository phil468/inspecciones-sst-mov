using System.Globalization;
using System.Security.Claims;
using Insst.Api.Data;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Services;

/// <summary>
/// Historial de cada inspección: quién hizo qué y cuándo. Solo lo consulta el administrador.
/// Las entradas se agregan al contexto y se guardan con el siguiente SaveChanges del llamador.
/// </summary>
public static class Auditoria
{
    public static class Acciones
    {
        public const string Creada = "creada";
        public const string Actualizada = "actualizada";
        public const string Eliminada = "eliminada";
        public const string Firmas = "firmas";
        public const string FotoFinalSubida = "foto_final_subida";
        public const string FotoFinalAprobada = "foto_final_aprobada";
        public const string FotoFinalRechazada = "foto_final_rechazada";
        public const string Notificada = "notificada";
    }

    /// <summary>Nombre visible de cada acción (para la pantalla de auditoría).</summary>
    public static readonly IReadOnlyDictionary<string, string> Nombres = new Dictionary<string, string>
    {
        [Acciones.Creada] = "Creada",
        [Acciones.Actualizada] = "Actualizada",
        [Acciones.Eliminada] = "Eliminada",
        [Acciones.Firmas] = "Firmas agregadas",
        [Acciones.FotoFinalSubida] = "Foto final subida",
        [Acciones.FotoFinalAprobada] = "Foto final aprobada",
        [Acciones.FotoFinalRechazada] = "Foto final rechazada",
        [Acciones.Notificada] = "Notificaciones enviadas",
    };

    public static async Task AgregarAsync(AppDbContext db, HttpContext? http, long inspeccionId, string accion,
        IEnumerable<string>? cambios, CancellationToken ct)
    {
        var userId = http?.User.FindFirst(ClaimTypes.NameIdentifier)?.Value is { } texto
            && long.TryParse(texto, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : (long?)null;
        var usuario = userId is { } uid
            ? await db.Users.AsNoTracking().Where(u => u.Id == uid).Select(u => u.Name).FirstOrDefaultAsync(ct)
            : null;
        var lineas = cambios?.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
        db.AuditoriaInspecciones.Add(new AuditoriaInspeccion
        {
            InspeccionId = inspeccionId,
            UserId = userId,
            Usuario = Recortar(usuario, 255),
            Accion = accion,
            Detalle = lineas is { Count: > 0 } ? string.Join('\n', lineas) : null,
            Ip = Recortar(http?.Connection.RemoteIpAddress?.ToString(), 64),
            CreatedAt = DateTime.UtcNow,
        });
    }

    /// <summary>Texto corto para el detalle: sin saltos de línea y con «…» si es largo.</summary>
    public static string Valor(object? valor)
    {
        var texto = valor switch
        {
            null => "",
            DateTime f => EstadosHallazgo.Lima(f).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
            DateOnly d => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            _ => Convert.ToString(valor, CultureInfo.InvariantCulture) ?? "",
        };
        texto = texto.ReplaceLineEndings(" ").Trim();
        return texto.Length == 0 ? "(vacío)" : texto.Length > 80 ? texto[..80] + "…" : texto;
    }

    /// <summary>Agrega "Campo: antes → después" si el valor cambió.</summary>
    public static void Comparar(List<string> cambios, string campo, object? antes, object? despues)
    {
        var a = Valor(antes);
        var d = Valor(despues);
        if (a != d) cambios.Add($"{campo}: {a} → {d}");
    }

    private static string? Recortar(string? texto, int max) =>
        texto is null ? null : texto.Length > max ? texto[..max] : texto;
}
