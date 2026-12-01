using Insst.Api.Data;
using Insst.Api.Services.Directorio;
using Insst.Api.Services.Entra;
using Insst.Api.Services.Notificaciones;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Insst.Api.Services.Salud;

/// <summary>Monitoreo de salud (sección "Salud").</summary>
public class OpcionesSalud
{
    public const string Seccion = "Salud";

    /// <summary>Días antes del vencimiento de un secreto en que empieza a avisar.</summary>
    public int DiasAviso { get; set; } = 30;

    /// <summary>Cada cuántas horas revisa (0 lo apaga).</summary>
    public int HorasEntreRevisiones { get; set; } = 12;

    /// <summary>Correos que reciben los avisos. Vacío: los usuarios activos con el rol Administrador.</summary>
    public string[] Destinatarios { get; set; } = [];

    /// <summary>Horas mínimas entre dos avisos iguales (mismo problema, mismo estado).</summary>
    public int HorasEntreAvisosIguales { get; set; } = 24;

    /// <summary>Hora de Lima (0-23) del reporte diario de sincronizaciones y salud. -1 lo apaga.</summary>
    public int HoraReporteDiario { get; set; } = 7;
}

/// <summary>Estado: ok | advertencia | error | sin_configurar.</summary>
public record ChequeoSalud(string clave, string nombre, string estado, string detalle, DateOnly? vence_el = null, int? dias_restantes = null)
{
    public bool HayProblema => estado is "advertencia" or "error";
}

