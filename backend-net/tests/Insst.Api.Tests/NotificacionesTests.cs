using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services;
using Insst.Api.Services.Notificaciones;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MimeKit;

namespace Insst.Api.Tests;

/// <summary>SMTP falso: guarda los correos y puede fallar a propósito.</summary>
public class CorreoEnMemoria : IEnvioCorreo
{
    public ConcurrentQueue<MimeMessage> Enviados { get; } = new();
    public int FallosPendientes;

    public bool Configurado => true;

    public Task EnviarAsync(MimeMessage mensaje, CancellationToken ct)
    {
        if (Interlocked.Decrement(ref FallosPendientes) >= 0) throw new IOException("SMTP no disponible");
        Interlocked.Exchange(ref FallosPendientes, 0);
        Enviados.Enqueue(mensaje);
        return Task.CompletedTask;
    }

    public List<MimeMessage> Para(string correo) =>
        Enviados.Where(m => m.To.Mailboxes.Any(x => x.Address == correo)).ToList();
}

public class ApiNotificacionesFactory : ApiSinLimiteFactory
{
    public CorreoEnMemoria Correo { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Notificaciones:SeparacionSegundos", "0");
        builder.UseSetting("Notificaciones:LimitePorMinuto", "1000");
        builder.UseSetting("Notificaciones:FrontendUrl", "https://app.prueba.test");
        builder.ConfigureTestServices(s =>
        {
            s.RemoveAll<IEnvioCorreo>();
            s.AddSingleton<IEnvioCorreo>(Correo);
        });
    }
}

/// <summary>
/// Rosa crea las inspecciones. Pedro es responsable (con correo, usuario y un dispositivo push),
/// Vera es responsable del segundo hallazgo (con correo, sin usuario); Lino no tiene correo.
/// </summary>
[Collection("api")]
public class NotificacionesTests : IClassFixture<ApiNotificacionesFactory>
{
    private const string EmailRosa = "rosa@prueba.test";
    private const string EmailPedro = "pedro@prueba.test";
    private const string CorreoPedro = "pedro.empresa@prueba.test";
    private const string CorreoVera = "vera.empresa@prueba.test";

    private readonly ApiNotificacionesFactory _factory;
    private readonly HttpClient _client;

