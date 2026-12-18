namespace Insst.Api.Services.Notificaciones;

/// <summary>Servidor SMTP (sección "Correo"). Usuario y clave nunca van en appsettings: user-secrets o variables de entorno.</summary>
public class OpcionesCorreo
{
    public const string Seccion = "Correo";

    public string? Host { get; set; }
    public int Puerto { get; set; } = 587;
    public string? Usuario { get; set; }
    public string? Clave { get; set; }

    /// <summary>Auto (STARTTLS si el servidor lo ofrece), StartTls, SslOnConnect o None.</summary>
    public string Seguridad { get; set; } = "Auto";

    public string RemitenteCorreo { get; set; } = "no-reply@localhost";
    public string RemitenteNombre { get; set; } = "Inspecciones SST";

    /// <summary>Envío por Microsoft Graph (sección "Correo:Graph"). Si está configurado, se usa en lugar de SMTP.</summary>
    public OpcionesGraph Graph { get; set; } = new();

    /// <summary>
    /// Solo fuera de producción (clave "Entorno"): si tiene direcciones, todos los correos van solo a
    /// ellas, para que un aviso de prueba nunca le llegue a quien no corresponde.
    /// </summary>
    public string[] SoloPara { get; set; } = [];

    public bool Configurado => !string.IsNullOrWhiteSpace(Host);

    /// <summary>Con Graph, el remitente es el buzón desde el que envía la app.</summary>
    public string RemitenteEfectivo => Graph.Configurado ? Graph.Remitente! : RemitenteCorreo;
}

/// <summary>
/// Microsoft Graph con un registro de aplicación de Entra ID (permiso de aplicación Mail.Send con
/// consentimiento de administrador). El secreto nunca va en el repositorio: appsettings.Production.json
/// del servidor o user-secrets.
/// </summary>
public class OpcionesGraph
{
    public string? TenantId { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }

    /// <summary>Buzón desde el que se envía, por ejemplo no-reply-ssomac@movitecnica.pe.</summary>
    public string? Remitente { get; set; }

    /// <summary>Fecha de vencimiento del secreto (la muestra Azure al crearlo), para avisar antes de que venza.</summary>
    /// <remarks>Texto (AAAA-MM-DD): si está mal escrito, el panel de salud lo avisa en lugar de impedir que la app arranque.</remarks>
    public string? SecretoVenceEl { get; set; }

    public bool Configurado =>
        Guid.TryParse(TenantId, out _) && !string.IsNullOrWhiteSpace(ClientId)
        && !string.IsNullOrWhiteSpace(ClientSecret) && !string.IsNullOrWhiteSpace(Remitente);
}

/// <summary>Comportamiento de los avisos (sección "Notificaciones").</summary>
public class OpcionesNotificaciones
{
    public const string Seccion = "Notificaciones";

    /// <summary>Separación entre destinatarios, como MAIL_NOTIFICATION_DELAY_SECONDS de Laravel.</summary>
    public int SeparacionSegundos { get; set; } = 5;

    /// <summary>Dirección de la app para el botón "Ver inspección" del correo.</summary>
    public string FrontendUrl { get; set; } = "http://localhost:8100";

    /// <summary>Cada cuánto revisa la cola de correos.</summary>
    public int IntervaloColaSegundos { get; set; } = 5;

    /// <summary>Intentos por correo antes de darlo por fallido (Laravel: tries = 3).</summary>
    public int MaxIntentos { get; set; } = 3;

    /// <summary>Espera antes de cada reintento (Laravel: backoff 30, 120, 300).</summary>
    public int[] EsperaReintentosSegundos { get; set; } = [30, 120, 300];

    /// <summary>En las pruebas se apaga y la cola se procesa a mano.</summary>
    public bool ColaActiva { get; set; } = true;
}
