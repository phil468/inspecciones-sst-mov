using System.Security.Claims;
using System.Text.Encodings.Web;
using Insst.Api.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Insst.Api.Auth;

/// <summary>
/// Autentica "Authorization: Bearer id|texto". Carga los roles y permisos del usuario como claims.
/// A diferencia del backend Laravel, rechaza los tokens de usuarios desactivados.
/// </summary>
public class TokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    TokenService tokens,
    AppDbContext db)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string Esquema = "Token";
    public const string ClaimPermiso = "permiso";
    public const string ClaimTokenId = "token_id";
    /// <summary>Usuario desactivado que sube lo que registró antes (valor: fecha de desactivación en ticks UTC).</summary>
    public const string ClaimInactivoDesde = "inactivo_desde";
    /// <summary>Días después de la desactivación en que su teléfono aún puede subir lo pendiente.</summary>
    public const int DiasSubidaTrasInactivar = 30;
    private const string ClaveError = "insst_error_auth";

    /// <summary>Rutas que puede usar quien debe cambiar su contraseña temporal.</summary>
    private static readonly string[] RutasConClaveTemporal =
        ["/api/v1/auth/me", "/api/v1/user", "/api/v1/auth/cambiar-clave", "/api/v1/auth/logout", "/hubs/avisos"];

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var cabecera = Request.Headers.Authorization.ToString();
        string recibido;
        if (cabecera.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            recibido = cabecera["Bearer ".Length..].Trim();
        // El navegador no permite cabeceras en un WebSocket: SignalR manda el token en la URL,
        // y solo se acepta así en la ruta de avisos.
        else if (Request.Path.StartsWithSegments("/hubs/avisos") && Request.Query["access_token"].ToString() is { Length: > 0 } enUrl)
            recibido = enUrl;
        else
            return AuthenticateResult.NoResult();

        if (recibido.Length == 0) return AuthenticateResult.NoResult();

        var ct = Context.RequestAborted;
        var token = await tokens.BuscarVigenteAsync(recibido, ct);
        if (token is null) return AuthenticateResult.Fail("Token inválido o vencido.");

        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == token.TokenableId)
            .Select(u => new
            {
                u.Id,
                u.Activo,
                u.InactivadoAt,
                u.DebeCambiarClave,
                Roles = u.UserRoles.Select(r => r.Role!.Name).ToList(),
                Permisos = u.UserRoles.SelectMany(r => r.Role!.RolePermissions.Select(p => p.Permission!.Name)).Distinct().ToList(),
            })
            .FirstOrDefaultAsync(ct);

        if (user is null) return AuthenticateResult.Fail("Usuario inexistente.");

        // Usuario desactivado: no puede usar la app, salvo subir desde su teléfono lo que registró antes.
        var subidaPendiente = false;
        if (!user.Activo)
        {
            subidaPendiente = user.InactivadoAt is { } desde
                && DateTime.UtcNow - desde <= TimeSpan.FromDays(DiasSubidaTrasInactivar)
                && HttpMethods.IsPost(Request.Method)
                && Request.Path.Equals("/api/v1/sync/inspecciones", StringComparison.OrdinalIgnoreCase);
            if (!subidaPendiente)
            {
                Context.Items[ClaveError] = "usuario_inactivo";
                return AuthenticateResult.Fail("Usuario inactivo.");
            }
        }

        if (user.DebeCambiarClave && !RutasConClaveTemporal.Any(r => Request.Path.StartsWithSegments(r, StringComparison.OrdinalIgnoreCase)))
        {
            Context.Items[ClaveError] = "debe_cambiar_clave";
            return AuthenticateResult.Fail("Debe cambiar su contraseña temporal.");
        }

        token.LastUsedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTokenId, token.Id.ToString()),
        };
        if (subidaPendiente) claims.Add(new Claim(ClaimInactivoDesde, user.InactivadoAt!.Value.Ticks.ToString()));
        claims.AddRange(user.Roles.Select(r => new Claim(ClaimTypes.Role, r)));
        claims.AddRange(user.Permisos.Select(p => new Claim(ClaimPermiso, p)));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Esquema));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Esquema));
    }

    /// <summary>Misma respuesta que Laravel ante una petición sin autenticar.</summary>
    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        var codigo = Context.Items[ClaveError] as string;
        await Response.WriteAsJsonAsync(new
        {
            message = "Unauthenticated.",
            // usuario_inactivo o debe_cambiar_clave: la app muestra el motivo (o lleva a cambiar la contraseña).
            error_code = codigo,
        });
    }
}

public static class ClaimsPrincipalExtensions
{
    public static long UserId(this ClaimsPrincipal user) =>
        long.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static long TokenId(this ClaimsPrincipal user) =>
        long.Parse(user.FindFirstValue(TokenAuthenticationHandler.ClaimTokenId)!);

    public static bool TienePermiso(this ClaimsPrincipal user, string permiso) =>
        user.HasClaim(TokenAuthenticationHandler.ClaimPermiso, permiso);
}
