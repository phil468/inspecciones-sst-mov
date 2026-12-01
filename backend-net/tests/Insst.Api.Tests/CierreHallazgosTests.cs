using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Insst.Api.Tests;

/// <summary>
/// Estados Abierto / Cerrado: cerrar exige la foto final; un hallazgo cerrado no se edita y, con todos
/// cerrados, la inspección tampoco. Solo el administrador modifica o reabre.
/// </summary>
[Collection("api")]
public class CierreHallazgosTests : IClassFixture<ApiSinLimiteFactory>
{
    private const string Png = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";
    private const string EmailInspector = "inspector-cierre@prueba.test";

    private readonly HttpClient _client;
    private readonly ApiSinLimiteFactory _factory;
    private readonly long _empresaId;
    private readonly long _ficha;

    public CierreHallazgosTests(ApiSinLimiteFactory factory)
    {
        _client = factory.CreateClient();
        _factory = factory;
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _empresaId = db.Empresas.Select(e => e.Id).First();

        if (!db.Users.Any(u => u.Email == EmailInspector))
        {
            var permisos = new[] { "view", "create", "update" }
                .Select(a => db.Permissions.FirstOrDefault(p => p.Name == "inspecciones." + a)
                    ?? new Permission { Name = "inspecciones." + a, Resource = "inspecciones", Action = a })
                .ToList();
            var rol = new Role { Name = "Inspector de cierre" };
            foreach (var p in permisos) rol.RolePermissions.Add(new RolePermission { Permission = p });
            var ficha = new Personal { Dni = "CIERRE-01", Nombres = "Teo", ApellidoPaterno = "Vega", EmpresaId = _empresaId, Inspector = true };
            db.Users.Add(new User
            {
                Name = EmailInspector, Email = EmailInspector, Password = BaseDePruebaFixture.HashLaravel, Activo = true,
                Personal = ficha, UserRoles = [new UserRole { Role = rol }],
            });
            db.SaveChanges();
        }
        _ficha = db.Personal.First(p => p.Dni == "CIERRE-01").Id;
    }

