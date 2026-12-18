using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Insst.Api.Services.Notificaciones;

/// <summary>
/// Entorno de la instalación (clave "Entorno" de la configuración). Vacío o "Produccion" en producción;
/// "Pruebas" en el sitio de pruebas: la app muestra una cinta de aviso y los correos se marcan.
/// </summary>
public static class EntornoApp
{
    public const string Clave = "Entorno";

    /// <summary>Nombre del entorno que no es producción (por ejemplo "Pruebas"), o null en producción.</summary>
    public static string? Nombre(IConfiguration config)
    {
        var valor = config[Clave]?.Trim();
        return string.IsNullOrEmpty(valor) || valor.Equals("Produccion", StringComparison.OrdinalIgnoreCase)
            || valor.Equals("Producción", StringComparison.OrdinalIgnoreCase) ? null : valor;
    }
}

/// <summary>
/// Envuelve el envío real (Graph o SMTP). En producción no cambia nada. En otro entorno pone
/// «[PRUEBAS]» en el asunto y una franja de aviso en el cuerpo; si "Correo:SoloPara" tiene
/// direcciones, el correo va solo a ellas (el aviso dice a quién iba dirigido).
/// </summary>
public class EnvioCorreoEntorno(IEnvioCorreo interno, IConfiguration config, IOptions<OpcionesCorreo> opciones) : IEnvioCorreo
{
    public bool Configurado => interno.Configurado;

    public Task EnviarAsync(MimeMessage mensaje, CancellationToken ct)
    {
        var entorno = EntornoApp.Nombre(config);
        if (entorno is not null) Marcar(mensaje, entorno, opciones.Value.SoloPara);
        return interno.EnviarAsync(mensaje, ct);
    }

    public static void Marcar(MimeMessage mensaje, string entorno, IReadOnlyCollection<string>? soloPara)
    {
        var etiqueta = $"[{entorno.ToUpperInvariant()}]";
        if (!(mensaje.Subject ?? string.Empty).StartsWith(etiqueta, StringComparison.Ordinal))
            mensaje.Subject = $"{etiqueta} {mensaje.Subject}";

        string? original = null;
        var destinos = (soloPara ?? []).Select(d => d.Trim()).Where(d => d.Length > 0).ToList();
        if (destinos.Count > 0)
        {
            original = string.Join(", ", mensaje.To.Mailboxes.Concat(mensaje.Cc.Mailboxes).Concat(mensaje.Bcc.Mailboxes)
                .Select(m => m.Address).Distinct(StringComparer.OrdinalIgnoreCase));
            mensaje.To.Clear();
            mensaje.Cc.Clear();
            mensaje.Bcc.Clear();
            foreach (var d in destinos) mensaje.To.Add(MailboxAddress.Parse(d));
        }

        var aviso = $"Entorno de {entorno.ToLowerInvariant()}: este correo es de prueba y sus datos no son reales."
            + (string.IsNullOrEmpty(original) ? string.Empty : $" Iba dirigido a: {original}.");
        foreach (var parte in mensaje.BodyParts.OfType<TextPart>().Where(p => !p.IsAttachment))
        {
            if (parte.IsHtml) parte.SetText(Encoding.UTF8, ConFranja(parte.Text, aviso));
            else if (parte.IsPlain) parte.SetText(Encoding.UTF8, $"{aviso}\n\n{parte.Text}");
        }
    }

    private static readonly Regex Cuerpo = new("<body[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string ConFranja(string html, string aviso)
    {
        var franja = "<div style=\"background-color:#F59E0B;color:#1F2937;padding:10px 16px;font-family:Arial,sans-serif;"
            + $"font-size:14px;font-weight:bold;text-align:center\">{WebUtility.HtmlEncode(aviso)}</div>";
        var inicio = Cuerpo.Match(html);
        return inicio.Success ? html.Insert(inicio.Index + inicio.Length, franja) : franja + html;
    }
}
