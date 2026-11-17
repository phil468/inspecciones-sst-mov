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
                Roles = u.UserRoles.Select(r => r.Role!.Name).ToList(),
                Permisos = u.UserRoles.SelectMany(r => r.Role!.RolePermissions.Select(p => p.Permission!.Name)).Distinct().ToList(),
            })
            .FirstOrDefaultAsync(ct);

        if (user is null || !user.Activo) return AuthenticateResult.Fail("Usuario inexistente o inactivo.");

        token.LastUsedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTokenId, token.Id.ToString()),
        };
        claims.AddRange(user.Roles.Select(r => new Claim(ClaimTypes.Role, r)));
        claims.AddRange(user.Permisos.Select(p => new Claim(ClaimPermiso, p)));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Esquema));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, Esquema));
    }

    /// <summary>Misma respuesta que Laravel ante una petición sin autenticar.</summary>
    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        await Response.WriteAsJsonAsync(new { message = "Unauthenticated." });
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
