using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using MimeKit;
using MimeKit.Utils;

namespace Insst.Api.Services.Notificaciones;

public record PersonaCorreo(string? Nombres, string? ApellidoPaterno);

/// <summary>FechaHora está en UTC; el correo la muestra en hora de Lima.</summary>
public record InspeccionCorreo(long Id, string? Empresa, string? Sede, string? Area,
    DateTime? FechaHora, string TipoInspeccion);

public record ResultadoCorreo(string Estado, string Descripcion, string NivelRiesgo, string? AccionTomar,
    PersonaCorreo? Responsable, DateOnly? FechaLimite, string? FotoFinalEstado, string? FotoFinalComentario);

/// <summary>
/// Correo de notificación de una inspección. Traduce la vista
/// resources/views/emails/notificacion-inspeccion.blade.php: mismo asunto, diseño y textos.
/// Todo valor que viene de la base se escapa, como hacía {{ }} en Blade.
/// </summary>
public static class PlantillaCorreo
{
    public const string Felicitaciones = "felicitaciones";
    public const string Pendientes = "pendientes";

    private static readonly Lazy<byte[]> Logo = new(() =>
    {
        using var recurso = typeof(PlantillaCorreo).Assembly.GetManifestResourceStream("logo-movitecnica.png")
            ?? throw new InvalidOperationException("Falta el recurso logo-movitecnica.png");
        using var copia = new MemoryStream();
        recurso.CopyTo(copia);
        return copia.ToArray();
    });

    public static string Asunto(string tipo, InspeccionCorreo i)
    {
        var detalle = string.Join(" · ", new[] { i.Empresa, i.Sede, FechaLima(i.FechaHora, "dd/MM/yyyy") }
            .Where(x => !string.IsNullOrWhiteSpace(x)));
        return tipo == Felicitaciones
            ? $"✓ Inspección Completada - {detalle}"
            : $"⚠ Hallazgos Pendientes - {detalle}";
    }

    private static string? FechaLima(DateTime? utc, string formato) =>
        utc is { } f ? EstadosHallazgo.Lima(f).ToString(formato, CultureInfo.InvariantCulture) : null;

    public static MimeMessage Crear(string para, string tipo, PersonaCorreo persona, InspeccionCorreo inspeccion,
        IReadOnlyList<ResultadoCorreo> resultados, IReadOnlyList<string> roles, string frontendUrl,
        string remitenteCorreo, string remitenteNombre)
    {
        var cuerpo = new BodyBuilder();
        var logo = cuerpo.LinkedResources.Add("logo-movitecnica.png", Logo.Value, new ContentType("image", "png"));
        logo.ContentId = MimeUtils.GenerateMessageId();
        cuerpo.HtmlBody = Html(tipo, persona, inspeccion, resultados, roles, frontendUrl, logo.ContentId);

        var mensaje = new MimeMessage();
        mensaje.From.Add(new MailboxAddress(remitenteNombre, remitenteCorreo));
        mensaje.To.Add(MailboxAddress.Parse(para));
        mensaje.Subject = Asunto(tipo, inspeccion);
        mensaje.Body = cuerpo.ToMessageBody();
        return mensaje;
    }

    /// <summary>
    /// Correo con la contraseña temporal (usuarios de otros dominios), con el mismo diseño que los avisos
    /// de inspección. <paramref name="reenvio"/>: un administrador generó una nueva; si no, es su primer acceso.
    /// </summary>
    public static MimeMessage CrearAcceso(string para, string nombre, string usuario, string clave, string frontendUrl,
        bool reenvio, string remitenteCorreo, string remitenteNombre)
    {
        var cuerpo = new BodyBuilder();
        var logo = cuerpo.LinkedResources.Add("logo-movitecnica.png", Logo.Value, new ContentType("image", "png"));
        logo.ContentId = MimeUtils.GenerateMessageId();
        cuerpo.HtmlBody = HtmlAcceso(nombre, usuario, clave, frontendUrl, reenvio, logo.ContentId);
        cuerpo.TextBody = $"Hola {nombre}:\n\n"
            + (reenvio ? "Se generó una nueva contraseña temporal para tu acceso a Inspecciones SST.\n\n"
                       : "Se creó tu acceso a Inspecciones SST, donde recibirás y atenderás los hallazgos que te asignen.\n\n")
            + $"Usuario: {usuario}\nContraseña temporal: {clave}\n\nAl entrar te pedirá cambiarla.\n\n{frontendUrl.TrimEnd('/')}/login\n";

        var mensaje = new MimeMessage();
        mensaje.From.Add(new MailboxAddress(remitenteNombre, remitenteCorreo));
        mensaje.To.Add(MailboxAddress.Parse(para));
        mensaje.Subject = reenvio ? "[Inspecciones SST] Tu nueva contraseña temporal" : "[Inspecciones SST] Tu acceso al sistema";
        mensaje.Body = cuerpo.ToMessageBody();
        return mensaje;
    }

