using System.ComponentModel.DataAnnotations;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Insst.Api.Services;
using Insst.Api.Services.Directorio;
using Insst.Api.Services.Notificaciones;
using Insst.Api.Services.Salud;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using MimeKit;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Controllers;

[ApiController]
[Route("api/v1")]
public class AuthController(AppDbContext db, TokenService tokens, LimiteLogin limite, IOptions<OpcionesDirectorio> directorio,
    ILogger<AuthController> log) : ControllerBase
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

        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == body!.Email.Trim(), ct);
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
                error_code = "usuario_inactivo",
            });
        }

        // Los correos corporativos entran solo con su cuenta de Microsoft (salvo la cuenta de emergencia).
        if (CuentasUsuario.EsCorporativo(user.Email, directorio.Value.DominioCorporativo) && !user.Emergencia)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                success = false,
                message = "Con tu correo corporativo debes ingresar con el botón «Iniciar sesión con Microsoft».",
                error_code = "usar_microsoft",
            });
        }

        if (user.Emergencia) await AvisarCuentaDeEmergenciaAsync(user, ip, ct);

        var token = await tokens.CrearAsync(user, ct);
        var completo = await CargarUsuarioAsync(user.Id, incluirPersonal: true, ct);

        return Ok(new
        {
            success = true,
            data = new { user = UsuarioDto.Desde(completo!, incluirPersonal: true), token },
            message = "Login exitoso",
        });
    }

    /// <summary>Cambia la contraseña propia (obligatorio tras una contraseña temporal). Cierra las demás sesiones.</summary>
    [Authorize]
    [HttpPost("auth/cambiar-clave")]
    public async Task<IActionResult> CambiarClave([FromBody] CambiarClaveRequest? body, CancellationToken ct)
    {
        var user = await db.Users.FirstAsync(u => u.Id == HttpContext.User.UserId(), ct);
        var errores = new Dictionary<string, string[]>();
        if (string.IsNullOrEmpty(body?.Actual) || !VerificarPassword(body.Actual, user.Password))
            errores["actual"] = ["La contraseña actual no es correcta."];
        var nueva = body?.Nueva ?? "";
        if (nueva.Length < 8) errores["nueva"] = ["La contraseña nueva debe tener al menos 8 caracteres."];
        else if (System.Text.Encoding.UTF8.GetByteCount(nueva) > 72) errores["nueva"] = ["La contraseña nueva no debe superar 72 bytes."];
        else if (!nueva.Any(char.IsLetter) || !nueva.Any(char.IsDigit)) errores["nueva"] = ["La contraseña nueva debe tener letras y números."];
        else if (nueva == body?.Actual) errores["nueva"] = ["La contraseña nueva debe ser distinta de la actual."];
        if (errores.Count > 0) return UnprocessableEntity(new { success = false, message = errores.First().Value[0], errors = errores });

        user.Password = Privilegios.HashClave(nueva);
        user.DebeCambiarClave = false;
        await db.SaveChangesAsync(ct);
        var tokenActual = HttpContext.User.TokenId();
        await db.PersonalAccessTokens
            .Where(t => t.TokenableType == TokenService.TipoUsuario && t.TokenableId == user.Id && t.Id != tokenActual)
            .ExecuteDeleteAsync(ct);
        return Ok(new { success = true, message = "Contraseña actualizada" });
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

    /// <summary>La cuenta de emergencia queda en el registro y se avisa a los responsables del sistema.</summary>
    private async Task AvisarCuentaDeEmergenciaAsync(User user, string ip, CancellationToken ct)
    {
        log.LogWarning("Ingreso con la cuenta de emergencia {Email} desde {Ip}", user.Email, ip);
        try
        {
            var servicios = HttpContext.RequestServices;
            var envio = servicios.GetRequiredService<IEnvioCorreo>();
            if (!envio.Configurado) return;
            var para = await Destinatarios.ObtenerAsync(db, servicios.GetRequiredService<IOptions<OpcionesSalud>>().Value, ct);
            if (para.Count == 0) return;
            var correo = servicios.GetRequiredService<IOptions<OpcionesCorreo>>().Value;
            var m = new MimeMessage();
            m.From.Add(new MailboxAddress(correo.RemitenteNombre, correo.RemitenteEfectivo));
            foreach (var d in para) m.To.Add(MailboxAddress.Parse(d));
            m.Subject = "[Inspecciones SST] Se usó la cuenta de emergencia";
            var hora = EstadosHallazgo.Lima(DateTime.UtcNow).ToString("dd/MM/yyyy HH:mm");
            m.Body = new BodyBuilder
            {
                HtmlBody = "<p style=\"font-family:Arial,sans-serif\">Se ingresó con la cuenta de emergencia <b>"
                    + System.Net.WebUtility.HtmlEncode(user.Email) + $"</b> el {hora} (hora de Lima) desde {System.Net.WebUtility.HtmlEncode(ip)}.</p>"
                    + "<p style=\"font-family:Arial,sans-serif;color:#666\">Si no fuiste tú o no lo esperabas, cambia su contraseña de inmediato.</p>",
            }.ToMessageBody();
            await envio.EnviarAsync(m, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "No se pudo avisar el ingreso con la cuenta de emergencia");
        }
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
