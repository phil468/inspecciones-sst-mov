using System.Security.Claims;
using System.Security.Cryptography;
using Insst.Api.Auth;
using Insst.Api.Controllers;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services.Notificaciones;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Services;

/// <summary>El correo ya es el usuario activo de otra persona vigente.</summary>
public sealed class ConflictoCorreo(User existente, string? personaActual) : Exception("El correo ya está asignado a otra persona.")
{
    public User Existente { get; } = existente;
    public string? PersonaActual { get; } = personaActual;
}

/// <summary>Lo que pasó al vincular un correo a una persona.</summary>
/// <param name="ClaveTemporal">Contraseña temporal generada (solo correos de otros dominios): hay que enviarla.</param>
/// <param name="Anterior">Usuario que tenía ese correo y quedó inactivo con su historial (traspaso al reemplazo).</param>
public sealed record ResultadoVinculo(User Usuario, string Accion, List<long> CorreoLiberadoEn, string? ClaveTemporal, User? Anterior);

/// <summary>Lo que pasó al cambiar el correo del usuario de una persona.</summary>
/// <param name="Pendiente">Pasó de correo corporativo a otro dominio: necesita que se le envíe una contraseña temporal.</param>
/// <param name="Anterior">Usuario inactivo o de un cesado que tenía ese correo y lo liberó.</param>
public sealed record ResultadoCambioCorreo(User Usuario, List<long> CorreoLiberadoEn, bool Pendiente, User? Anterior);

/// <summary>
/// Reglas de usuarios y personal:
/// - El usuario es el acceso; el personal, los datos del trabajador; se unen por users.personal_id.
/// - Un correo es de un solo usuario activo y de una sola ficha de personal.
/// - El correo del personal puede ser de cualquier dominio. En el formulario de usuarios, solo
///   administradores y supervisores crean usuarios de otros dominios.
/// - El nombre del usuario es el de su personal.
/// - Si el correo pasa al reemplazo de alguien, el usuario anterior queda inactivo con su historial
///   (guarda el correo en email_anterior) y el reemplazo recibe un usuario nuevo con ese correo.
/// - Los correos de otros dominios entran con contraseña: se genera una temporal que deben cambiar.
/// - El correo del usuario activo y el de su ficha son el mismo: si cambia en Usuarios o en Personal,
///   cambia en los dos (diciembre de 2026). Un usuario con historial no pasa a otra persona: se crea uno nuevo.
/// </summary>
public static class CuentasUsuario
{
    public const string DominioPorDefecto = "movitecnica.com.pe";

    public static string Normalizar(string correo) => correo.Trim().ToLowerInvariant();

    public static bool EsCorporativo(string? correo, string dominio = DominioPorDefecto) =>
        !string.IsNullOrWhiteSpace(correo)
        && correo.Trim().EndsWith("@" + dominio.TrimStart('@'), StringComparison.OrdinalIgnoreCase);

    /// <summary>Administradores y supervisores pueden registrar correos de otros dominios.</summary>
    public static bool PuedeOtrosDominios(ClaimsPrincipal actor) =>
        actor.FindAll(ClaimTypes.Role).Any(r => r.Value is Privilegios.RolAdministrador or "Supervisor");

    /// <summary>Mensaje de error si el actor no puede usar ese correo; null si puede.</summary>
    public static string? ValidarDominio(string correo, ClaimsPrincipal actor, string dominio = DominioPorDefecto) =>
        EsCorporativo(correo, dominio) || PuedeOtrosDominios(actor)
            ? null
            : $"Solo se aceptan correos @{dominio.TrimStart('@')}. Un administrador o supervisor puede registrar otros.";

    /// <summary>
    /// Deja el correo en la ficha y en su usuario (lo crea si no existe). Lanza <see cref="ConflictoCorreo"/>
    /// si el correo es del usuario activo de otra persona vigente y no se pidió <paramref name="forzar"/>.
    /// </summary>
    public static async Task<ResultadoVinculo> VincularAsync(AppDbContext db, Personal personal, string correo, bool forzar,
        string dominio, CancellationToken ct)
    {
        correo = Normalizar(correo);
        var ahora = DateTime.UtcNow;
        var existente = await db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.Email == correo, ct);
        var propio = await db.Users.Include(u => u.UserRoles)
            .Where(u => u.PersonalId == personal.Id).OrderByDescending(u => u.Activo).ThenByDescending(u => u.Id)
            .FirstOrDefaultAsync(ct);
        User? anterior = null;
        User usuario;
        string accion;