    public static string HtmlAcceso(string nombre, string usuario, string clave, string frontendUrl, bool reenvio, string cidLogo)
    {
        var enlace = $"{frontendUrl.TrimEnd('/')}/login";
        var titulo = reenvio ? "Nueva contraseña temporal" : "Tu acceso al sistema";
        var intro = reenvio
            ? "Se generó una nueva contraseña temporal para tu acceso al <strong>Sistema de Inspecciones SST</strong>. La anterior ya no funciona."
            : "Se creó tu acceso al <strong>Sistema de Inspecciones SST</strong> de Movitécnica, donde recibirás y atenderás los hallazgos de seguridad que te asignen.";
        return $$"""
            <!DOCTYPE html>
            <html lang="es">
            <head>
            <meta charset="UTF-8">
            <meta name="viewport" content="width=device-width, initial-scale=1.0">
            <meta name="color-scheme" content="light">
            <title>{{titulo}}</title>
            </head>
            <body style="font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; line-height: 1.6; color: #11182A; background-color: #F5F6F9; margin: 0; padding: 0;">
            <div style="max-width: 600px; margin: 20px auto; background: #ffffff; border-radius: 8px; overflow: hidden; box-shadow: 0 2px 10px rgba(0, 0, 0, 0.1);">
            <div style="background-color: #11182A; padding: 20px; text-align: center;"><img src="cid:{{cidLogo}}" alt="Movitécnica" width="220" style="display: inline-block; width: 220px; max-width: 80%; height: auto; border: 0;"></div>
            <div style="background-color: #82C633; color: #11182A; padding: 24px 20px; text-align: center;">
            <div style="font-size: 44px; margin-bottom: 6px;">🔐</div>
            <h1 style="margin: 0; font-size: 26px; font-weight: 600;">{{titulo}}</h1>
            </div>
            <div style="padding: 30px 20px;">
            <p style="font-size: 18px; margin: 0 0 16px 0; color: #5A6172;">Hola <strong style="color: #11182A;">{{E(nombre)}}</strong>,</p>
            <p style="margin: 0 0 20px 0;">{{intro}}</p>
            <div style="background-color: #F5F6F9; border-left: 4px solid #FB7214; padding: 16px 18px; margin: 20px 0; border-radius: 4px;">
            <h3 style="margin: 0 0 12px 0; color: #11182A; font-size: 16px;">🔑 Tus datos de ingreso</h3>
            <p style="margin: 0 0 4px 0; font-size: 13px; color: #5A6172;">Usuario</p>
            <p style="margin: 0 0 14px 0; font-size: 16px; font-weight: 600; word-break: break-all;">{{E(usuario)}}</p>
            <p style="margin: 0 0 4px 0; font-size: 13px; color: #5A6172;">Contraseña temporal</p>
            <p style="margin: 0;"><span style="display: inline-block; background: #ffffff; border: 1px dashed #D7D8DA; border-radius: 6px; padding: 8px 14px; font-family: Consolas, 'Courier New', monospace; font-size: 20px; font-weight: 700; letter-spacing: 2px; color: #11182A;">{{E(clave)}}</span></p>
            </div>
            <div style="background-color: #FFF4D6; color: #8F5A00; padding: 12px 16px; border-radius: 6px; font-size: 14px; margin: 20px 0;">
            ⚠ Al entrar te pedirá <strong>cambiar esta contraseña</strong> por una tuya (mínimo 8 caracteres, con letras y números). No la compartas con nadie.
            </div>
            <div style="text-align: center; margin: 30px 0 10px 0; padding: 20px; background-color: #F5F6F9; border-radius: 8px;">
            <p style="margin: 0 0 15px 0; color: #5A6172;">Ingresa al sistema con tu usuario y la contraseña temporal:</p>
            <table role="presentation" cellspacing="0" cellpadding="0" border="0" align="center" style="margin: auto;">
            <tr><td style="border-radius: 25px; background-color: #82C633;">
            <a href="{{E(enlace)}}" style="background-color: #82C633; border-radius: 25px; color: #11182A; display: inline-block; font-family: sans-serif; font-size: 16px; font-weight: bold; line-height: 48px; text-align: center; text-decoration: none; width: 220px; -webkit-text-size-adjust: none;">Ingresar al sistema</a>
            </td></tr>
            </table>
            <p style="margin: 14px 0 0 0; font-size: 12px; color: #5A6172; word-break: break-all;">{{E(enlace)}}</p>
            </div>
            </div>
            <div style="background-color: #F5F6F9; padding: 20px; text-align: center; font-size: 12px; color: #5A6172;">
            <p style="margin: 4px 0;"><strong>Movitécnica</strong> · Movemos la industria</p>
            <p style="margin: 4px 0;">Este es un correo automático del Sistema de Inspecciones SST.</p>
            <p style="margin: 4px 0;">Si no esperabas este correo, avisa al administrador del sistema.</p>
            </div>
            </div>
            </body>
            </html>
            """;
    }

