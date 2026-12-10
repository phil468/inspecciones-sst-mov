using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;
using MimeKit;

namespace Insst.Api.Services.Notificaciones;

/// <summary>
/// Correos de botiquines a los responsables marcados con «Avisos de botiquines»: inspección no
/// conforme y vencimientos próximos. Usan la misma cola (notification_logs) y diseño que los demás.
/// </summary>
public static class CorreosBotiquin
{
    public const string NoConforme = "botiquin_no_conforme";
    public const string Vencimiento = "botiquin_vencimiento";
    public const int MesesAviso = 2;

    public static bool EsDeBotiquin(string? tipo) => tipo is NoConforme or Vencimiento;

    private static async Task<int> AgregarAsync(AppDbContext db, JsonObject detalles, long? userId, string? usuario, CancellationToken ct)
    {
        var destinos = await db.DestinatariosSistema.AsNoTracking()
            .Where(d => d.Activo && d.AvisosBotiquin).OrderBy(d => d.Id).ToListAsync(ct);
        var ahora = DateTime.UtcNow;
        foreach (var d in destinos)
            db.NotificationLogs.Add(new NotificationLog
            {
                Canal = "email", Estado = "queued", ProximoIntentoAt = ahora, Correo = d.Email,
                Destinatario = d.Nombre ?? d.Email, Rol = "botiquines", Detalles = detalles.ToJsonString(),
                EnviadoPorUserId = userId, EnviadoPor = usuario,
            });
        return destinos.Count;
    }

    /// <summary>Pone en cola el aviso de una inspección no conforme. Devuelve a cuántos se avisará.</summary>
    public static async Task<int> EncolarNoConformeAsync(AppDbContext db, BotiquinInspeccion i, CancellationToken ct)
    {
        var n = await AgregarAsync(db, new JsonObject { ["tipo"] = NoConforme, ["botiquin_inspeccion_id"] = i.Id },
            i.UserId, i.InspeccionadoPor, ct);
        if (n > 0) await db.SaveChangesAsync(ct);
        return n;
    }

    /// <summary>
    /// Busca, en la última inspección de cada botiquín activo, los insumos que vencen en 2 meses o
    /// menos y que aún no se avisaron, y pone en cola un solo correo con todos. Devuelve cuántos insumos.
    /// </summary>
    public static async Task<int> EncolarVencimientosAsync(AppDbContext db, DateOnly hoy, CancellationToken ct)
    {
        if (!await db.DestinatariosSistema.AnyAsync(d => d.Activo && d.AvisosBotiquin, ct)) return 0;
        var limite = hoy.AddMonths(MesesAviso);
        var ultimas = await db.BotiquinInspecciones
            .Where(i => i.Botiquin!.Activo && !db.BotiquinInspecciones.Any(o => o.BotiquinId == i.BotiquinId
                && (o.Anio > i.Anio || (o.Anio == i.Anio && o.Mes > i.Mes))))
            .Include(i => i.Items).ToListAsync(ct);

        var ids = new List<long>();
        foreach (var i in ultimas)
        {
            // Lo que ya entraba en el aviso anterior de esta inspección no se repite.
            DateOnly? avisadoHasta = i.AvisoVencimientoAt is { } a
                ? DateOnly.FromDateTime(EstadosHallazgo.Lima(a)).AddMonths(MesesAviso) : null;
            var nuevos = i.Items.Where(x => x.Cantidad > 0 && x.FechaVencimiento is { } f && f >= hoy && f <= limite
                && (avisadoHasta is null || f > avisadoHasta)).ToList();
            if (nuevos.Count == 0) continue;
            ids.AddRange(nuevos.Select(x => x.Id));
            i.AvisoVencimientoAt = DateTime.UtcNow;
        }
        if (ids.Count == 0) return 0;
        var lista = new JsonArray();
        foreach (var id in ids) lista.Add(id);
        await AgregarAsync(db, new JsonObject { ["tipo"] = Vencimiento, ["item_ids"] = lista }, null, "Sistema", ct);
        await db.SaveChangesAsync(ct);
        return ids.Count;
    }

