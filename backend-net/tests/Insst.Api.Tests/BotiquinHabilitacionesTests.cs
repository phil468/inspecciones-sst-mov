using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services;
using Insst.Api.Services.Notificaciones;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Insst.Api.Tests;

/// <summary>
/// Habilitación temporal para inspeccionar botiquines y correos del módulo. Sofía es supervisora
/// con permisos de botiquines; Héctor es personal sin ningún permiso, a quien ella habilita.
/// </summary>
[Collection("api")]
public class BotiquinHabilitacionesTests : IClassFixture<ApiNotificacionesFactory>
{
    private const string EmailSofia = "sofia.botiquin@prueba.test";
    private const string EmailHector = "hector.botiquin@prueba.test";
    private const string EmailSsomac = "ssomac.botiquin@prueba.test";
    private readonly ApiNotificacionesFactory _factory;
    private readonly HttpClient _client;
    private readonly long _hectorId;

    public BotiquinHabilitacionesTests(ApiNotificacionesFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!db.Users.Any(u => u.Email == EmailSofia))
        {
            var supervisor = db.Roles.FirstOrDefault(r => r.Name == "Supervisor") ?? new Role { Name = "Supervisor" };
            var permisos = db.Permissions.Where(p => p.Name.StartsWith("botiquines.")).ToList();
            var botiquines = new Role { Name = "Botiquines Sofía", RolePermissions = permisos.Select(p => new RolePermission { Permission = p }).ToList() };
            var ficha = new Personal { Dni = "70707070", Nombres = "Héctor", ApellidoPaterno = "Habilitado" };
            db.AddRange(
                new User
                {
                    Name = "Sofía", Email = EmailSofia, Password = BaseDePruebaFixture.HashLaravel,
                    UserRoles = [new UserRole { Role = supervisor }, new UserRole { Role = botiquines }],
                },
                new User
                {
                    Name = "Héctor", Email = EmailHector, Password = BaseDePruebaFixture.HashLaravel, Personal = ficha,
                    UserRoles = [new UserRole { Role = db.Roles.First(r => r.Name == "Personal") }],
                },
                new DestinatarioSistema { Email = EmailSsomac, Nombre = "SSOMAC", ReporteSistema = false, AvisosBotiquin = true });
            db.SaveChanges();
        }
        _hectorId = db.Personal.First(p => p.Dni == "70707070").Id;
        db.BotiquinHabilitaciones.ExecuteDelete(); // cada prueba parte sin habilitaciones
    }

    private static DateOnly Hoy => EstadosHallazgo.HoyLima();
    private static DateOnly FinDeMes => new(Hoy.Year, Hoy.Month, DateTime.DaysInMonth(Hoy.Year, Hoy.Month));

    private async Task<string> Login(string email)
    {
        var res = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = BaseDePruebaFixture.Password });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("token").GetString()!;
    }

    private async Task<(HttpStatusCode Status, JsonElement Json)> Enviar(HttpMethod metodo, string url, string token, object? cuerpo = null)
    {
        using var req = new HttpRequestMessage(metodo, "/api/v1/" + url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (cuerpo is not null) req.Content = JsonContent.Create(cuerpo);
        var res = await _client.SendAsync(req);
        var texto = await res.Content.ReadAsStringAsync();
        return (res.StatusCode, texto.Length == 0 ? default : JsonDocument.Parse(texto).RootElement.Clone());
    }

    private async Task ConDb(Func<AppDbContext, Task> accion)
    {
        using var scope = _factory.Services.CreateScope();
        await accion(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<long> Botiquin(string sofia, string codigo)
    {
        var (_, json) = await Enviar(HttpMethod.Post, "botiquines", sofia, new { codigo, tipo = "portatil", placa = codigo + "-P" });
        return json.GetProperty("data").GetProperty("id").GetInt64();
    }

    /// <summary>Inspección con todo en su mínimo; «vence» cambia la fecha de los insumos que la controlan y «cantidad» la cantidad del alcohol.</summary>
    private async Task<object> Inspeccion(string token, long botiquinId, DateOnly? venceAlcohol = null, int? cantidadAlcohol = null)
    {
        var (_, ins) = await Enviar(HttpMethod.Get, "botiquin-insumos?tipo=portatil&solo_activos=1", token);
        var items = ins.GetProperty("data").EnumerateArray().Select(i =>
        {
            var alcohol = i.GetProperty("nombre").GetString() == "Alcohol";
            var vence = alcohol && venceAlcohol is { } v ? v : Hoy.AddYears(1);
            return new
            {
                insumo_id = i.GetProperty("id").GetInt64(),
                cantidad = alcohol && cantidadAlcohol is { } c ? c : i.GetProperty("minimo").GetInt32(),
                fecha_vencimiento = i.GetProperty("controla_vencimiento").GetBoolean() ? vence.ToString("yyyy-MM-dd") : null,
            };
        }).ToArray();
        var foto = "data:image/png;base64," + Convert.ToBase64String(EtiquetasQr.Png("foto", 4));
        return new { local_id = Guid.NewGuid().ToString(), botiquin_id = botiquinId, items, foto };
    }

    private Task<int> Cola() => _factory.Services.GetRequiredService<ColaCorreos>().ProcesarAsync(CancellationToken.None);

    [Fact]
    public async Task Una_persona_habilitada_inspecciona_solo_lo_que_le_asignaron_y_hasta_su_fecha()
    {
        var sofia = await Login(EmailSofia);
        var hector = await Login(EmailHector);
        var suyo = await Botiquin(sofia, "T-HAB-1");
        var ajeno = await Botiquin(sofia, "T-HAB-2");

        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Get, "botiquines", hector)).Status);

        var (creada, json) = await Enviar(HttpMethod.Post, "botiquin-habilitaciones", sofia,
            new { personal_id = _hectorId, botiquin_ids = new[] { suyo } });
        Assert.Equal(HttpStatusCode.Created, creada);
        Assert.True(json.GetProperty("data").GetProperty("tiene_usuario").GetBoolean());
        Assert.Equal(FinDeMes.ToString("yyyy-MM-dd"), json.GetProperty("data").GetProperty("hasta").GetString());

        // Sin volver a iniciar sesión ya puede, solo con lo suyo.
        var (_, mias) = await Enviar(HttpMethod.Get, "botiquin-habilitaciones/mias", hector);
        Assert.True(mias.GetProperty("data").GetProperty("activa").GetBoolean());
        Assert.False(mias.GetProperty("data").GetProperty("puede_habilitar").GetBoolean());
        var (ok, lista) = await Enviar(HttpMethod.Get, "botiquines?solo_activos=1", hector);
        Assert.Equal(HttpStatusCode.OK, ok);
        Assert.Equal("T-HAB-1", Assert.Single(lista.GetProperty("data").EnumerateArray()).GetProperty("codigo").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await Enviar(HttpMethod.Get, $"botiquines/{ajeno}", hector)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Enviar(HttpMethod.Get, "botiquines/codigo/T-HAB-2", hector)).Status);

        var (rechazada, _) = await Enviar(HttpMethod.Post, "botiquin-inspecciones", hector, await Inspeccion(hector, ajeno));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rechazada);
        var (hecha, _) = await Enviar(HttpMethod.Post, "botiquin-inspecciones", hector, await Inspeccion(hector, suyo));
        Assert.Equal(HttpStatusCode.Created, hecha);

        // Habilitado no es lo mismo que administrar: ni catálogo, ni borrar, ni habilitar a otros.
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Post, "botiquines", hector, new { codigo = "X", tipo = "fijo" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Post, "botiquin-habilitaciones", hector, new { personal_id = _hectorId })).Status);

        // Al pasar la fecha deja de tener acceso.
        await ConDb(db => db.BotiquinHabilitaciones.ExecuteUpdateAsync(s => s.SetProperty(h => h.Hasta, Hoy.AddDays(-1))));
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Get, "botiquines", hector)).Status);
    }

    [Fact]
    public async Task Se_puede_quitar_y_no_pasa_de_fin_de_mes()
    {
        var sofia = await Login(EmailSofia);
        var hector = await Login(EmailHector);

        var (tarde, jTarde) = await Enviar(HttpMethod.Post, "botiquin-habilitaciones", sofia,
            new { personal_id = _hectorId, hasta = FinDeMes.AddDays(1).ToString("yyyy-MM-dd") });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tarde);
        Assert.True(jTarde.GetProperty("errors").TryGetProperty("hasta", out _));
        // Un campo mal enviado no debe abrir todos los botiquines.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Enviar(HttpMethod.Post, "botiquin-habilitaciones", sofia,
            new { personal_id = _hectorId, botiquin_ids = (long[]?)null })).Status);

        // Dos veces lo mismo: se actualiza la fecha, no se duplica.
        await Enviar(HttpMethod.Post, "botiquin-habilitaciones", sofia, new { personal_id = _hectorId });
        await Enviar(HttpMethod.Post, "botiquin-habilitaciones", sofia, new { personal_id = _hectorId, hasta = Hoy.ToString("yyyy-MM-dd") });
        var (_, lista) = await Enviar(HttpMethod.Get, "botiquin-habilitaciones", sofia);
        var fila = Assert.Single(lista.GetProperty("data").EnumerateArray());
        Assert.Equal(Hoy.ToString("yyyy-MM-dd"), fila.GetProperty("hasta").GetString());
        Assert.Equal("Sofía", fila.GetProperty("habilitado_por").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Get, "botiquines", hector)).Status);

        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Delete, $"botiquin-habilitaciones/{fila.GetProperty("id").GetInt64()}", sofia)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Get, "botiquines", hector)).Status);
    }

    [Fact]
    public async Task Solo_habilita_un_administrador_o_supervisor_con_acceso_a_botiquines()
    {
        // Administrador sin permisos de botiquines, y personal común.
        foreach (var email in new[] { BaseDePruebaFixture.EmailAdmin, EmailHector })
            Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Get, "botiquin-habilitaciones/personas?buscar=hector", await Login(email))).Status);
        var sofia = await Login(EmailSofia);
        var (_, json) = await Enviar(HttpMethod.Get, "botiquin-habilitaciones/personas?buscar=habilitado hec", sofia);
        var persona = Assert.Single(json.GetProperty("data").EnumerateArray());
        Assert.Equal("Héctor Habilitado", persona.GetProperty("persona").GetString());
        Assert.False(persona.TryGetProperty("dni", out _));
    }

    [Fact]
    public async Task Una_inspeccion_no_conforme_avisa_por_correo_a_SSOMAC()
    {
        var sofia = await Login(EmailSofia);
        var id = await Botiquin(sofia, "T-AVISO-1");
        var (s, _) = await Enviar(HttpMethod.Post, "botiquin-inspecciones", sofia, await Inspeccion(sofia, id, cantidadAlcohol: 0));
        Assert.Equal(HttpStatusCode.Created, s);

        // La lista del mes también dice cuántos insumos faltan.
        var (_, mes) = await Enviar(HttpMethod.Get, $"botiquin-inspecciones?botiquinId={id}", sofia);
        Assert.Contains(mes.GetProperty("data").EnumerateArray(),
            i => i.GetProperty("codigo").GetString() == "T-AVISO-1" && i.GetProperty("faltantes").GetInt32() == 1);

        while (await Cola() > 0) { }
        var correo = Assert.Single(_factory.Correo.Para(EmailSsomac), m => m.Subject.Contains("T-AVISO-1"));
        Assert.Contains("Alcohol", correo.HtmlBody);
        Assert.Contains("Bajo el mínimo", correo.HtmlBody);
        Assert.Contains("https://app.prueba.test/inspeccion-botiquines/", correo.HtmlBody);
        Assert.DoesNotContain("{{", correo.HtmlBody);
    }

    [Fact]
    public async Task Los_vencimientos_se_avisan_una_vez_con_dos_meses_de_anticipacion()
    {
        var sofia = await Login(EmailSofia);
        var pronto = await Botiquin(sofia, "T-VENCE-1");
        var lejos = await Botiquin(sofia, "T-VENCE-2");
        await Enviar(HttpMethod.Post, "botiquin-inspecciones", sofia, await Inspeccion(sofia, pronto, venceAlcohol: Hoy.AddMonths(1)));
        await Enviar(HttpMethod.Post, "botiquin-inspecciones", sofia, await Inspeccion(sofia, lejos, venceAlcohol: Hoy.AddMonths(3)));

        await ConDb(async db => Assert.Equal(1, await CorreosBotiquin.EncolarVencimientosAsync(db, Hoy, default)));
        await ConDb(async db => Assert.Equal(0, await CorreosBotiquin.EncolarVencimientosAsync(db, Hoy, default)));
        while (await Cola() > 0) { }
        var correo = Assert.Single(_factory.Correo.Para(EmailSsomac), m => m.Subject.Contains("por vencer"));
        Assert.Contains("T-VENCE-1", correo.HtmlBody);
        Assert.DoesNotContain("T-VENCE-2", correo.HtmlBody);

        // Un mes y pico después le toca al otro.
        await ConDb(async db => Assert.Equal(1, await CorreosBotiquin.EncolarVencimientosAsync(db, Hoy.AddMonths(1), default)));
    }
}