    /// <summary>Escapa &lt; &gt; &amp; y comillas, pero deja las tildes y la ñ legibles.</summary>
    private static readonly HtmlEncoder Codificador = HtmlEncoder.Create(UnicodeRanges.All);

    /// <summary>Estilos comunes de los avisos.</summary>
    private const string Estilos = """
            body { font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; line-height: 1.6; color: #11182A; background-color: #F5F6F9; margin: 0; padding: 0; }
            .container { max-width: 600px; margin: 20px auto; background: #ffffff; border-radius: 8px; overflow: hidden; box-shadow: 0 2px 10px rgba(0, 0, 0, 0.1); }
            .brand { background-color: #11182A; padding: 20px; text-align: center; }
            .brand img { display: inline-block; width: 220px; max-width: 80%; height: auto; border: 0; }
            .header { padding: 24px 20px; text-align: center; }
            .header-felicitaciones { background-color: #137539; color: #ffffff; }
            .header-pendientes { background-color: #FB7214; color: #11182A; }
            .header h1 { margin: 0; font-size: 28px; font-weight: 600; }
            .header-icon { font-size: 48px; margin-bottom: 10px; }
            .content { padding: 30px 20px; }
            .greeting { font-size: 18px; margin-bottom: 20px; color: #5A6172; }
            .info-box { background-color: #F5F6F9; border-left: 4px solid #FB7214; padding: 15px; margin: 20px 0; border-radius: 4px; }
            .info-box h3 { margin: 0 0 10px 0; color: #11182A; font-size: 16px; }
            .info-box p { margin: 5px 0; font-size: 14px; }
            .resultados { margin: 20px 0; }
            .resultado-item { background-color: #fff; border: 1px solid #D7D8DA; border-radius: 6px; padding: 15px; margin-bottom: 15px; }
            .resultado-header { display: flex; justify-content: space-between; align-items: center; margin-bottom: 10px; }
            .resultado-titulo { font-weight: 600; color: #11182A; font-size: 16px; }
            .badge { padding: 4px 12px; border-radius: 12px; font-size: 12px; font-weight: 600; text-transform: uppercase; }
            .badge-abierto { background-color: #FFF4D6; color: #8F5A00; }
            .badge-vencido { background-color: #FDECEC; color: #C9262F; }
            .badge-cerrado { background-color: #E3F4E8; color: #137539; }
            .resultado-descripcion { color: #5A6172; font-size: 14px; margin-top: 8px; }
            .riesgo { display: inline-block; padding: 3px 10px; border-radius: 8px; font-size: 12px; font-weight: 600; margin-top: 8px; }
            .riesgo-alto { background-color: #FDECEC; color: #C9262F; }
            .riesgo-medio { background-color: #FFF4D6; color: #8F5A00; }
            .riesgo-bajo { background-color: #E3F4E8; color: #137539; }
            .roles-info { margin-top: 20px; padding: 15px; background-color: #F5F6F9; border-radius: 6px; }
            .roles-info h4 { margin: 0 0 10px 0; color: #11182A; font-size: 14px; }
            .role-badge { display: inline-block; background-color: #11182A; color: white; padding: 4px 10px; border-radius: 12px; font-size: 12px; margin-right: 6px; margin-bottom: 6px; }
            .footer { background-color: #F5F6F9; padding: 20px; text-align: center; font-size: 12px; color: #5A6172; }
            .footer a { color: #B34700; text-decoration: none; }
            .cta-section { text-align: center; margin: 30px 0; padding: 20px; background-color: #F5F6F9; border-radius: 8px; }
            .cta-section p { margin-bottom: 15px; color: #5A6172; }
            """;

