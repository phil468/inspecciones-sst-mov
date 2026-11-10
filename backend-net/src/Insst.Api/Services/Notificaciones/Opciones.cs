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

    public bool Configurado => !string.IsNullOrWhiteSpace(Host);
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