        if (existente is not null && existente.PersonalId == personal.Id)
        {
            usuario = existente;
            accion = "ya_vinculado";
        }
        else if (existente is not null && existente.PersonalId is not null)
        {
            var (ocupado, persona) = await OcupacionAsync(db, existente, ct);
            if (ocupado && !forzar) throw new ConflictoCorreo(existente, persona);

            // Traspaso: el usuario anterior conserva su historial, inactivo y con otro correo.
            anterior = existente;
            Liberar(existente, ahora);
            await db.SaveChangesAsync(ct); // libera el correo antes de dárselo a otro (índice único)
            usuario = await DarCorreoAsync(db, personal, propio, correo, ct);
            accion = "reasignado";
        }
        else if (existente is not null)
        {
            // Cuenta sin personal (creada a mano): se vincula. Si la persona tenía otra cuenta, queda inactiva.
            if (propio is not null && propio.Id != existente.Id && propio.Activo)
            {
                propio.Activo = false;
                propio.InactivadoAt = ahora;
            }
            existente.PersonalId = personal.Id;
            usuario = existente;
            accion = "usuario_vinculado";
        }
        else
        {
            usuario = await DarCorreoAsync(db, personal, propio, correo, ct);
            accion = propio is null ? "usuario_creado" : "correo_actualizado";
        }

        usuario.Name = Truncar(personal.Name, 255) ?? usuario.Name;
        if (personal.Cesado == 0 && personal.DeletedAt is null)
        {
            usuario.Activo = true;
            usuario.InactivadoAt = null;
        }

        // Correos de otros dominios: entran con contraseña temporal (los corporativos, con Microsoft).
        string? clave = null;
        if (!EsCorporativo(correo, dominio) && (accion is "usuario_creado" or "reasignado" or "correo_actualizado"))
        {
            clave = ClaveTemporal();
            usuario.Password = Privilegios.HashClave(clave);
            usuario.DebeCambiarClave = true;
        }

