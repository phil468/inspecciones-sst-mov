using System.ComponentModel.DataAnnotations;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

[ApiController]
[Route("api/v1")]
public class AuthController(AppDbContext db, TokenService tokens, LimiteLogin limite) : ControllerBase
{
    // Hash de relleno: si el correo no existe se verifica igual una contraseña,
    // para que el tiempo de respuesta no revele qué cuentas existen.
    private static readonly string HashDeRelleno = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString(), 10);

    [HttpPost("auth/login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest? body, CancellationToken ct)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "desconocida";
        if (!limite.Permitir(body?.Email, ip))
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, new
            {
                success = false,
                message = "Demasiados intentos de inicio de sesión. Espera un minuto e inténtalo de nuevo.",
            });
        }

        var errores = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(body?.Email)) errores["email"] = ["El campo email es obligatorio."];
        else if (!new EmailAddressAttribute().IsValid(body.Email)) errores["email"] = ["El campo email debe ser un correo válido."];
        if (string.IsNullOrEmpty(body?.Password)) errores["password"] = ["El campo password es obligatorio."];
        if (errores.Count > 0)
        {
            return UnprocessableEntity(new { message = errores.First().Value[0], errors = errores });
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == body!.Email, ct);
        var valida = VerificarPassword(body!.Password!, user?.Password ?? HashDeRelleno);
        if (user is null || !valida)
        {
            return Unauthorized(new { success = false, message = "Credenciales incorrectas" });
        }

        if (!user.Activo)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                message = "Usuario inactivo. Contacte al administrador.",
            });
        }

        var token = await tokens.CrearAsync(user, ct);
        var completo = await CargarUsuarioAsync(user.Id, incluirPersonal: true, ct);

        return Ok(new
        {
            success = true,
            data = new { user = UsuarioDto.Desde(completo!, incluirPersonal: true), token },
            message = "Login exitoso",
        });
    }

    [Authorize]
    [HttpGet("auth/me")]
    public async Task<IActionResult> Me(CancellationToken ct) => await UsuarioActual(ct);

    /// <summary>Equivalente a la ruta GET /user de Laravel.</summary>
    [Authorize]
    [HttpGet("user")]
    public async Task<IActionResult> UsuarioAutenticado(CancellationToken ct) => await UsuarioActual(ct);

    [Authorize]
    [HttpPost("auth/logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var tokenId = HttpContext.User.TokenId();
        await db.PersonalAccessTokens.Where(t => t.Id == tokenId).ExecuteDeleteAsync(ct);
        return Ok(new { success = true, message = "Sesión cerrada exitosamente" });
    }

    [Authorize]
    [HttpPost("auth/logout-all")]
    public async Task<IActionResult> LogoutAll(CancellationToken ct)
    {
        var userId = HttpContext.User.UserId();
        await db.PersonalAccessTokens
            .Where(t => t.TokenableType == TokenService.TipoUsuario && t.TokenableId == userId)
            .ExecuteDeleteAsync(ct);
        return Ok(new { success = true, message = "Todas las sesiones cerradas exitosamente" });
    }

    [Authorize]
    [HttpPost("auth/check-permission")]
    public IActionResult CheckPermission([FromBody] CheckPermissionRequest? body)
    {
        if (string.IsNullOrWhiteSpace(body?.Permission))
        {
            return BadRequest(new { success = false, message = "Permiso no especificado" });
        }

        return Ok(new
        {
            success = true,
            has_permission = HttpContext.User.TienePermiso(body.Permission),
            permission = body.Permission,
        });
    }

    private async Task<IActionResult> UsuarioActual(CancellationToken ct)
    {
        var user = await CargarUsuarioAsync(HttpContext.User.UserId(), incluirPersonal: false, ct);
        return Ok(new { success = true, data = UsuarioDto.Desde(user!, incluirPersonal: false) });
    }

    private Task<User?> CargarUsuarioAsync(long id, bool incluirPersonal, CancellationToken ct)
    {
        IQueryable<User> query = db.Users.AsNoTracking()
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role!)
            .ThenInclude(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
            .AsSplitQuery();
        if (incluirPersonal) query = query.Include(u => u.Personal);
        return query.FirstOrDefaultAsync(u => u.Id == id, ct);
    }

    private static bool VerificarPassword(string password, string hash)
    {
        try
        {
            return BCrypt.Net.BCrypt.Verify(password, hash);
        }
        catch (BCrypt.Net.SaltParseException)
        {
            return false; // hash con formato no bcrypt
        }
    }
}
