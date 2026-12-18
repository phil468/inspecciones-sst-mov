using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Insst.Api.Services;
using Insst.Api.Services.Entra;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;

namespace Insst.Api.Controllers;

/// <summary>
/// Inicio de sesión con Microsoft. Mismas rutas y respuestas que Laravel (Socialite), para que la
/// app funcione sin cambios: auth/microsoft da la dirección de Microsoft, auth/microsoft/callback
/// recibe la respuesta y vuelve a la app con una clave de un solo uso, y auth/session cambia esa
/// clave por el usuario y su token.
///
/// Corregido respecto a Laravel:
/// - Se valida el state (Laravel usaba Socialite "stateless" y aceptaba cualquier respuesta, lo que
///   permitía iniciar la sesión de otra persona en el navegador de la víctima), con PKCE y nonce.
/// - Solo se aceptan cuentas del tenant de la empresa. Laravel usaba "common": cualquier cuenta de
///   Microsoft podía entrar, y al buscar por correo podía quedarse con una cuenta existente.
/// - Una cuenta ya vinculada a otra identidad de Microsoft no se vuelve a vincular.
/// - returnUrl no acepta "//otro-sitio" (Laravel lo aceptaba como ruta relativa).
/// - Crear cuentas nuevas se puede apagar o limitar por dominio.
/// </summary>
[ApiController]
[Route("api/v1/auth")]
[EnableRateLimiting(LimiteMicrosoft)]
public class MicrosoftController(
    AppDbContext db,
    TokenService tokens,
    IDistributedCache cache,
    IClienteMicrosoft cliente,
    IOptions<OpcionesMicrosoft> opciones,
    IConfiguration config,
    ILogger<MicrosoftController> log) : ControllerBase
{
    public const string LimiteMicrosoft = "microsoft";
    private const string RolPorDefecto = "Personal";
    private static readonly TimeSpan VidaState = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan VidaSesion = TimeSpan.FromMinutes(5);

    private readonly OpcionesMicrosoft _o = opciones.Value;

    /// <summary>
    /// Enlace propio de la app Android (registrado en su AndroidManifest): al terminar el ingreso desde
    /// la app, Microsoft vuelve a la app y no a la web. Es fijo: el cliente no elige el destino.
    /// La app de pruebas usa el suyo (pe.movitecnica.inspeccionessst.pruebas://) para no abrir la de producción.
    /// </summary>
    public const string EnlaceApp = "pe.movitecnica.inspeccionessst://";

    public static string EnlaceAppDe(string? entorno) =>
        entorno is null ? EnlaceApp : $"pe.movitecnica.inspeccionessst.{entorno.ToLowerInvariant()}://";

    /// <param name="Android">El ingreso empezó en la app Android: se vuelve a ella con <see cref="EnlaceApp"/>.</param>
    private record DatosState(string Verificador, string Nonce, string? ReturnUrl, bool Android = false);
    private record DatosSesion(long UserId, string Token);

    [HttpGet("microsoft")]
    public async Task<IActionResult> Redirigir([FromQuery] string? returnUrl, [FromQuery] string? app, CancellationToken ct)
    {
        if (!_o.Configurado) return NoConfigurado();

        var state = Base64Url.Aleatorio();
        var nonce = Base64Url.Aleatorio();
        var verificador = Base64Url.Aleatorio();
        var desafio = Base64Url.Codificar(SHA256.HashData(Encoding.ASCII.GetBytes(verificador)));

        var android = string.Equals(app, "android", StringComparison.OrdinalIgnoreCase);
        await Guardar("ms_state:" + state, new DatosState(verificador, nonce, ReturnUrlSegura(returnUrl), android), VidaState, ct);
        return Ok(new { success = true, redirect_url = cliente.UrlAutorizacion(state, nonce, desafio) });
    }

    [HttpGet("microsoft/callback")]
    public async Task<IActionResult> Callback([FromQuery] string? code, [FromQuery] string? state,
        [FromQuery] string? error, CancellationToken ct)
    {
        if (!_o.Configurado) return NoConfigurado();

        // El state es de un solo uso: se borra aunque la respuesta traiga un error.
        var datos = string.IsNullOrEmpty(state) ? null : await Sacar<DatosState>("ms_state:" + state, ct);
        if (datos is null)
        {
            log.LogWarning("Callback de Microsoft con state desconocido o vencido.");
            return VolverConError("error_autenticacion");
        }
        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code))
        {
            log.LogInformation("Microsoft no completó el inicio de sesión ({Error}).", error ?? "sin código");
            return VolverConError("error_autenticacion", datos.Android);
        }

        IdentidadMicrosoft identidad;
        try
        {
            identidad = await cliente.CanjearCodigoAsync(code, datos.Verificador, datos.Nonce, ct);
        }
        catch (Exception e) when (e is ErrorMicrosoft or HttpRequestException or TaskCanceledException or JsonException)
        {
            log.LogWarning("No se pudo validar la respuesta de Microsoft: {Motivo}", e.Message);
            return VolverConError("error_autenticacion", datos.Android);
        }

        var (user, motivo) = await ResolverUsuarioAsync(identidad, ct);
        if (user is null) return VolverConError(motivo!, datos.Android);
        if (!user.Activo) return VolverConError("usuario_inactivo", datos.Android);

        var token = await tokens.CrearAsync(user, ct);
        var clave = Base64Url.Aleatorio();
        await Guardar("ms_sesion:" + clave, new DatosSesion(user.Id, token), VidaSesion, ct);

        var destino = $"{Origen(datos.Android)}auth/callback?session={Uri.EscapeDataString(clave)}";
        if (datos.ReturnUrl is not null) destino += "&returnUrl=" + Uri.EscapeDataString(datos.ReturnUrl);
        return Redirect(destino);
    }

    [HttpGet("session")]
    public async Task<IActionResult> Sesion([FromQuery] string? session, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(session))
            return BadRequest(new { success = false, message = "Session key requerida" });

        var datos = await Sacar<DatosSesion>("ms_sesion:" + session, ct);
        if (datos is null) return NotFound(new { success = false, message = "Sesión expirada o inválida" });

        var user = await db.Users.AsNoTracking()
            .Include(u => u.UserRoles).ThenInclude(ur => ur.Role).ThenInclude(r => r!.RolePermissions).ThenInclude(rp => rp.Permission)
            .AsSplitQuery().FirstOrDefaultAsync(u => u.Id == datos.UserId, ct);
        if (user is null) return NotFound(new { success = false, message = "Usuario no encontrado" });

        return Ok(new { success = true, data = new { user = UsuarioDto.Desde(user, incluirPersonal: false), token = datos.Token } });
    }

    /// <summary>
    /// Busca por microsoft_id y luego por correo, como Laravel. Devuelve el motivo para la app si no
    /// se permite entrar.
    /// </summary>
    private async Task<(User? User, string? Motivo)> ResolverUsuarioAsync(IdentidadMicrosoft id, CancellationToken ct)
    {
        var user = await db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.MicrosoftId == id.Oid, ct);
        if (user is null && id.Email is not null)
            user = await db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.Email == id.Email, ct);

        // El correo pasó al reemplazo de alguien que cesó: el usuario del anterior se queda con su historial
        // y el reemplazo recibe uno nuevo (antes se le rechazaba porque ese usuario tenía la cuenta de Microsoft
        // del anterior).
        if (user is not null && await TraspasoPorCeseAsync(user, id, ct) is { } reemplazo) user = reemplazo;
        else if (user is not null && user.MicrosoftId is not null && user.MicrosoftId != id.Oid)
        {
            log.LogWarning("El usuario {UserId} ya está vinculado a otra cuenta de Microsoft.", user.Id);
            return (null, "cuenta_no_autorizada");
        }

        Personal? ficha = null;
        if (user is null)
        {
            // Solo entra quien ya está en el personal con ese correo: se le crea su usuario y se vincula.
            if (!_o.CrearUsuarios || id.Email is null || !DominioPermitido(id.Email)) return (null, "cuenta_no_autorizada");
            var correo = id.Email.Trim().ToLowerInvariant();
            ficha = await db.Personal.Where(p => p.CorreoEmpresa == correo && p.Cesado == 0).OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
            if (ficha is null)
            {
                log.LogInformation("Ingreso con Microsoft rechazado: {Email} no está en el personal.", correo);
                return (null, "sin_personal");
            }
            var rolInicial = await db.Roles.FirstOrDefaultAsync(r => r.Name == (ficha.Inspector ? "Operador" : RolPorDefecto), ct);
            user = new User
            {
                Email = correo, Name = ficha.Name ?? id.Nombre ?? correo, Activo = true, PersonalId = ficha.Id,
                Password = Privilegios.HashClave(Base64Url.Aleatorio(30)),
            };
            if (rolInicial is not null) user.UserRoles.Add(new UserRole { RoleId = rolInicial.Id });
            db.Users.Add(user);
        }

        user.MicrosoftId = id.Oid;
        // El nombre es el de su ficha de personal; sin ficha, el de Microsoft.
        var nombreFicha = user.PersonalId is { } pid
            ? await db.Personal.IgnoreQueryFilters().Where(p => p.Id == pid).Select(p => p.Name).FirstOrDefaultAsync(ct)
            : null;
        var nombre = !string.IsNullOrWhiteSpace(nombreFicha) ? nombreFicha : id.Nombre;
        if (!string.IsNullOrWhiteSpace(nombre)) user.Name = nombre.Length > 255 ? nombre[..255] : nombre;
        if (user.UserRoles.Count == 0 && await db.Roles.FirstOrDefaultAsync(r => r.Name == RolPorDefecto, ct) is { } rol)
            user.UserRoles.Add(new UserRole { RoleId = rol.Id });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Dos inicios de sesión a la vez para la misma persona: el otro ya creó o vinculó la cuenta.
            db.ChangeTracker.Clear();
            user = await db.Users.FirstOrDefaultAsync(u => u.MicrosoftId == id.Oid, ct);
            if (user is null) return (null, "error_autenticacion");
        }
        return (user, null);
    }

    /// <summary>
    /// Usuario inactivo de una persona cesada (o eliminada) cuyo correo tiene ahora una ficha vigente: se hace
    /// el mismo traspaso que al dar acceso desde Personal y se devuelve el usuario nuevo. Null si no aplica.
    /// </summary>
    private async Task<User?> TraspasoPorCeseAsync(User user, IdentidadMicrosoft id, CancellationToken ct)
    {
        if (user.Activo || user.PersonalId is not { } anteriorId || id.Email is null) return null;
        var correo = CuentasUsuario.Normalizar(id.Email);
        if (!string.Equals(user.Email, correo, StringComparison.OrdinalIgnoreCase) || !_o.CrearUsuarios || !DominioPermitido(correo)) return null;
        var cesado = await db.Personal.IgnoreQueryFilters().AnyAsync(p => p.Id == anteriorId && (p.Cesado == 1 || p.DeletedAt != null), ct);
        if (!cesado) return null;
        var ficha = await db.Personal.Where(p => p.CorreoEmpresa == correo && p.Cesado == 0 && p.Id != anteriorId)
            .OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        if (ficha is null) return null;

        var dominio = HttpContext.RequestServices.GetRequiredService<IOptions<Services.Directorio.OpcionesDirectorio>>().Value.DominioCorporativo;
        try
        {
            var r = await CuentasUsuario.VincularAsync(db, ficha, correo, forzar: false, dominio, ct);
            if (r.ClaveTemporal is not null)
            {
                // Entra con Microsoft: la contraseña temporal no se envía ni se usa.
                r.Usuario.Password = CuentasInspector.ClaveAleatoria();
                r.Usuario.DebeCambiarClave = false;
            }
            log.LogInformation("Ingreso con Microsoft: el correo del usuario {Anterior} (personal cesado {Cesado}) pasó al usuario {Nuevo} (personal {Ficha}).",
                user.Id, anteriorId, r.Usuario.Id, ficha.Id);
            return r.Usuario;
        }
        catch (ConflictoCorreo)
        {
            return null;
        }
    }

    private bool DominioPermitido(string email)
    {
        if (_o.DominiosPermitidos.Length == 0) return true;
        var dominio = email[(email.LastIndexOf('@') + 1)..];
        return _o.DominiosPermitidos.Any(d => string.Equals(d.Trim().TrimStart('@'), dominio, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Solo rutas de la app ("/x", no "//x" ni "/\x") o direcciones del mismo host que la app.</summary>
    private string? ReturnUrlSegura(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > 2000) return null;
        if (url.StartsWith('/')) return url.Length > 1 && (url[1] == '/' || url[1] == '\\') ? null : url;
        return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https"
            && Uri.TryCreate(_o.FrontendUrl, UriKind.Absolute, out var app)
            && string.Equals(u.Host, app.Host, StringComparison.OrdinalIgnoreCase)
            ? url : null;
    }

    /// <summary>A dónde se vuelve: la app Android o la web (siempre termina en "/").</summary>
    private string Origen(bool android) =>
        android ? EnlaceAppDe(Services.Notificaciones.EntornoApp.Nombre(config)) : _o.FrontendUrl.TrimEnd('/') + "/";

    private RedirectResult VolverConError(string codigo, bool android = false) =>
        Redirect($"{Origen(android)}login?error={codigo}");

    private ObjectResult NoConfigurado() => StatusCode(StatusCodes.Status501NotImplemented, new
    {
        success = false,
        message = "El inicio de sesión con Microsoft no está configurado en este servidor.",
    });

    private Task Guardar<T>(string clave, T valor, TimeSpan vida, CancellationToken ct) =>
        cache.SetStringAsync(clave, JsonSerializer.Serialize(valor),
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = vida }, ct);

    private async Task<T?> Sacar<T>(string clave, CancellationToken ct) where T : class
    {
        var texto = await cache.GetStringAsync(clave, ct);
        if (texto is null) return null;
        await cache.RemoveAsync(clave, ct);
        return JsonSerializer.Deserialize<T>(texto);
    }
}