    private async Task<string> Login(string email)
    {
        var res = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = BaseDePruebaFixture.Password });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("token").GetString()!;
    }

    private async Task<JsonElement> Subir(string token, object inspeccion)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sync/inspecciones")
        {
            Content = JsonContent.Create(new { inspecciones = new[] { inspeccion } }),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }

    private async Task<JsonElement> Descargar(string token, string localId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sync/inspecciones/show/{localId}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }

    private object Inspeccion(string localId, long? version, params object[] resultados) => new
    {
        local_id = localId, empresa_id = _empresaId, tipo_inspeccion = "No Planeada", version,
        fecha_hora_inspeccion = "2026-11-20T15:30:00.000Z",
        inspectores = new[] { new { personal_id = _ficha } },
        resultados,
    };

    private static object Hallazgo(string localId, string descripcion, string estado, string? fotoFinal = null) => new
    {
        local_id = localId, descripcion, nivel_riesgo = "Medio", estado, fecha_limite = "2026-11-25",
        registro_fotografico_final = fotoFinal,
    };

    private static JsonElement Resultado(JsonElement inspeccion, string localId) =>
        inspeccion.GetProperty("resultados").EnumerateArray().Single(r => r.GetProperty("local_id").GetString() == localId);

    private static string Error(JsonElement data) =>
        Assert.Single(data.GetProperty("errores").EnumerateArray()).GetProperty("message").GetString()!;

    private static JsonElement Sincronizada(JsonElement data) =>
        Assert.Single(data.GetProperty("sincronizados").EnumerateArray());

    [Fact]
    public async Task Cerrar_exige_foto_final_y_lo_cerrado_solo_lo_modifica_el_administrador()
    {
        var token = await Login(EmailInspector);
        var localId = Guid.NewGuid().ToString();
        var (h1, h2) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());

        // Sin el número de registro y con un hallazgo cerrado sin foto: se rechaza.
        var sinFoto = await Subir(token, Inspeccion(localId, null, Hallazgo(h1, "Extintor", "Cerrado"), Hallazgo(h2, "Cable", "Abierto")));
        Assert.Contains("falta la foto final", Error(sinFoto));

        // Cerrado en el momento con la foto del inspector.
        var version = Sincronizada(await Subir(token, Inspeccion(localId, null,
            Hallazgo(h1, "Extintor", "Cerrado", Png), Hallazgo(h2, "Cable", "Abierto")))).GetProperty("version").GetInt64();
        var guardada = await Descargar(token, localId);
        Assert.Equal("", guardada.GetProperty("numero_registro").GetString());
        var cerrado = Resultado(guardada, h1);
        Assert.Equal("Cerrado", cerrado.GetProperty("estado").GetString());
        Assert.Equal("aprobada", cerrado.GetProperty("foto_final_estado").GetString());
        Assert.Equal(EstadosHallazgo.HoyLima().ToString("yyyy-MM-dd") + "T00:00:00.000000Z", cerrado.GetProperty("fecha_cierre").GetString());
        Assert.Equal(_ficha, cerrado.GetProperty("foto_final_aprobador_id").GetInt64());
        var abierto = Resultado(guardada, h2);
        Assert.Equal("Abierto", abierto.GetProperty("estado").GetString());
        Assert.Equal("2026-11-25T00:00:00.000000Z", abierto.GetProperty("fecha_limite").GetString());

        // El cerrado no cambia ni se borra; el abierto sí cambia.
        var editada = Sincronizada(await Subir(token, Inspeccion(localId, version,
            Hallazgo(h1, "Cambiado", "Abierto"), Hallazgo(h2, "Cable pelado", "Abierto"))));
        Assert.Equal(1, editada.GetProperty("hallazgos_bloqueados").GetInt32());
        version = editada.GetProperty("version").GetInt64();
        // Una edición que no trae el cerrado tampoco lo borra.
        version = Sincronizada(await Subir(token, Inspeccion(localId, version, Hallazgo(h2, "Cable pelado", "Abierto"))))
            .GetProperty("version").GetInt64();
        guardada = await Descargar(token, localId);
        Assert.Equal("Extintor", Resultado(guardada, h1).GetProperty("descripcion").GetString());
        Assert.Equal("Cerrado", Resultado(guardada, h1).GetProperty("estado").GetString());
        Assert.Equal("Cable pelado", Resultado(guardada, h2).GetProperty("descripcion").GetString());

        // Con todos cerrados, la inspección ya no se edita.
        version = Sincronizada(await Subir(token, Inspeccion(localId, version,
            Hallazgo(h1, "Extintor", "Cerrado", Png), Hallazgo(h2, "Cable pelado", "Cerrado", Png)))).GetProperty("version").GetInt64();
        var bloqueada = await Subir(token, Inspeccion(localId, version,
            Hallazgo(h1, "Otro texto", "Cerrado", Png), Hallazgo(h2, "Otro texto", "Abierto")));
        Assert.Contains("está cerrada", Error(bloqueada));

        // El administrador reabre un hallazgo.
        var admin = await Login(BaseDePruebaFixture.EmailAdmin);
        var foto = Resultado(await Descargar(admin, localId), h2).GetProperty("registro_fotografico_final").GetString();
        Sincronizada(await Subir(admin, Inspeccion(localId, version,
            Hallazgo(h1, "Extintor", "Cerrado", Png), Hallazgo(h2, "Cable pelado", "Abierto", foto))));
        var reabierto = Resultado(await Descargar(admin, localId), h2);
        Assert.Equal("Abierto", reabierto.GetProperty("estado").GetString());
        Assert.Equal(JsonValueKind.Null, reabierto.GetProperty("fecha_cierre").ValueKind);
        Assert.Equal("pendiente", reabierto.GetProperty("foto_final_estado").GetString());
    }

    [Fact]
    public async Task En_una_inspeccion_cerrada_solo_se_agrega_la_firma_propia_que_falta()
    {
        long otra;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var ficha = db.Personal.FirstOrDefault(p => p.Dni == "CIERRE-02");
            if (ficha is null)
            {
                ficha = new Personal { Dni = "CIERRE-02", Nombres = "Ada", ApellidoPaterno = "Ruiz", EmpresaId = _empresaId, Inspector = true };
                db.Personal.Add(ficha);
                db.SaveChanges();
            }
            otra = ficha.Id;
        }

        var token = await Login(EmailInspector);
        var localId = Guid.NewGuid().ToString();
        var hallazgo = Guid.NewGuid().ToString();
        object ConFirmas(long? version, string? mia, string? deOtra) => new
        {
            local_id = localId, empresa_id = _empresaId, tipo_inspeccion = "No Planeada", version,
            fecha_hora_inspeccion = "2026-11-20T15:30:00.000Z",
            inspectores = new object[]
            {
                new { personal_id = _ficha, firma_digital = mia },
                new { personal_id = otra, firma_digital = deOtra },
            },
            resultados = new[] { Hallazgo(hallazgo, "Extintor", "Cerrado", Png) },
        };
        string? Firma(JsonElement inspeccion, long personal) => inspeccion.GetProperty("inspectores").EnumerateArray()
            .Single(i => i.GetProperty("id").GetInt64() == personal).GetProperty("pivot").GetProperty("firma_digital").GetString();

        // El administrador la crea ya cerrada, con los dos inspectores y sin firmas.
        var admin = await Login(BaseDePruebaFixture.EmailAdmin);
        var version = Sincronizada(await Subir(admin, ConFirmas(null, null, null))).GetProperty("version").GetInt64();

        // Firma la suya y también intenta la de otra persona: solo se guarda la propia.
        var parcial = Sincronizada(await Subir(token, ConFirmas(version, Png, Png)));
        Assert.True(parcial.GetProperty("parcial").GetBoolean());
        var guardada = await Descargar(token, localId);
        Assert.Equal(Png, Firma(guardada, _ficha));
        Assert.Null(Firma(guardada, otra));

        // Cambiar su firma ya puesta no se acepta.
        const string Otra = "data:image/png;base64,AAAA";
        Assert.Contains("está cerrada", Error(await Subir(token, ConFirmas(parcial.GetProperty("version").GetInt64(), Otra, null))));
        Assert.Equal(Png, Firma(await Descargar(token, localId), _ficha));
    }

    [Fact]
    public async Task Una_app_anterior_con_estados_viejos_se_convierte()
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);
        var localId = Guid.NewGuid().ToString();
        var hallazgo = Guid.NewGuid().ToString();

        Sincronizada(await Subir(token, new
        {
            local_id = localId, empresa_id = _empresaId, tipo_inspeccion = "No Planeada", numero_registro = "VIEJA-1",
            fecha_hora_inspeccion = "2026-11-20T15:30:00.000Z",
            resultados = new[]
            {
                new { local_id = hallazgo, descripcion = "Charco", nivel_riesgo = "Bajo", estado = "Pendiente", fecha_cierre = "2026-12-05T05:00:00.000Z" },
            },
        }));

        var guardada = await Descargar(token, localId);
        Assert.Equal("VIEJA-1", guardada.GetProperty("numero_registro").GetString());
        var r = Resultado(guardada, hallazgo);
        Assert.Equal("Abierto", r.GetProperty("estado").GetString());
        Assert.Equal("2026-12-05T00:00:00.000000Z", r.GetProperty("fecha_limite").GetString());
        Assert.Equal(JsonValueKind.Null, r.GetProperty("fecha_cierre").ValueKind);
    }

    [Theory]
    [InlineData("Abierto", "2026-11-26", "2026-11-27", "Vencido")]
    [InlineData("Abierto", "2026-11-27", "2026-11-27", "Abierto")]
    [InlineData("Abierto", null, "2026-11-27", "Abierto")]
    [InlineData("Cerrado", "2026-11-01", "2026-11-27", "Cerrado")]
    public void Vencido_es_un_abierto_con_la_fecha_limite_pasada(string estado, string? limite, string hoy, string esperado) =>
        Assert.Equal(esperado, EstadosHallazgo.Mostrar(estado, limite is null ? null : DateOnly.Parse(limite), DateOnly.Parse(hoy)));
}