    /// <summary>Aviso general con el diseño de los correos de inspección. <paramref name="contenidoHtml"/> ya viene codificado.</summary>
    public static MimeMessage CrearAviso(string para, string nombre, string asunto, string titulo, string contenidoHtml,
        string textoBoton, string enlace, OpcionesCorreo correo)
    {
        var cuerpo = new BodyBuilder();
        var logo = cuerpo.LinkedResources.Add("logo-movitecnica.png", Logo.Value, new ContentType("image", "png"));
        logo.ContentId = MimeUtils.GenerateMessageId();
        cuerpo.HtmlBody = $$"""
            <!DOCTYPE html>
            <html lang="es">
            <head>
            <meta charset="UTF-8">
            <meta name="viewport" content="width=device-width, initial-scale=1.0">
            <meta name="color-scheme" content="light">
            <title>{{E(titulo)}}</title>
            <style>
            {{Estilos}}
            </style>
            </head>
            <body>
            <div class="container">
            <div class="brand"><img src="cid:{{logo.ContentId}}" alt="Movitécnica" width="220"></div>
            <div class="header header-pendientes"><div class="header-icon">⚠</div><h1>{{E(titulo)}}</h1></div>
            <div class="content">
            <p class="greeting">Hola <strong>{{E(nombre)}}</strong>,</p>
            {{contenidoHtml}}
            <div class="cta-section">
            <table role="presentation" cellspacing="0" cellpadding="0" border="0" align="center" style="margin: auto;">
            <tr><td style="border-radius: 25px; background-color: #82C633;">
            <a href="{{E(enlace)}}" style="background-color: #82C633; border-radius: 25px; color: #11182A; display: inline-block; font-family: sans-serif; font-size: 16px; font-weight: bold; line-height: 48px; text-align: center; text-decoration: none; width: 200px; -webkit-text-size-adjust: none;">{{E(textoBoton)}}</a>
            </td></tr>
            </table>
            </div>
            </div>
            <div class="footer">
            <p><strong>Movitécnica</strong> · Movemos la industria</p>
            <p>Este es un correo automático del Sistema de Inspecciones SST.</p>
            </div>
            </div>
            </body>
            </html>
            """;
        var mensaje = new MimeMessage();
        mensaje.From.Add(new MailboxAddress(correo.RemitenteNombre, correo.RemitenteEfectivo));
        mensaje.To.Add(MailboxAddress.Parse(para));
        mensaje.Subject = asunto;
        mensaje.Body = cuerpo.ToMessageBody();
        return mensaje;
    }

    private static string E(string? texto) => Codificador.Encode(texto ?? string.Empty);

    private static string Nombre(PersonaCorreo p) => $"{p.Nombres} {p.ApellidoPaterno}".Trim();

