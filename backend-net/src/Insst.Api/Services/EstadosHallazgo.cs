using Insst.Api.Models;

namespace Insst.Api.Services;

/// <summary>
/// Estados del hallazgo: Abierto o Cerrado (guardados) y Vencido (calculado: Abierto con la fecha
/// límite ya pasada en Lima). Los reportes y correos usan siempre la hora de Lima.
/// </summary>
public static class EstadosHallazgo
{
    public const string Vencido = "Vencido";

    /// <summary>
    /// Lima no tiene horario de verano (UTC-5 todo el año). Se busca la zona del sistema y, si no
    /// está (por ejemplo, sin ICU), se usa el desfase fijo.
    /// </summary>
    public static readonly TimeZoneInfo ZonaLima = Buscar("America/Lima", "SA Pacific Standard Time")
        ?? TimeZoneInfo.CreateCustomTimeZone("Lima", TimeSpan.FromHours(-5), "Lima", "Lima");

    private static TimeZoneInfo? Buscar(params string[] ids)
    {
        foreach (var id in ids)
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zona)) return zona;
        return null;
    }

    /// <summary>Hora de Lima de una fecha guardada en UTC.</summary>
    public static DateTime Lima(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), ZonaLima);

    public static DateOnly HoyLima(TimeProvider? reloj = null) =>
        DateOnly.FromDateTime(Lima((reloj ?? TimeProvider.System).GetUtcNow().UtcDateTime));

    /// <summary>
    /// Convierte los estados anteriores (y lo que mande una versión vieja de la app).
    /// Devuelve null si el texto no es un estado conocido.
    /// </summary>
    public static string? Normalizar(string? estado) => estado?.Trim().ToLowerInvariant() switch
    {
        null or "" => Valores.Abierto,
        "abierto" or "abierta" or "pendiente" or "en proceso" or "vencido" or "vencida" => Valores.Abierto,
        "cerrado" or "cerrada" or "ejecutado" or "cumplimiento" or "buena práctica" or "buena practica" => Valores.Cerrado,
        _ => null,
    };

    public static bool EsCerrado(string? estado) => estado == Valores.Cerrado;

    public static bool EsVencido(string? estado, DateOnly? fechaLimite, DateOnly hoy) =>
        estado == Valores.Abierto && fechaLimite is { } limite && limite < hoy;

    /// <summary>Estado que se muestra: Abierto, Cerrado o Vencido.</summary>
    public static string Mostrar(string? estado, DateOnly? fechaLimite, DateOnly hoy) =>
        EsVencido(estado, fechaLimite, hoy) ? Vencido : estado ?? Valores.Abierto;
}
