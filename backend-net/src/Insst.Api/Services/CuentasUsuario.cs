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
        else if (existente is not null && existente.PersonalId is { } otroId)
        {
            var otro = await db.Personal.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(p => p.Id == otroId, ct);
            var ocupado = existente.Activo && otro is { Cesado: 0, DeletedAt: null };
            if (ocupado && !forzar) throw new ConflictoCorreo(existente, otro?.Name);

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
    public static async Task<string?> VincularExistenteAsync(AppDbContext db, Personal personal, string dominio, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(personal.CorreoEmpresa)) return null;
        var correo = Normalizar(personal.CorreoEmpresa);
        var usuario = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Email == correo, ct);
        if (usuario is null || usuario.PersonalId == personal.Id) return null;
        try
        {
            return (await VincularAsync(db, personal, correo, forzar: false, dominio, ct)).Accion;
        }
        catch (ConflictoCorreo)
        {
            return "correo_de_otra_persona";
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
