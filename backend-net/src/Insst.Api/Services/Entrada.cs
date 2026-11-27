using System.Globalization;
using System.Text.Json;

namespace Insst.Api.Services;

/// <summary>
/// Lectura tolerante de un objeto JSON recibido, con errores al estilo de Laravel
/// ("inspecciones.0.local_id" => ["..."]). Acepta números enviados como texto, igual que
/// las reglas de validación de Laravel, e ignora los campos que no se usan.
/// </summary>
public sealed class Entrada(JsonElement objeto, string ruta, Dictionary<string, string[]> errores)
{
    public JsonElement Objeto { get; } = objeto;
    public string Ruta { get; } = ruta;

    public bool Tiene(string campo) =>
        Objeto.ValueKind == JsonValueKind.Object && Objeto.TryGetProperty(campo, out _);

    private JsonElement? Valor(string campo) =>
        Objeto.ValueKind == JsonValueKind.Object && Objeto.TryGetProperty(campo, out var v) && v.ValueKind != JsonValueKind.Null
            ? v : null;

    public void Error(string campo, string mensaje) => errores[$"{Ruta}.{campo}"] = [mensaje];

    public string? Texto(string campo, bool requerido = false, int? max = null)
    {
        var v = Valor(campo);
        string? texto = v?.ValueKind switch
        {
            null => null,
            JsonValueKind.String => v.Value.GetString(),
            JsonValueKind.Number => v.Value.GetRawText(),
            _ => Invalido(campo, "debe ser un texto"),
        };
        // Como el middleware ConvertEmptyStringsToNull de Laravel: "" equivale a null.
        if (texto == string.Empty) texto = null;
        if (requerido && texto is null) { Error(campo, $"El campo {campo} es obligatorio."); return null; }
        if (texto is not null && max is { } m && texto.Length > m) { Error(campo, $"El campo {campo} no debe superar {m} caracteres."); return null; }
        return texto;
    }

    public long? Entero(string campo, bool requerido = false)
    {
        var v = Valor(campo);
        if (v is null)
        {
            if (requerido) Error(campo, $"El campo {campo} es obligatorio.");
            return null;
        }
        if (v.Value.ValueKind == JsonValueKind.Number && v.Value.TryGetInt64(out var n)) return n;
        if (v.Value.ValueKind == JsonValueKind.String && long.TryParse(v.Value.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out n)) return n;
        if (v.Value.ValueKind == JsonValueKind.String && v.Value.GetString() == string.Empty && !requerido) return null;
        Invalido(campo, "debe ser un número entero");
        return null;
    }

    /// <summary>Como la regla boolean de Laravel: true, false, 1, 0, "1" o "0" (también "true" y "false").</summary>
    public bool? Booleano(string campo, bool requerido = false)
    {
        var v = Valor(campo);
        if (v is null)
        {
            if (requerido) Error(campo, $"El campo {campo} es obligatorio.");
            return null;
        }
        switch (v.Value.ValueKind)
        {
            case JsonValueKind.True: return true;
            case JsonValueKind.False: return false;
            case JsonValueKind.Number when v.Value.TryGetInt32(out var n) && n is 0 or 1: return n == 1;
            case JsonValueKind.String:
                var t = v.Value.GetString();
                if (t is "1" or "true") return true;
                if (t is "0" or "false") return false;
                if (t == string.Empty && !requerido) return null;
                break;
        }
        Invalido(campo, "debe ser verdadero o falso");
        return null;
    }

    public decimal? Decimal(string campo, bool requerido = false)
    {
        var v = Valor(campo);
        if (v is null)
        {
            if (requerido) Error(campo, $"El campo {campo} es obligatorio.");
            return null;
        }
        if (v.Value.ValueKind == JsonValueKind.Number && v.Value.TryGetDecimal(out var d)) return d;
        if (v.Value.ValueKind == JsonValueKind.String && decimal.TryParse(v.Value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out d)) return d;
        Invalido(campo, "debe ser un número");
        return null;
    }

    /// <summary>Fecha recibida; null si no viene o no es válida (en ese caso anota el error).</summary>
    public DateTimeOffset? Fecha(string campo, bool requerido = false)
    {
        var texto = Texto(campo, requerido);
        if (texto is null) return null;
        if (DateTimeOffset.TryParse(texto, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces, out var fecha))
            return fecha;
        Error(campo, $"El campo {campo} no es una fecha válida.");
        return null;
    }

    public bool EsUuid(string? valor) => Guid.TryParse(valor, out _);

    /// <summary>Objeto anidado; null si no viene o es null.</summary>
    public Entrada? SubObjeto(string campo)
    {
        var v = Valor(campo);
        if (v is null) return null;
        if (v.Value.ValueKind != JsonValueKind.Object) { Invalido(campo, "debe ser un objeto"); return null; }
        return new Entrada(v.Value, $"{Ruta}.{campo}", errores);
    }

    public List<Entrada>? Lista(string campo)
    {
        var v = Valor(campo);
        if (v is null) return null;
        if (v.Value.ValueKind != JsonValueKind.Array) { Invalido(campo, "debe ser una lista"); return null; }
        return v.Value.EnumerateArray().Select((e, i) => new Entrada(e, $"{Ruta}.{campo}.{i}", errores)).ToList();
    }

    private string? Invalido(string campo, string detalle)
    {
        Error(campo, $"El campo {campo} {detalle}.");
        return null;
    }
}

public static class Fechas
{
    /// <summary>
    /// Hora "de pared" de la fecha recibida, sin pasar a UTC. Es lo que guardaba Laravel al
    /// asignar un texto a una columna de fecha, y se mantiene para no cambiar los datos.
    /// </summary>
    public static DateTime Muro(DateTimeOffset fecha) => DateTime.SpecifyKind(fecha.DateTime, DateTimeKind.Unspecified);

    public static DateTime Utc(DateTimeOffset fecha) => fecha.UtcDateTime;

    public static DateOnly Dia(DateTimeOffset fecha) => DateOnly.FromDateTime(fecha.DateTime);

    /// <summary>Formato de Carbon::toISOString(): "2026-11-07T10:52:14.000000Z".</summary>
    public static string IsoUtc(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);

    /// <summary>Formato de Carbon::format('c'): "2026-11-07T10:52:14+00:00".</summary>
    public static string IsoOffset(DateTimeOffset fecha) =>
        fecha.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'+00:00'", CultureInfo.InvariantCulture);
}
