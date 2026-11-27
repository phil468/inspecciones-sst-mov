using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Insst.Api.Controllers;
using Insst.Api.Data;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Insst.Api.Tests;

/// <summary>
/// Sede escrita a mano, responsable del registro, firma guardada con consentimiento, auditoría
/// de inspecciones (solo administrador) y versión publicada de la app Android.
/// </summary>
[Collection("api")]
public class FirmaAuditoriaTests : IClassFixture<ApiSinLimiteFactory>
{
    private const string Png = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";
    private const string EmailInspector = "inspector-auditoria@prueba.test";

    private readonly ApiSinLimiteFactory _factory;
    private readonly HttpClient _client;
    private readonly long _empresaId;
    private readonly long _ficha;

    public FirmaAuditoriaTests(ApiSinLimiteFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _empresaId = db.Empresas.Select(e => e.Id).First();

        if (!db.Users.Any(u => u.Email == EmailInspector))
        {
            var permisos = new[] { "view", "create", "update", "delete" }
                .Select(a => db.Permissions.FirstOrDefault(p => p.Name == "inspecciones." + a)
                    ?? new Permission { Name = "inspecciones." + a, Resource = "inspecciones", Action = a })
                .ToList();
            var rol = new Role { Name = "Inspector de auditoría" };
            foreach (var p in permisos) rol.RolePermissions.Add(new RolePermission { Permission = p });
            var ficha = new Personal { Dni = "AUDIT-01", Nombres = "Rosa", ApellidoPaterno = "Quispe", EmpresaId = _empresaId, Inspector = true };
            db.Users.Add(new User
            {
                Name = "Rosa Quispe", Email = EmailInspector, Password = BaseDePruebaFixture.HashLaravel, Activo = true,
                Personal = ficha, UserRoles = [new UserRole { Role = rol }],
            });
            db.SaveChanges();
        }
        _ficha = db.Personal.First(p => p.Dni == "AUDIT-01").Id;
    }