    /// <summary>Arma el correo en cola; null si lo que avisaba ya no existe.</summary>
    public static async Task<MimeMessage?> MensajeAsync(AppDbContext db, NotificationLog registro, JsonObject detalles,
        string frontendUrl, OpcionesCorreo correo, CancellationToken ct)
    {
        var nombre = registro.Destinatario ?? registro.Correo!;
        var baseUrl = frontendUrl.TrimEnd('/');

        if ((string?)detalles["tipo"] == NoConforme)
        {
            var id = (long)detalles["botiquin_inspeccion_id"]!;
            var i = await db.BotiquinInspecciones.AsNoTracking().Include(x => x.Items)
                .Include(x => x.Botiquin).ThenInclude(b => b!.Fundo).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (i?.Botiquin is null) return null;
            var fecha = EstadosHallazgo.Lima(i.FechaInspeccion).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
            var html = new StringBuilder("<p>Un botiquín salió <strong>no conforme</strong> en su inspección mensual y requiere reposición:</p>");
            html.Append($"""
                <div class="info-box"><h3>Botiquín {E(i.Botiquin.Codigo)}</h3>
                <p><strong>Ubicación:</strong> {E(BotiquinMapa.Descripcion(i.Botiquin))}</p>
                <p><strong>Fecha:</strong> {fecha}</p>
                <p><strong>Inspeccionado por:</strong> {E(i.InspeccionadoPor)}</p></div>
                """);
            html.Append(Tabla(["Insumo", "Hay", "Mínimo", "Motivo"], i.Items.Where(x => x.Vencido || !x.Cumple).OrderBy(x => x.Orden)
                .Select(x => new[] { E(x.NombreInsumo), x.Cantidad.ToString(), E($"{x.Minimo} {x.Unidad}"), Motivo(x) })));
            if (!string.IsNullOrWhiteSpace(i.Observaciones)) html.Append($"<p><strong>Observaciones:</strong> {E(i.Observaciones)}</p>");
            return PlantillaCorreo.CrearAviso(registro.Correo!, nombre, $"⚠ Botiquín no conforme - {i.Botiquin.Codigo} · {fecha[..10]}",
                "Botiquín no conforme", html.ToString(), "Ver inspección", $"{baseUrl}/inspeccion-botiquines/{i.Id}", correo);
        }

        var ids = detalles["item_ids"]?.Deserialize<List<long>>() ?? [];
        var items = await db.BotiquinInspeccionItems.AsNoTracking()
            .Where(x => ids.Contains(x.Id) && x.Inspeccion!.Botiquin!.Activo)
            .Include(x => x.Inspeccion).ThenInclude(i => i!.Botiquin).ThenInclude(b => b!.Fundo)
            .OrderBy(x => x.FechaVencimiento).ThenBy(x => x.Inspeccion!.Botiquin!.Codigo).ToListAsync(ct);
        if (items.Count == 0) return null;
        var cuerpo = $"<p>Estos insumos de botiquín vencen en los próximos {MesesAviso} meses. Conviene pedir la reposición:</p>"
            + Tabla(["Vence", "Botiquín", "Insumo", "Cant."], items.Select(x => new[]
            {
                Dia(x.FechaVencimiento),
                $"<strong>{E(x.Inspeccion!.Botiquin!.Codigo)}</strong><br>{E(BotiquinMapa.Descripcion(x.Inspeccion.Botiquin))}",
                E(x.NombreInsumo), x.Cantidad.ToString(),
            }));
        return PlantillaCorreo.CrearAviso(registro.Correo!, nombre, $"⚠ Botiquines: {items.Count} insumo(s) por vencer",
            "Insumos por vencer", cuerpo, "Ver botiquines", $"{baseUrl}/inspeccion-botiquines", correo);
    }

    private static string E(string? texto) => WebUtility.HtmlEncode(texto ?? "");

    private static string Dia(DateOnly? f) => f?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "";

    private static string Motivo(BotiquinInspeccionItem x)
    {
        var motivos = new List<string>();
        if (x.Vencido) motivos.Add("Vencido el " + Dia(x.FechaVencimiento));
        if (!x.Cumple) motivos.Add("Bajo el mínimo");
        return string.Join("<br>", motivos);
    }

    /// <summary>Las celdas ya vienen codificadas.</summary>
    private static string Tabla(string[] titulos, IEnumerable<string[]> filas)
    {
        const string Th = "text-align:left;padding:8px;background-color:#F5F6F9;border-bottom:2px solid #D7D8DA";
        const string Td = "padding:8px;border-bottom:1px solid #D7D8DA;vertical-align:top";
        return "<table style=\"width:100%;border-collapse:collapse;margin:20px 0;font-size:14px\"><tr>"
            + string.Concat(titulos.Select(t => $"<th style=\"{Th}\">{t}</th>")) + "</tr>"
            + string.Concat(filas.Select(f => "<tr>" + string.Concat(f.Select(c => $"<td style=\"{Td}\">{c}</td>")) + "</tr>"))
            + "</table>";
    }
}

/// <summary>Cada día (Botiquines:HoraAvisos, hora de Lima; 7 por defecto) avisa de los insumos por vencer.</summary>
public class AvisoVencimientos(IServiceScopeFactory scopes, IConfiguration config, ILogger<AvisoVencimientos> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var hora = config.GetValue("Botiquines:HoraAvisos", 7);
        if (hora is < 0 or > 23) return;
        while (!ct.IsCancellationRequested)
        {
            try { await Task.Delay(Salud.ReporteDiario.HastaLaProxima(DateTime.UtcNow, hora), ct); }
            catch (OperationCanceledException) { return; }
            try
            {
                using var scope = scopes.CreateScope();
                var n = await CorreosBotiquin.EncolarVencimientosAsync(
                    scope.ServiceProvider.GetRequiredService<AppDbContext>(), EstadosHallazgo.HoyLima(), ct);
                if (n > 0) log.LogInformation("Aviso de vencimiento de botiquines: {Cantidad} insumo(s)", n);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "No se pudo avisar los vencimientos de botiquines"); }
        }
    }
}