        var liberadas = await db.Personal.Where(p => p.Id != personal.Id && p.CorreoEmpresa == correo).ToListAsync(ct);
        foreach (var p in liberadas) p.CorreoEmpresa = null;
        personal.CorreoEmpresa = correo;
        await db.SaveChangesAsync(ct);
        return new ResultadoVinculo(usuario, accion, liberadas.Select(p => p.Id).ToList(), clave, anterior);
    }

    /// <summary>
    /// Si el correo de <paramref name="existente"/> está en uso: es su usuario activo y su persona sigue
    /// vigente (o es una cuenta activa sin personal). Si no, el correo puede pasar a otra persona.
    /// </summary>
    public static async Task<(bool Ocupado, string? Persona)> OcupacionAsync(AppDbContext db, User existente, CancellationToken ct)
    {
        if (existente.PersonalId is not { } otroId) return (existente.Activo, null);
        var otro = await db.Personal.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(p => p.Id == otroId, ct);
        return (existente.Activo && otro is { Cesado: 0, DeletedAt: null }, otro?.Name);
    }

    /// <summary>
    /// Cambia el correo de acceso del usuario de una persona y el de su ficha, sin crear otro usuario: conserva
    /// su contraseña, roles e historial. Si el correo era de un usuario inactivo o de un cesado, ese usuario lo
    /// libera (y conserva su historial). Lanza <see cref="ConflictoCorreo"/> si es de alguien en uso.
    /// Al pasar de correo corporativo a otro dominio la cuenta queda pendiente: necesita una contraseña temporal.
    /// No guarda: lo hace el llamador.
    /// </summary>
    public static async Task<ResultadoCambioCorreo> CambiarCorreoAsync(AppDbContext db, User usuario, Personal personal, string correo,
        string dominio, CancellationToken ct)
    {
        correo = Normalizar(correo);
        User? anterior = null;
        var pendiente = false;
        if (!string.Equals(usuario.Email, correo, StringComparison.OrdinalIgnoreCase))
        {
            var otro = await db.Users.FirstOrDefaultAsync(u => u.Email == correo && u.Id != usuario.Id, ct);
            if (otro is not null)
            {
                var (ocupado, persona) = await OcupacionAsync(db, otro, ct);
                if (ocupado) throw new ConflictoCorreo(otro, persona);
                Liberar(otro, DateTime.UtcNow);
                await db.SaveChangesAsync(ct); // libera el correo antes de dárselo a otro (índice único)
                anterior = otro;
            }
            var eraCorporativo = EsCorporativo(usuario.Email, dominio);
            usuario.Email = correo;
            usuario.MicrosoftId = null; // otro correo: se vuelve a vincular al entrar con Microsoft
            if (EsCorporativo(correo, dominio))
            {
                if (!usuario.Emergencia) usuario.DebeCambiarClave = false; // entra con Microsoft
            }
            else if (eraCorporativo)
            {
                // Nunca tuvo contraseña propia: queda pendiente hasta que se le envíe una temporal.
                usuario.Password = CuentasInspector.ClaveAleatoria();
                usuario.DebeCambiarClave = true;
                pendiente = true;
            }
        }
        var liberadas = await CopiarCorreoAFichaAsync(db, personal, correo, ct);
        return new ResultadoCambioCorreo(usuario, liberadas, pendiente, anterior);
    }

    /// <summary>
    /// La ficha toma el correo de su usuario y las demás fichas que lo tenían lo pierden (un correo avisa a
    /// una sola persona). No guarda: lo hace el llamador.
    /// </summary>
    public static async Task<List<long>> CopiarCorreoAFichaAsync(AppDbContext db, Personal ficha, string correo, CancellationToken ct)
    {
        correo = Normalizar(correo);
        var otras = await db.Personal.Where(p => p.Id != ficha.Id && p.CorreoEmpresa == correo).ToListAsync(ct);
        foreach (var p in otras) p.CorreoEmpresa = null;
        ficha.CorreoEmpresa = correo;
        return otras.Select(p => p.Id).ToList();
    }

    /// <summary>
    /// El usuario ya se usó: creó inspecciones o registros, aparece en la auditoría, guardó una firma o
    /// inició sesión. Pasarlo a otra persona le atribuiría ese historial.
    /// </summary>
    public static async Task<bool> TieneHistorialAsync(AppDbContext db, long userId, CancellationToken ct) =>
        await db.Inspecciones.IgnoreQueryFilters().AnyAsync(i => i.UserId == userId, ct)
        || await db.AuditoriaInspecciones.AnyAsync(a => a.UserId == userId, ct)
        || await db.Registros.IgnoreQueryFilters().AnyAsync(r => r.UserId == userId, ct)
        || await db.FirmasGuardadas.AnyAsync(f => f.UserId == userId, ct)
        || await db.PersonalAccessTokens.AnyAsync(t => t.TokenableType == TokenService.TipoUsuario && t.TokenableId == userId, ct);

    /// <summary>
    /// Pasa el correo (y los roles) de un usuario con historial a otra persona: el usuario actual se queda
    /// con su persona y su historial, inactivo, y se crea uno nuevo para <paramref name="ficha"/>.
    /// Devuelve el usuario nuevo (sin guardar) y la contraseña temporal si su correo no es corporativo.
    /// Guarda al liberar el correo (índice único): conviene llamarlo dentro de una transacción.
    /// </summary>
    public static async Task<(User Nuevo, string? ClaveTemporal)> TraspasarAsync(AppDbContext db, User actual, Personal ficha,
        IEnumerable<long> roles, string dominio, CancellationToken ct)
    {
        var correo = actual.Email;
        Liberar(actual, DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        var nuevo = new User
        {
            Email = correo, Name = Truncar(ficha.Name, 255) ?? correo, PersonalId = ficha.Id, Activo = true,
            Password = CuentasInspector.ClaveAleatoria(),
        };
        foreach (var r in roles.Distinct()) nuevo.UserRoles.Add(new UserRole { RoleId = r });
        string? clave = null;
        if (!EsCorporativo(correo, dominio))
        {
            clave = ClaveTemporal();
            nuevo.Password = Privilegios.HashClave(clave);
            nuevo.DebeCambiarClave = true;
        }
        db.Users.Add(nuevo);
        return (nuevo, clave);
    }

    /// <summary>El usuario propio de la persona recibe el correo; si no tiene, se crea (rol según sea inspector).</summary>
    private static async Task<User> DarCorreoAsync(AppDbContext db, Personal personal, User? propio, string correo, CancellationToken ct)
    {
        if (propio is not null)
        {
            propio.Email = correo;
            propio.MicrosoftId = null; // otro correo: se vuelve a vincular al entrar con Microsoft
            return propio;
        }
        var rol = await db.Roles.FirstOrDefaultAsync(r => r.Name == (personal.Inspector ? "Operador" : "Personal"), ct);
        var nuevo = new User
        {
            Email = correo, Name = Truncar(personal.Name, 255) ?? correo, PersonalId = personal.Id, Activo = true,
            Password = CuentasInspector.ClaveAleatoria(),
        };
        if (rol is not null) nuevo.UserRoles.Add(new UserRole { RoleId = rol.Id });
        db.Users.Add(nuevo);
        return nuevo;
    }

    /// <summary>Saca el correo de un usuario para dárselo a otro: queda inactivo y con su historial.</summary>
    public static void Liberar(User usuario, DateTime ahora)
    {
        usuario.EmailAnterior = usuario.Email;
        usuario.Email = $"{usuario.Email}#liberado-{usuario.Id}";
        usuario.Activo = false;
        usuario.InactivadoAt ??= ahora;
        usuario.MicrosoftId = null;
    }

    /// <summary>Tras guardar una ficha: si ya existe un usuario libre con su correo, se vincula y toma su nombre.</summary>
    /// <returns>La acción (null si no había nada que vincular) y el usuario anterior si hubo traspaso.</returns>
    public static async Task<(string? Accion, User? Anterior)> VincularExistenteAsync(AppDbContext db, Personal personal, string dominio,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(personal.CorreoEmpresa)) return (null, null);
        var correo = Normalizar(personal.CorreoEmpresa);
        var usuario = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == correo, ct);
        if (usuario is null || usuario.PersonalId == personal.Id) return (null, null);
        try
        {
            var r = await VincularAsync(db, personal, correo, forzar: false, dominio, ct);
            return (r.Accion, r.Anterior);
        }
        catch (ConflictoCorreo)
        {
            return ("correo_de_otra_persona", null);
        }
    }

    /// <summary>El nombre de los usuarios de una persona sigue al de su ficha.</summary>
    public static async Task SincronizarNombreAsync(AppDbContext db, Personal personal, CancellationToken ct)
    {
        var nombre = Truncar(personal.Name, 255);
        if (string.IsNullOrEmpty(nombre)) return;
        await db.Users.Where(u => u.PersonalId == personal.Id && u.Name != nombre)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Name, nombre), ct);
    }

    /// <summary>
    /// Personal que cesa: sus usuarios activos quedan inactivos. Las sesiones no se borran: el usuario ya
    /// no puede usar la app, pero su teléfono aún puede subir lo que registró antes (ver TokenAuthenticationHandler).
    /// </summary>
    public static async Task<List<long>> InactivarDePersonalAsync(AppDbContext db, IReadOnlyCollection<long> personalIds,
        IAvisosEnVivo? avisos, CancellationToken ct)
    {
        if (personalIds.Count == 0) return [];
        var ahora = DateTime.UtcNow;
        var usuarios = await db.Users.Where(u => u.Activo && u.PersonalId != null && personalIds.Contains(u.PersonalId.Value)).ToListAsync(ct);
        foreach (var u in usuarios)
        {
            u.Activo = false;
            u.InactivadoAt = ahora;
        }
        if (usuarios.Count > 0) await db.SaveChangesAsync(ct);
        if (avisos is not null)
            foreach (var u in usuarios) await avisos.RevisarSesionAsync(u.Id);
        return usuarios.Select(u => u.Id).ToList();
    }

    /// <summary>10 caracteres sin los que se confunden (0/O, 1/l/I).</summary>
    public static string ClaveTemporal()
    {
        const string letras = "ABCDEFGHJKMNPQRSTUVWXYZabcdefghjkmnpqrstuvwxyz23456789";
        return string.Concat(Enumerable.Range(0, 10).Select(_ => letras[RandomNumberGenerator.GetInt32(letras.Length)]));
    }

    /// <summary>
    /// Envía la contraseña temporal a su correo. Devuelve false si no se pudo (queda en el registro).
    /// <paramref name="reenvio"/>: un administrador generó una nueva (cambia el texto del correo).
    /// </summary>
    public static async Task<bool> EnviarClaveTemporalAsync(IEnvioCorreo envio, OpcionesCorreo opciones, User usuario, string clave,
        string urlApp, ILogger log, CancellationToken ct, bool reenvio = false)
    {
        if (!envio.Configurado)
        {
            log.LogWarning("No se envió la contraseña temporal del usuario {UserId}: el correo no está configurado", usuario.Id);
            return false;
        }
        try
        {
            var m = PlantillaCorreo.CrearAcceso(usuario.Email, usuario.Name, usuario.Email, clave, urlApp, reenvio,
                opciones.RemitenteEfectivo, opciones.RemitenteNombre);
            await envio.EnviarAsync(m, ct);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning(e, "No se pudo enviar la contraseña temporal del usuario {UserId}", usuario.Id);
            return false;
        }
    }

    private static string? Truncar(string? texto, int max) =>
        string.IsNullOrWhiteSpace(texto) ? null : texto.Length > max ? texto[..max] : texto.Trim();
}