/// <summary>
/// Revisa lo que puede dejar de funcionar sin que nadie toque la app: los secretos de Microsoft
/// (envío de correos y login), que vencen; el directorio del .31; y la cola de correos.
/// </summary>
public class RevisionSalud(
    IOptions<OpcionesCorreo> correo, IOptions<OpcionesMicrosoft> microsoft, IOptions<OpcionesSalud> salud,
    TokensMicrosoft tokens, DirectorioPersonal directorio, AppDbContext db)
{
    public async Task<IReadOnlyList<ChequeoSalud>> RevisarAsync(CancellationToken ct)
    {
        var lista = new List<ChequeoSalud>
        {
            await CorreoAsync(ct),
            await LoginMicrosoftAsync(ct),
            await DirectorioAsync(ct),
            await ColaCorreosAsync(ct),
            await UsuariosDeCesadosAsync(ct),
        };
        return lista;
    }

    /// <summary>Un usuario activo cuyo personal está cesado no debería existir (la tarea de cesados lo inactiva).</summary>
    private async Task<ChequeoSalud> UsuariosDeCesadosAsync(CancellationToken ct)
    {
        const string clave = "usuarios_cesados", nombre = "Usuarios de personal cesado";
        var cantidad = await db.Users.CountAsync(u => u.Activo && u.Personal != null && u.Personal.Cesado == 1, ct);
        return cantidad == 0
            ? new(clave, nombre, "ok", "Ningún usuario activo tiene su personal cesado.")
            : new(clave, nombre, "advertencia", $"{cantidad} usuario(s) activo(s) con su personal cesado: revisa Usuarios o espera la tarea de cesados.");
    }

    private async Task<ChequeoSalud> CorreoAsync(CancellationToken ct)
    {
        const string clave = "correo", nombre = "Envío de correos";
        var g = correo.Value.Graph;
        if (!g.Configurado)
        {
            return correo.Value.Configurado
                ? new(clave, nombre, "ok", $"Por SMTP ({correo.Value.Host}).")
                : new(clave, nombre, "advertencia", "Sin configurar: los avisos quedan en cola y no se envían (Correo:Graph o Correo:Host).");
        }

        var (estadoToken, detalleToken) = await ProbarCredencialAsync(new CredencialApp(g.TenantId, g.ClientId, g.ClientSecret), requiereRol: "Mail.Send", ct);
        return Combinar(clave, nombre, estadoToken, detalleToken ?? $"Microsoft Graph, desde {g.Remitente}.", g.SecretoVenceEl, "Correo:Graph:SecretoVenceEl");
    }

    private async Task<ChequeoSalud> LoginMicrosoftAsync(CancellationToken ct)
    {
        const string clave = "login_microsoft", nombre = "Inicio de sesión con Microsoft";
        var m = microsoft.Value;
        if (!m.Configurado) return new(clave, nombre, "sin_configurar", "No está activado (sección Microsoft).");
        var (estado, detalle) = await ProbarCredencialAsync(new CredencialApp(m.TenantId, m.ClientId, m.ClientSecret), requiereRol: null, ct);
        return Combinar(clave, nombre, estado, detalle ?? "Credenciales válidas.", m.SecretoVenceEl, "Microsoft:SecretoVenceEl");
    }

    private async Task<ChequeoSalud> DirectorioAsync(CancellationToken ct)
    {
        const string clave = "directorio", nombre = "Directorio de personal (.31)";
        if (!directorio.Configurado) return new(clave, nombre, "sin_configurar", "Sin conexión configurada (Directorio:Conexion).");
        try
        {
            var datos = await directorio.ObtenerAsync(ct);
            var antiguedad = DateTime.UtcNow - datos.LeidaEn;
            return antiguedad > TimeSpan.FromHours(2)
                ? new(clave, nombre, "advertencia", $"No se puede leer el .31: se usa una copia de hace {(int)antiguedad.TotalHours} horas.")
                : new(clave, nombre, "ok", $"{datos.Vigentes.Count} personas vigentes.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return new(clave, nombre, "error", $"No se puede leer el directorio: {e.Message}");
        }
    }

    private async Task<ChequeoSalud> ColaCorreosAsync(CancellationToken ct)
    {
        const string clave = "cola_correos", nombre = "Cola de correos";
        var hace1h = DateTime.UtcNow.AddHours(-1);
        var hace24h = DateTime.UtcNow.AddHours(-24);
        var atascados = await db.NotificationLogs.CountAsync(l => l.Canal == "email"
            && (l.Estado == "queued" || l.Estado == "retrying") && l.CreatedAt < hace1h, ct);
        // Solo los que se intentaron enviar: "sin correo" u otros datos faltantes no son un problema del envío.
        var fallidos = await db.NotificationLogs.CountAsync(l => l.Canal == "email" && l.Estado == "error" && l.Intentos > 0 && l.CreatedAt >= hace24h, ct);
        if (atascados > 0)
            return new(clave, nombre, "advertencia", $"{atascados} correos llevan más de 1 hora sin enviarse.");
        if (fallidos > 0)
            return new(clave, nombre, "advertencia", $"{fallidos} correos fallaron en las últimas 24 horas.");
        return new(clave, nombre, "ok", "Sin correos atascados ni fallidos en las últimas 24 horas.");
    }

    /// <summary>Pide un token sin usar el guardado: así se nota enseguida un secreto vencido o revocado.</summary>
    private async Task<(string Estado, string? Detalle)> ProbarCredencialAsync(CredencialApp c, string? requiereRol, CancellationToken ct)
    {
        try
        {
            var token = await tokens.ObtenerAsync(c, ct, sinCache: true);
            if (requiereRol is not null && !TokensMicrosoft.Roles(token).Contains(requiereRol))
                return ("error", $"La app no tiene el permiso {requiereRol} de aplicación con consentimiento de administrador.");
            return ("ok", null);
        }
        catch (ErrorCredencial e) { return ("error", e.Message); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return ("advertencia", $"No se pudo comprobar (sin respuesta de Microsoft): {e.Message}");
        }
    }

    /// <summary>Junta el resultado de la prueba del secreto con su fecha de vencimiento.</summary>
    private ChequeoSalud Combinar(string clave, string nombre, string estadoToken, string detalleToken, string? textoFecha, string campoFecha)
    {
        var fechaValida = Fecha(textoFecha, out var venceEl);
        if (estadoToken == "error") return new(clave, nombre, "error", detalleToken, venceEl, Dias(venceEl));
        if (!fechaValida)
            return new(clave, nombre, "advertencia",
                $"{detalleToken} {campoFecha} no es una fecha válida (\"{textoFecha}\"): escríbela como AAAA-MM-DD, por ejemplo 2027-05-18.");
        if (venceEl is null)
            return new(clave, nombre, "advertencia", $"{detalleToken} Falta registrar la fecha de vencimiento del secreto ({campoFecha}).");

        var dias = Dias(venceEl)!.Value;
        var fecha = venceEl.Value.ToString("dd/MM/yyyy");
        if (dias < 0) return new(clave, nombre, "error", $"El secreto venció el {fecha}.", venceEl, dias);
        if (dias <= salud.Value.DiasAviso)
            return new(clave, nombre, "advertencia",
                dias == 0 ? $"El secreto vence hoy ({fecha})." : $"El secreto vence en {dias} días ({fecha}). Pide uno nuevo al administrador de Azure.",
                venceEl, dias);
        return new(clave, nombre, estadoToken, $"{detalleToken} El secreto vence el {fecha} (en {dias} días).", venceEl, dias);
    }

    /// <summary>Vacío: sin fecha (válido). AAAA-MM-DD o DD/MM/AAAA. Cualquier otra cosa: no válida.</summary>
    public static bool Fecha(string? texto, out DateOnly? fecha)
    {
        fecha = null;
        if (string.IsNullOrWhiteSpace(texto)) return true;
        if (DateOnly.TryParseExact(texto.Trim(), ["yyyy-MM-dd", "dd/MM/yyyy"], System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var f))
        {
            fecha = f;
            return true;
        }
        return false;
    }

    private static int? Dias(DateOnly? fecha) =>
        fecha is { } f ? f.DayNumber - DateOnly.FromDateTime(DateTime.Now).DayNumber : null;
}
