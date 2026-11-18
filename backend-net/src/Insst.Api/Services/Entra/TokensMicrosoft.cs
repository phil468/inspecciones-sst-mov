using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Insst.Api.Services.Entra;

/// <summary>Datos de un registro de aplicación de Entra ID.</summary>
public record CredencialApp(string? TenantId, string? ClientId, string? ClientSecret);

/// <summary>Error de Entra ID al pedir un token, con su código AADSTS y una explicación en español.</summary>
public class ErrorCredencial(string mensaje, int? codigo) : Exception(mensaje)
{
    public int? Codigo { get; } = codigo;

    /// <summary>El secreto venció o no es válido: hay que generar uno nuevo en Azure.</summary>
    public bool SecretoVencidoOInvalido => Codigo is 7000222 or 7000215;
}

/// <summary>
/// Tokens de aplicación (client credentials) para Microsoft Graph. Pedir un token también sirve para
/// comprobar que el TenantId, el ClientId y el secreto siguen siendo válidos. Se guardan en memoria
/// hasta 5 minutos antes de vencer.
/// </summary>
public class TokensMicrosoft(HttpClient http, IOptions<OpcionesMicrosoft> opciones)
{
    private const string AlcanceGraph = "https://graph.microsoft.com/.default";
    private static readonly ConcurrentDictionary<string, (string Token, DateTimeOffset Vence)> Cache = new();

    public async Task<string> ObtenerAsync(CredencialApp c, CancellationToken ct, bool sinCache = false)
    {
        var clave = $"{c.TenantId}|{c.ClientId}|{c.ClientSecret?.GetHashCode()}";
        if (!sinCache && Cache.TryGetValue(clave, out var guardado) && guardado.Vence > DateTimeOffset.UtcNow.AddMinutes(5))
            return guardado.Token;

        var url = $"{opciones.Value.Autoridad.TrimEnd('/')}/{c.TenantId}/oauth2/v2.0/token";
        using var cuerpo = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = c.ClientId ?? string.Empty,
            ["client_secret"] = c.ClientSecret ?? string.Empty,
            ["scope"] = AlcanceGraph,
            ["grant_type"] = "client_credentials",
        });
        using var res = await http.PostAsync(url, cuerpo, ct);
        var texto = await res.Content.ReadAsStringAsync(ct);
        JsonElement json;
        try { json = JsonDocument.Parse(texto).RootElement; }
        catch (JsonException) { throw new ErrorCredencial($"Entra ID respondió {(int)res.StatusCode} sin JSON.", null); }

        if (!res.IsSuccessStatusCode || !json.TryGetProperty("access_token", out var token))
            throw Explicar(json, (int)res.StatusCode);

        var segundos = json.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600;
        Cache[clave] = (token.GetString()!, DateTimeOffset.UtcNow.AddSeconds(segundos));
        return token.GetString()!;
    }

    /// <summary>Permisos de aplicación (claim "roles") del token, por ejemplo Mail.Send.</summary>
    public static IReadOnlyList<string> Roles(string token)
    {
        var partes = token.Split('.');
        if (partes.Length < 2) return [];
        var b64 = partes[1].Replace('-', '+').Replace('_', '/');
        b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
        try
        {
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(b64)));
            return doc.RootElement.TryGetProperty("roles", out var r) && r.ValueKind == JsonValueKind.Array
                ? r.EnumerateArray().Select(x => x.GetString() ?? string.Empty).ToList()
                : [];
        }
        catch (Exception ex) when (ex is FormatException or JsonException) { return []; }
    }

    private static ErrorCredencial Explicar(JsonElement json, int estado)
    {
        int? codigo = json.TryGetProperty("error_codes", out var codigos) && codigos.ValueKind == JsonValueKind.Array
            && codigos.GetArrayLength() > 0 && codigos[0].TryGetInt32(out var n) ? n : null;
        var mensaje = codigo switch
        {
            7000222 => "El secreto (ClientSecret) venció. Genera uno nuevo en Azure y actualízalo en el servidor.",
            7000215 => "El secreto (ClientSecret) no es válido. Revisa que se haya copiado el valor y no el id del secreto.",
            700016 => "La aplicación (ClientId) no existe en ese tenant.",
            90002 or 900023 => "El TenantId no es válido.",
            _ => $"Entra ID rechazó la solicitud ({estado}): " +
                 ((json.TryGetProperty("error_description", out var d) ? d.GetString() : null)?.Split('\n')[0] ?? "sin detalle"),
        };
        return new ErrorCredencial(mensaje, codigo);
    }
}