    public static string Html(string tipo, PersonaCorreo persona, InspeccionCorreo i,
        IReadOnlyList<ResultadoCorreo> resultados, IReadOnlyList<string> roles, string frontendUrl, string cidLogo)
    {
        var felicitaciones = tipo == Felicitaciones;
        var enlace = $"{frontendUrl.TrimEnd('/')}/mis-inspecciones/{i.Id}";
        var fecha = FechaLima(i.FechaHora, "dd/MM/yyyy hh:mm tt") ?? "N/A";
        var hoy = EstadosHallazgo.HoyLima();
        var html = new StringBuilder();

        html.Append($$"""
            <!DOCTYPE html>
            <html lang="es">
            <head>
            <meta charset="UTF-8">
            <meta name="viewport" content="width=device-width, initial-scale=1.0">
            <meta name="color-scheme" content="light">
            <title>Notificación de Inspección</title>
            <style>
            {{Estilos}}
            </style>
            </head>
            <body>
            <div class="container">
            <div class="brand"><img src="cid:{{cidLogo}}" alt="Movitécnica" width="220"></div>
            <div class="header {{(felicitaciones ? "header-felicitaciones" : "header-pendientes")}}">
            <div class="header-icon">{{(felicitaciones ? "✓" : "⚠")}}</div>
            <h1>{{(felicitaciones ? "Inspección Completada" : "Resultados Pendientes")}}</h1>
            </div>
            <div class="content">
            <p class="greeting">Hola <strong>{{E(Nombre(persona))}}</strong>,</p>
            <p>{{(felicitaciones
                ? "¡Felicitaciones! Se han completado todos los resultados de la inspección."
                : "Tienes resultados pendientes que requieren tu atención en la siguiente inspección:")}}</p>
            <div class="info-box">
            <h3>📋 Detalles de la Inspección</h3>
            <p><strong>Empresa:</strong> {{E(i.Empresa ?? "N/A")}}</p>
            <p><strong>Sede:</strong> {{E(i.Sede ?? "N/A")}}</p>
            <p><strong>Área:</strong> {{E(i.Area ?? "N/A")}}</p>
            <p><strong>Fecha:</strong> {{fecha}}</p>
            <p><strong>Tipo:</strong> {{E(i.TipoInspeccion)}}</p>
            </div>

            """);

        if (roles.Count > 0)
        {
            html.Append("<div class=\"roles-info\"><h4>Tus roles en esta inspección:</h4>");
            foreach (var rol in roles)
            {
                var texto = rol switch
                {
                    "responsable" => "Responsable del Resultado",
                    _ => null,
                };
                if (texto is not null) html.Append($"<span class=\"role-badge\">{texto}</span>");
            }
            html.Append("</div>\n");
        }

        html.Append($"<div class=\"resultados\"><h3>Resultados Asignados ({resultados.Count})</h3>\n");
        for (var n = 0; n < resultados.Count; n++)
        {
            var r = resultados[n];
            var estado = EstadosHallazgo.Mostrar(r.Estado, r.FechaLimite, hoy);
            html.Append($"""
                <div class="resultado-item">
                <div class="resultado-header"><span class="resultado-titulo">Resultado #{n + 1}</span>
                <span class="badge badge-{E(estado.ToLowerInvariant())}">{E(estado)}</span></div>
                <p class="resultado-descripcion">{E(r.Descripcion)}</p>
                <div><span class="riesgo riesgo-{E(r.NivelRiesgo.ToLowerInvariant())}">Riesgo {E(r.NivelRiesgo)}</span></div>

                """);
            if (!string.IsNullOrEmpty(r.AccionTomar))
                html.Append($"<p style=\"margin-top: 10px; font-size: 13px; color: #5A6172;\"><strong>Acción:</strong> {E(r.AccionTomar)}</p>\n");
            if (r.Responsable is not null)
                html.Append($"<p style=\"margin-top: 8px; font-size:13px; color:#5A6172;\"><strong>Responsable del Resultado:</strong> {E(Nombre(r.Responsable))}</p>\n");
            if (r.FechaLimite is { } limite)
                html.Append($"<p style=\"margin-top: 8px; font-size:13px; color:#5A6172;\"><strong>Fecha límite:</strong> {limite.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}</p>\n");
            if (r.FotoFinalEstado == "rechazada")
                html.Append($"<p style=\"margin-top:8px; font-size:13px; color:#C9262F;\"><strong>Registro fotográfico por corregir:</strong><br><em>{E(string.IsNullOrEmpty(r.FotoFinalComentario) ? "Sin comentarios." : r.FotoFinalComentario)}</em></p>\n");
            html.Append("</div>\n");
        }
        html.Append("</div>\n");

        html.Append($$"""
            <div class="cta-section">
            <p>{{(felicitaciones ? "Puedes ver los detalles de la inspección aquí:" : "Ingresa al sistema para revisar y trabajar en estos resultados:")}}</p>
            <table role="presentation" cellspacing="0" cellpadding="0" border="0" align="center" style="margin: auto;">
            <tr><td style="border-radius: 25px; background-color: #82C633;">
            <a href="{{E(enlace)}}" style="background-color: #82C633; border-radius: 25px; color: #11182A; display: inline-block; font-family: sans-serif; font-size: 16px; font-weight: bold; line-height: 48px; text-align: center; text-decoration: none; width: 200px; -webkit-text-size-adjust: none;">📋 Ver Inspección</a>
            </td></tr>
            </table>
            </div>

            """);
        if (felicitaciones)
            html.Append("<p style=\"margin-top: 20px; font-size: 14px; color: #5A6172; text-align: center;\">Gracias por tu compromiso con la seguridad y calidad en el trabajo.</p>\n");

        html.Append("""
            </div>
            <div class="footer">
            <p><strong>Movitécnica</strong> · Movemos la industria</p>
            <p>Este es un correo automático del Sistema de Inspecciones SST.</p>
            <p>Si tienes alguna duda, contacta al administrador del sistema.</p>
            </div>
            </div>
            </body>
            </html>
            """);
        return html.ToString();
    }
}
