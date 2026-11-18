using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Insst.Api.Services.Entra;

/// <summary>
/// Inicio de sesión con Microsoft Entra ID (sección "Microsoft"). La clave del cliente nunca va en
/// appsettings: user-secrets en desarrollo y variable de entorno (Microsoft__ClientSecret) en producción.
/// Mientras falte algún dato, las rutas responden 501 y el resto de la API funciona igual.
/// </summary>
public class OpcionesMicrosoft
{
    public const string Seccion = "Microsoft";

    /// <summary>
    /// Id (GUID) del tenant de la empresa. No se aceptan "common", "organizations" ni "consumers":
    /// con ellos podría entrar cualquier cuenta de Microsoft y hacerse pasar por un correo de la empresa.
    /// </summary>
    public string? TenantId { get; set; }

    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }

    /// <summary>Dirección de la ruta auth/microsoft/callback de esta API, registrada en Azure.</summary>
    public string? RedirectUri { get; set; }

    /// <summary>Dirección de la app, a la que se vuelve después de iniciar sesión (FRONTEND_URL de Laravel).</summary>
    public string FrontendUrl { get; set; } = "http://localhost:8100";

    /// <summary>Si es true, quien entra por primera vez recibe una cuenta con el rol Personal, como en Laravel.</summary>
    public bool CrearUsuarios { get; set; } = true;

    /// <summary>Si tiene valores, solo se crean cuentas nuevas con correos de estos dominios.</summary>
    public string[] DominiosPermitidos { get; set; } = [];

    public string Autoridad { get; set; } = "https://login.microsoftonline.com";

    /// <summary>Fecha de vencimiento del secreto, para que el monitoreo de salud avise antes de que venza.</summary>
    /// <remarks>Texto (AAAA-MM-DD): si está mal escrito, el panel de salud lo avisa en lugar de impedir que la app arranque.</remarks>
    public string? SecretoVenceEl { get; set; }

    public bool Configurado =>
        Guid.TryParse(TenantId, out _)
        && !string.IsNullOrWhiteSpace(ClientId)
        && !string.IsNullOrWhiteSpace(ClientSecret)
        && Uri.TryCreate(RedirectUri, UriKind.Absolute, out _);
}

/// <summary>Datos de la persona según el id_token. Oid es el mismo id que Laravel guardaba en microsoft_id.</summary>
public record IdentidadMicrosoft(string Oid, string? Email, string? Nombre);

public class ErrorMicrosoft(string motivo) : Exception(motivo);

public interface IClienteMicrosoft
{
    string UrlAutorizacion(string state, string nonce, string codeChallenge);
    Task<IdentidadMicrosoft> CanjearCodigoAsync(string code, string codeVerifier, string nonce, CancellationToken ct);
}

/// <summary>
/// Flujo de código de autorización con PKCE contra el endpoint v2.0. El id_token llega directo
/// del endpoint de tokens por HTTPS y autenticado con la clave del cliente, así que, como permite
/// OpenID Connect (sección 3.1.3.7), se validan sus datos (emisor, audiencia, tenant, vigencia y
/// nonce) sin verificar la firma.
/// </summary>
public class ClienteMicrosoft(HttpClient http, IOptions<OpcionesMicrosoft> opciones) : IClienteMicrosoft
{
    private const string Alcances = "openid profile email";
    private readonly OpcionesMicrosoft _o = opciones.Value;

    private string Base => $"{_o.Autoridad.TrimEnd('/')}/{_o.TenantId}";

    public string UrlAutorizacion(string state, string nonce, string codeChallenge)
    {
        var q = new Dictionary<string, string>
        {
            ["client_id"] = _o.ClientId!,
            ["response_type"] = "code",
            ["redirect_uri"] = _o.RedirectUri!,
            ["response_mode"] = "query",
            ["scope"] = Alcances,
            ["state"] = state,
            ["nonce"] = nonce,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
            ["prompt"] = "select_account",
        };
        return $"{Base}/oauth2/v2.0/authorize?" + string.Join('&', q.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}"));
    }

    public async Task<IdentidadMicrosoft> CanjearCodigoAsync(string code, string codeVerifier, string nonce, CancellationToken ct)
    {
        using var res = await http.PostAsync($"{Base}/oauth2/v2.0/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = _o.ClientId!,
            ["client_secret"] = _o.ClientSecret!,
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = _o.RedirectUri!,
            ["code_verifier"] = codeVerifier,
            ["scope"] = Alcances,
        }), ct);
        // El cuerpo de error puede incluir datos de la solicitud: solo se informa el estado.
        if (!res.IsSuccessStatusCode) throw new ErrorMicrosoft($"El endpoint de tokens respondió {(int)res.StatusCode}.");

        using var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        if (!json.RootElement.TryGetProperty("id_token", out var idToken) || idToken.GetString() is not { } jwt)
            throw new ErrorMicrosoft("La respuesta no trae id_token.");
        return Validar(LeerCarga(jwt), nonce);
    }

    public IdentidadMicrosoft Validar(JsonElement c, string nonce)
    {
        string? Texto(string nombre) => c.TryGetProperty(nombre, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        if (Texto("iss") != $"{Base}/v2.0") throw new ErrorMicrosoft("Emisor inesperado.");
        if (Texto("aud") != _o.ClientId) throw new ErrorMicrosoft("Audiencia inesperada.");
        if (!string.Equals(Texto("tid"), _o.TenantId, StringComparison.OrdinalIgnoreCase)) throw new ErrorMicrosoft("Tenant inesperado.");
        if (Texto("nonce") is not { } n || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(n), Encoding.UTF8.GetBytes(nonce)))
            throw new ErrorMicrosoft("Nonce inválido.");
        if (!c.TryGetProperty("exp", out var exp) || !exp.TryGetInt64(out var segundos)
            || DateTimeOffset.FromUnixTimeSeconds(segundos) < DateTimeOffset.UtcNow.AddMinutes(-5))
            throw new ErrorMicrosoft("Token vencido.");
        if (Texto("oid") is not { Length: > 0 } oid) throw new ErrorMicrosoft("El token no trae oid.");

        // Como Laravel (mail ?? userPrincipalName): el correo, o el nombre de inicio de sesión.
        var email = Texto("email") ?? Texto("preferred_username");
        return new IdentidadMicrosoft(oid, string.IsNullOrWhiteSpace(email) ? null : email.Trim(), Texto("name"));
    }

    private static JsonElement LeerCarga(string jwt)
    {
        var partes = jwt.Split('.');
        if (partes.Length != 3) throw new ErrorMicrosoft("id_token con formato inválido.");
        try
        {
            using var doc = JsonDocument.Parse(Base64Url.Decodificar(partes[1]));
            return doc.RootElement.Clone();
        }
        catch (Exception e) when (e is FormatException or JsonException)
        {
            throw new ErrorMicrosoft("id_token con formato inválido.");
        }
    }
}

public static class Base64Url
{
    public static string Codificar(byte[] datos) =>
        Convert.ToBase64String(datos).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Decodificar(string texto)
    {
        var s = texto.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }

    public static string Aleatorio(int bytes = 32) => Codificar(RandomNumberGenerator.GetBytes(bytes));
}