    public NotificacionesTests(ApiNotificacionesFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!db.Users.Any(u => u.Email == EmailRosa))
        {
            var rol = db.Roles.Single(r => r.Name == "Personal");
            var empresa = db.Empresas.First().Id;
            db.Users.Add(new User
            {
                Name = "Rosa", Email = EmailRosa, Password = BaseDePruebaFixture.HashLaravel,
                UserRoles = [new UserRole { RoleId = rol.Id }],
            });
            var pedro = new User
            {
                Name = "Pedro", Email = EmailPedro, Password = BaseDePruebaFixture.HashLaravel,
                Personal = new Personal { Nombres = "Pedro", ApellidoPaterno = "Ríos", Dni = "55500001", EmpresaId = empresa, CorreoEmpresa = CorreoPedro },
                UserRoles = [new UserRole { RoleId = rol.Id }],
            };
            db.Users.Add(pedro);
            db.Personal.AddRange(
                new Personal { Nombres = "Vera", ApellidoPaterno = "Soto", Dni = "55500002", EmpresaId = empresa, CorreoEmpresa = CorreoVera },
                new Personal { Nombres = "Lino", ApellidoPaterno = "Paz", Dni = "55500003", EmpresaId = empresa });
            db.SaveChanges();
            db.PushNotificationTokens.Add(new PushNotificationToken { UserId = pedro.Id, Token = "token-pedro", Platform = "android" });
            db.SaveChanges();
        }
    }

    private async Task<(long Id, string LocalId)> CrearAsync(string estado = "Abierto", string? fotoFinalEstado = null,
        string descripcion = "Extintor <b>vencido</b>")
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rosa = await db.Users.SingleAsync(u => u.Email == EmailRosa);
        var pedro = await db.Personal.SingleAsync(p => p.Dni == "55500001");
        var vera = await db.Personal.SingleAsync(p => p.Dni == "55500002");

        var inspeccion = new Inspeccion
        {
            LocalId = Guid.NewGuid().ToString(), UserId = rosa.Id, EmpresaId = pedro.EmpresaId!.Value,
            NumeroRegistro = "NOT-" + Random.Shared.Next(1000, 9999), FechaHoraInspeccion = new DateTime(2026, 11, 7, 15, 52, 0),
            Version = 1, ServerUpdatedAt = DateTime.UtcNow,
            Resultados =
            [
                new ResultadoInspeccion
                {
                    LocalId = Guid.NewGuid().ToString(), Descripcion = descripcion, NivelRiesgo = "Alto",
                    Estado = estado, FotoFinalEstado = fotoFinalEstado, ResponsableId = pedro.Id,
                    FechaLimite = new DateOnly(2026, 11, 14),
                },
                new ResultadoInspeccion
                {
                    LocalId = Guid.NewGuid().ToString(), Descripcion = descripcion + " (2)", NivelRiesgo = "Bajo",
                    Estado = estado, FotoFinalEstado = fotoFinalEstado, ResponsableId = vera.Id,
                },
            ],
        };
        db.Inspecciones.Add(inspeccion);
        await db.SaveChangesAsync();
        return (inspeccion.Id, inspeccion.LocalId!);
    }

    private async Task<T> ConDb<T>(Func<AppDbContext, Task<T>> consulta)
    {
        using var scope = _factory.Services.CreateScope();
        return await consulta(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private Task<int> ProcesarColaAsync() => _factory.Services.GetRequiredService<ColaCorreos>().ProcesarAsync(CancellationToken.None);

    private async Task<string> Login(string email)
    {
        var res = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = BaseDePruebaFixture.Password });
        res.EnsureSuccessStatusCode();
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        return json.GetProperty("data").GetProperty("token").GetString()!;
    }

    private async Task<HttpResponseMessage> Post(string url, string token, object? cuerpo = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(cuerpo ?? new { }) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(req);
    }

    private async Task<HttpResponseMessage> Get(string url, string token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(req);
    }

    private Task<List<NotificationLog>> LogsAsync(long inspeccionId) =>
        ConDb(db => db.NotificationLogs.AsNoTracking().Where(l => l.InspeccionId == inspeccionId).OrderBy(l => l.Id).ToListAsync());

    [Fact]
    public async Task Notificar_encola_un_correo_por_persona_con_correo_y_la_cola_los_envia()
    {
        var (id, localId) = await CrearAsync();
        var rosa = await Login(EmailRosa);

        var res = await Post($"/api/v1/inspecciones/{localId}/notificar", rosa);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Se enviaron 2 notificaciones", json.GetProperty("message").GetString());
        // El resumen ya no expone el correo de cada destinatario.
        Assert.False(json.GetProperty("data").GetProperty("detalles")[0].TryGetProperty("email", out _));

        var logs = await LogsAsync(id);
        Assert.Equal(2, logs.Count(l => l.Canal == "email" && l.Estado == "queued"));
        // Pedro tiene usuario y un dispositivo, pero el push aún no está configurado.
        var pushLog = Assert.Single(logs, l => l.Canal == "push");
        Assert.Equal("error", pushLog.Estado);

        Assert.True(await ProcesarColaAsync() >= 2);

        // Historial de la campanita: a quién, a qué correo, su rol, cuándo y quién lo envió.
        using (var req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/inspecciones/{localId}/notificaciones"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", rosa);
            var historial = (await (await _client.SendAsync(req)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
            var dePedro = Assert.Single(historial.EnumerateArray(), h => h.GetProperty("correo").GetString() == EmailPedro);
            Assert.Equal("sent", dePedro.GetProperty("estado").GetString());
            Assert.Equal("responsable", dePedro.GetProperty("rol").GetString());
            Assert.Equal(JsonValueKind.String, dePedro.GetProperty("enviado_at").ValueKind);
            Assert.False(string.IsNullOrEmpty(dePedro.GetProperty("enviado_por").GetString()));
        }

        bool DeEsta(MimeMessage m) => m.HtmlBody!.Contains($"/mis-inspecciones/{id}\"");
        // Pedro tiene usuario: el aviso va al correo de su usuario, no al de su ficha.
        Assert.DoesNotContain(_factory.Correo.Para(CorreoPedro), DeEsta);
        var correo = Assert.Single(_factory.Correo.Para(EmailPedro), DeEsta);
        Assert.Equal("⚠ Hallazgos Pendientes - Empresa de prueba · 07/11/2026", correo.Subject);
        var html = correo.HtmlBody!;
        Assert.Contains("Hola <strong>Pedro Ríos</strong>", html);
        Assert.Contains("Extintor &lt;b&gt;vencido&lt;/b&gt;", html);
        Assert.DoesNotContain("<b>vencido</b>", html);
        Assert.Contains("Responsable del Resultado", html);
        Assert.Contains($"https://app.prueba.test/mis-inspecciones/{id}", html);
        // Guardada en UTC (15:52), se muestra en hora de Lima.
        Assert.Contains("07/11/2026 10:52 AM", html);
        Assert.Contains("Fecha límite:</strong> 14/11/2026", html);
        Assert.Contains("badge-vencido", html);
        Assert.DoesNotContain("Levantamiento", html);
        Assert.Contains("cid:", html);
        Assert.Single(_factory.Correo.Para(CorreoVera), DeEsta);

        var enviados = (await LogsAsync(id)).Where(l => l.Canal == "email").ToList();
        Assert.All(enviados, l =>
        {
            Assert.Equal("sent", l.Estado);
            Assert.Equal(1, l.Intentos);
            Assert.Null(l.ProximoIntentoAt);
            Assert.Contains("\"sent_at\"", l.Detalles);
        });
    }

    [Fact]
    public async Task Felicita_cuando_todos_los_hallazgos_estan_cerrados()
    {
        var (id, localId) = await CrearAsync(estado: "Cerrado", fotoFinalEstado: "aprobada", descripcion: "Felicitar");
        await Post($"/api/v1/inspecciones/{localId}/notificar", await Login(EmailRosa));
        await ProcesarColaAsync();

        var correo = _factory.Correo.Para(CorreoVera).Single(m => m.HtmlBody!.Contains("Felicitar"));
        Assert.Contains("✓ Inspección Completada", correo.Subject);
        Assert.Contains("Gracias por tu compromiso", correo.HtmlBody);
        Assert.Contains("Responsable del Resultado", correo.HtmlBody);
        Assert.NotEmpty(await LogsAsync(id));
    }

    [Fact]
    public async Task Omite_a_quien_tiene_una_foto_final_pendiente_de_revisar()
    {
        var (id, localId) = await CrearAsync(fotoFinalEstado: "pendiente");
        var res = await Post($"/api/v1/inspecciones/{localId}/notificar", await Login(EmailRosa));
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, json.GetProperty("data").GetProperty("enviadas").GetInt32());

        var logs = await LogsAsync(id);
        Assert.Equal(2, logs.Count(l => l.Estado == "omitted"));
        Assert.DoesNotContain(logs, l => l.Estado == "queued");
    }

    [Fact]
    public async Task Tras_validar_una_foto_omite_a_quien_aun_no_subio_la_foto_final()
    {
        var (id, _) = await CrearAsync(fotoFinalEstado: null);
        var pedro = await ConDb(db => db.Personal.Where(p => p.Dni == "55500001").Select(p => p.Id).SingleAsync());

        var resumen = await ConDb(async db =>
        {
            using var scope = _factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<INotificador>().NotificarPersonasAsync(id, [pedro], CancellationToken.None);
        });

        Assert.Equal(0, resumen.Enviadas);
        var log = Assert.Single(await LogsAsync(id));
        Assert.Equal(("omitted", pedro), (log.Estado, log.PersonalId!.Value));
    }

    [Fact]
    public async Task Solo_el_creador_un_inspector_o_un_administrador_pueden_notificar()
    {
        var (id, localId) = await CrearAsync();
        var otro = await Login(BaseDePruebaFixture.EmailOtro);
        var res = await Post($"/api/v1/inspecciones/{localId}/notificar", otro);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Empty(await LogsAsync(id));

        var noExiste = await Post($"/api/v1/inspecciones/{Guid.NewGuid()}/notificar", otro);
        Assert.Equal(HttpStatusCode.NotFound, noExiste.StatusCode);

        var admin = await Login(BaseDePruebaFixture.EmailAdmin);
        Assert.Equal(HttpStatusCode.OK, (await Post($"/api/v1/inspecciones/{localId}/notificar", admin)).StatusCode);
    }

    [Fact]
    public async Task Un_correo_fallido_se_reintenta_y_tras_tres_intentos_queda_en_error()
    {
        // Vacía la cola de otras pruebas, para que el fallo provocado caiga en este correo.
        await ProcesarColaAsync();
        var (id, localId) = await CrearAsync(descripcion: "Reintentos");
        await Post($"/api/v1/inspecciones/{localId}/notificar", await Login(EmailRosa));
        // Deja solo el correo de Vera en la cola, para controlar los fallos uno por uno.
        await ConDb(db => db.NotificationLogs
            .Where(l => l.InspeccionId == id && l.Canal == "email" && l.PersonalId != db.Personal.Where(p => p.Dni == "55500002").Select(p => p.Id).First())
            .ExecuteDeleteAsync());

        for (var intento = 1; intento <= 3; intento++)
        {
            _factory.Correo.FallosPendientes = 1;
            await ProcesarColaAsync();
            var log = (await LogsAsync(id)).Single(l => l.Canal == "email");
            Assert.Equal(intento, log.Intentos);
            Assert.Equal("SMTP no disponible", log.Motivo);
            if (intento < 3)
            {
                Assert.Equal("retrying", log.Estado);
                Assert.True(log.ProximoIntentoAt > DateTime.UtcNow.AddSeconds(20));
                // Adelanta el reintento en vez de esperar.
                await ConDb(db => db.NotificationLogs.Where(l => l.Id == log.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(l => l.ProximoIntentoAt, DateTime.UtcNow.AddSeconds(-1))));
            }
            else
            {
                Assert.Equal("error", log.Estado);
                Assert.Null(log.ProximoIntentoAt);
            }
        }

        _factory.Correo.FallosPendientes = 0;
        await ProcesarColaAsync();
        Assert.DoesNotContain(_factory.Correo.Para(CorreoVera), m => m.HtmlBody!.Contains("Reintentos"));
    }

    [Fact]
    public async Task Un_correo_de_una_inspeccion_borrada_no_se_envia()
    {
        var (id, localId) = await CrearAsync(descripcion: "Borrada antes de enviar");
        await Post($"/api/v1/inspecciones/{localId}/notificar", await Login(EmailRosa));
        await ConDb(db => db.Inspecciones.Where(i => i.Id == id).ExecuteUpdateAsync(s => s.SetProperty(i => i.DeletedAt, DateTime.UtcNow)));

        await ProcesarColaAsync();

        Assert.DoesNotContain(_factory.Correo.Enviados, m => m.HtmlBody!.Contains("Borrada antes de enviar"));
        Assert.All((await LogsAsync(id)).Where(l => l.Canal == "email"), l => Assert.Equal("omitted", l.Estado));

        // Las pruebas de descarga esperan una sola inspección borrada: esta se elimina del todo.
        await ConDb(db => db.NotificationLogs.Where(l => l.InspeccionId == id).ExecuteDeleteAsync());
        await ConDb(db => db.Inspecciones.IgnoreQueryFilters().Where(i => i.Id == id).ExecuteDeleteAsync());
    }

    [Fact]
    public async Task Masivas_valida_los_ids_y_procesa_solo_las_inspecciones_propias()
    {
        var rosa = await Login(EmailRosa);
        var invalido = await Post("/api/v1/notificaciones/masivas", rosa, new { inspeccion_ids = new object[] { 999999999, "x" } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalido.StatusCode);
        var errores = (await invalido.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.True(errores.TryGetProperty("inspeccion_ids.0", out _));
        Assert.True(errores.TryGetProperty("inspeccion_ids.1", out _));

        var sinCampo = await Post("/api/v1/notificaciones/masivas", rosa, new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, sinCampo.StatusCode);

        var (propia, _) = await CrearAsync();
        var ajena = await ConDb(db => db.Inspecciones.Where(i => i.LocalId == BaseDePruebaFixture.LocalIdAjena).Select(i => i.Id).SingleAsync());
        var res = await Post("/api/v1/notificaciones/masivas", rosa, new { inspeccion_ids = new[] { propia, ajena } });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var data = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(1, data.GetProperty("inspecciones_procesadas").GetInt32());
        Assert.Equal(2, data.GetProperty("total_enviadas").GetInt32());
    }

    [Fact]
    public async Task Un_dispositivo_queda_solo_para_el_ultimo_usuario_que_lo_registra()
    {
        var token = "dispositivo-" + Guid.NewGuid().ToString("N");
        var rosa = await Login(EmailRosa);
        var pedro = await Login(EmailPedro);

        var registro = await Post("/api/v1/push-notifications/register", rosa, new { token, platform = "android", device_id = "equipo-1" });
        Assert.Equal(HttpStatusCode.OK, registro.StatusCode);
        var data = (await registro.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(token, data.GetProperty("token").GetString());
        Assert.True(data.GetProperty("active").GetBoolean());

        await Post("/api/v1/push-notifications/register", pedro, new { token, platform = "android" });

        var deRosa = (await (await Get("/api/v1/push-notifications/tokens", rosa)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.DoesNotContain(deRosa.EnumerateArray(), t => t.GetProperty("token").GetString() == token);
        var dePedro = (await (await Get("/api/v1/push-notifications/tokens", pedro)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Contains(dePedro.EnumerateArray(), t => t.GetProperty("token").GetString() == token);

        var baja = await Post("/api/v1/push-notifications/deactivate", pedro, new { token });
        Assert.Equal("Token desactivado", (await baja.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());
    }

    [Theory]
    [InlineData(null, "android")]
    [InlineData("abc", "windows")]
    public async Task Registrar_un_dispositivo_valida_los_datos(string? token, string platform)
    {
        var res = await Post("/api/v1/push-notifications/register", await Login(EmailRosa), new { token, platform });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        var errores = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.True(errores.TryGetProperty(token is null ? "token" : "platform", out _));
    }
}