    private async Task<string> Login(string email)
    {
        var res = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = BaseDePruebaFixture.Password });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("token").GetString()!;
    }

    private async Task<HttpResponseMessage> Enviar(HttpMethod metodo, string url, string token, object? cuerpo = null)
    {
        using var req = new HttpRequestMessage(metodo, url);
        if (cuerpo is not null) req.Content = JsonContent.Create(cuerpo);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(req);
    }

    private async Task<JsonElement> Subir(string token, object inspeccion)
    {
        var res = await Enviar(HttpMethod.Post, "/api/v1/sync/inspecciones", token, new { inspecciones = new[] { inspeccion } });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var data = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Empty(data.GetProperty("errores").EnumerateArray());
        return Assert.Single(data.GetProperty("sincronizados").EnumerateArray());
    }

    [Fact]
    public async Task Sede_escrita_y_responsable_del_registro_se_guardan_y_quedan_en_la_auditoria()
    {
        var token = await Login(EmailInspector);
        var localId = Guid.NewGuid().ToString();
        var hallazgo = Guid.NewGuid().ToString();
        object Datos(long? version, string descripcion, string estado) => new
        {
            local_id = localId, empresa_id = _empresaId, tipo_inspeccion = "No Planeada", version,
            fundo_id = (long?)null, sede_otro = "  Almacén temporal Lurín ",
            fecha_hora_inspeccion = "2026-11-20T15:30:00.000Z",
            inspectores = new[] { new { personal_id = _ficha } },
            responsable_registro = new { personal_id = _ficha, fecha_firma = "2026-11-20", firma_digital = Png },
            resultados = new[]
            {
                new { local_id = hallazgo, descripcion, nivel_riesgo = "Alto", estado, fecha_limite = "2026-11-30" },
            },
        };

        var creada = await Subir(token, Datos(null, "Escalera sin baranda", "Abierto"));
        var id = creada.GetProperty("server_id").GetInt64();
        await Subir(token, Datos(creada.GetProperty("version").GetInt64(), "Escalera sin baranda lateral", "Abierto"));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var inspeccion = await db.Inspecciones.Include(i => i.ResponsableRegistro).SingleAsync(i => i.Id == id);
        Assert.Equal("Almacén temporal Lurín", inspeccion.SedeOtro);
        Assert.Equal(_ficha, inspeccion.ResponsableRegistro!.PersonalId);
        Assert.Equal(Png, inspeccion.ResponsableRegistro.FirmaDigital);
        Assert.Equal(new DateOnly(2026, 11, 20), inspeccion.ResponsableRegistro.FechaFirma);

        var historial = await db.AuditoriaInspecciones.Where(a => a.InspeccionId == id).OrderBy(a => a.Id).ToListAsync();
        Assert.Equal(["creada", "actualizada"], historial.Select(a => a.Accion));
        Assert.All(historial, a => Assert.Equal("Rosa Quispe", a.Usuario));
        Assert.Contains("Sede: Almacén temporal Lurín (escrita)", historial[0].Detalle);
        Assert.Contains("Hallazgo #1 agregado", historial[0].Detalle);
        Assert.Contains("Responsable del registro: Rosa Quispe", historial[0].Detalle);
        Assert.Contains("Hallazgo #1 · descripción: Escalera sin baranda → Escalera sin baranda lateral", historial[1].Detalle);

        // Solo el administrador consulta la auditoría.
        var noAdmin = await Enviar(HttpMethod.Get, $"/api/v1/auditoria/inspecciones?inspeccion_id={id}", token);
        Assert.Equal(HttpStatusCode.Forbidden, noAdmin.StatusCode);
        var admin = await Login(BaseDePruebaFixture.EmailAdmin);
        var res = await Enviar(HttpMethod.Get, $"/api/v1/auditoria/inspecciones?inspeccion_id={id}", admin);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var cuerpo = await res.Content.ReadFromJsonAsync<JsonElement>();
        var filas = cuerpo.GetProperty("data").EnumerateArray().ToList();
        Assert.Equal(2, filas.Count);
        Assert.Equal("actualizada", filas[0].GetProperty("accion").GetString()); // la más reciente primero
        Assert.Equal("Almacén temporal Lurín", filas[0].GetProperty("sede").GetString());
    }

    [Fact]
    public async Task La_firma_solo_se_guarda_con_consentimiento_y_se_puede_borrar()
    {
        var token = await Login(EmailInspector);

        var inicial = (await (await Enviar(HttpMethod.Get, "/api/v1/mi-firma", token)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var version = inicial.GetProperty("version").GetString();
        Assert.Contains("29733", inicial.GetProperty("texto").GetString());

        var sinConsentimiento = await Enviar(HttpMethod.Put, "/api/v1/mi-firma", token, new { firma = Png, consentimiento = false, version });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, sinConsentimiento.StatusCode);
        var noImagen = await Enviar(HttpMethod.Put, "/api/v1/mi-firma", token, new { firma = "data:image/png;base64,AAAA", consentimiento = true, version });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noImagen.StatusCode);

        var guardada = await Enviar(HttpMethod.Put, "/api/v1/mi-firma", token, new { firma = Png, consentimiento = true, version });
        Assert.Equal(HttpStatusCode.OK, guardada.StatusCode);
        var datos = (await (await Enviar(HttpMethod.Get, "/api/v1/mi-firma", token)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.True(datos.GetProperty("tiene").GetBoolean());
        Assert.Equal(Png, datos.GetProperty("firma").GetString());

        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Delete, "/api/v1/mi-firma", token)).StatusCode);
        datos = (await (await Enviar(HttpMethod.Get, "/api/v1/mi-firma", token)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.False(datos.GetProperty("tiene").GetBoolean());
        using var scope = _factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().FirmasGuardadas.AnyAsync(f => f.PersonalId == _ficha));
    }

    [Fact]
    public async Task Quien_registra_guarda_y_reutiliza_la_firma_de_otra_persona_salvo_la_que_ella_guardo()
    {
        long otra;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var ficha = db.Personal.FirstOrDefault(p => p.Dni == "AUDIT-02");
            if (ficha is null)
            {
                ficha = new Personal { Dni = "AUDIT-02", Nombres = "Luis", ApellidoPaterno = "Huamán", EmpresaId = _empresaId };
                db.Personal.Add(ficha);
                db.SaveChanges();
            }
            otra = ficha.Id;
        }
        var inspector = await Login(EmailInspector);
        var admin = await Login(BaseDePruebaFixture.EmailAdmin);
        var version = MiFirmaController.VersionConsentimiento;

        var sinConsentimiento = await Enviar(HttpMethod.Put, $"/api/v1/firmas-guardadas/{otra}", inspector, new { firma = Png, consentimiento = false, version });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, sinConsentimiento.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Put, $"/api/v1/firmas-guardadas/{otra}", inspector, new { firma = Png, consentimiento = true, version })).StatusCode);

        var lista = (await (await Enviar(HttpMethod.Get, $"/api/v1/firmas-guardadas?ids={otra},{_ficha}", inspector)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("data").EnumerateArray().ToList();
        var deOtra = Assert.Single(lista, f => f.GetProperty("personal_id").GetInt64() == otra);
        Assert.Equal(Png, deOtra.GetProperty("firma").GetString());
        Assert.False(deOtra.GetProperty("guardada_por_la_persona").GetBoolean());

        // La firma que la persona guardó desde su cuenta solo la cambia ella.
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Put, "/api/v1/mi-firma", inspector, new { firma = Png, consentimiento = true, version })).StatusCode);
        var ajena = await Enviar(HttpMethod.Put, $"/api/v1/firmas-guardadas/{_ficha}", admin, new { firma = Png, consentimiento = true, version });
        Assert.Equal(HttpStatusCode.Conflict, ajena.StatusCode);

        // Solo el administrador borra firmas de otras personas.
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Delete, $"/api/v1/firmas-guardadas/{otra}", inspector)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Delete, $"/api/v1/firmas-guardadas/{otra}", admin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Delete, "/api/v1/mi-firma", inspector)).StatusCode);
    }

    [Fact]
    public async Task Los_responsables_del_sistema_reciben_el_reporte_y_solo_el_admin_los_gestiona()
    {
        var inspector = await Login(EmailInspector);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Get, "/api/v1/destinatarios-sistema", inspector)).StatusCode);

        var admin = await Login(BaseDePruebaFixture.EmailAdmin);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Enviar(HttpMethod.Post, "/api/v1/destinatarios-sistema", admin, new { email = "no-es-correo" })).StatusCode);
        var creado = await Enviar(HttpMethod.Post, "/api/v1/destinatarios-sistema", admin, new { email = " Sistemas.Prueba@Movitecnica.test ", nombre = "Sistemas" });
        Assert.Equal(HttpStatusCode.OK, creado.StatusCode);
        var id = (await creado.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Enviar(HttpMethod.Post, "/api/v1/destinatarios-sistema", admin, new { email = "sistemas.prueba@movitecnica.test" })).StatusCode);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var para = await Insst.Api.Services.Salud.Destinatarios.ObtenerAsync(db, new Insst.Api.Services.Salud.OpcionesSalud(), CancellationToken.None);
            Assert.Contains("sistemas.prueba@movitecnica.test", para);
        }

        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Put, $"/api/v1/destinatarios-sistema/{id}", admin, new { activo = false })).StatusCode);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var para = await Insst.Api.Services.Salud.Destinatarios.ObtenerAsync(db, new Insst.Api.Services.Salud.OpcionesSalud(), CancellationToken.None);
            Assert.DoesNotContain("sistemas.prueba@movitecnica.test", para);
        }
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Delete, $"/api/v1/destinatarios-sistema/{id}", admin)).StatusCode);
    }

    [Fact]
    public void El_reporte_diario_se_programa_a_la_hora_de_Lima()
    {
        // 12:00 UTC = 07:00 en Lima: el siguiente es mañana a las 07:00.
        Assert.Equal(TimeSpan.FromHours(24), Insst.Api.Services.Salud.ReporteDiario.HastaLaProxima(new DateTime(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc), 7));
        // 10:00 UTC = 05:00 en Lima: faltan 2 horas.
        Assert.Equal(TimeSpan.FromHours(2), Insst.Api.Services.Salud.ReporteDiario.HastaLaProxima(new DateTime(2026, 11, 27, 10, 0, 0, DateTimeKind.Utc), 7));
    }

    [Fact]
    public async Task Sin_apk_publicado_la_version_android_viene_vacia()
    {
        var res = await _client.GetAsync("/api/v1/app/android");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var data = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.True(data.ValueKind is JsonValueKind.Null || data.GetProperty("url").GetString()!.StartsWith("/descargas/"));
    }
}
