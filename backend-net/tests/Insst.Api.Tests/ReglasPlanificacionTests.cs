using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Insst.Api.Data;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Insst.Api.Tests;

/// <summary>
/// Quién puede crear inspecciones planeadas: el Administrador (con inspectores y vigencia),
/// el Supervisor (siempre con vigencia) y el inspector solo no planeadas, como único inspector.
/// </summary>
[Collection("api")]
public class ReglasPlanificacionTests : IClassFixture<ApiSinLimiteFactory>
{
    private const string EmailSupervisor = "supervisor-plan@prueba.test";
    private const string EmailOperador = "operador-plan@prueba.test";
    private const string EmailOperadorSinFicha = "operador-sinficha@prueba.test";

    private readonly HttpClient _client;
    private readonly long _empresaId;
    private readonly long _fichaOperador;
    private readonly long _otraFicha;

    public ReglasPlanificacionTests(ApiSinLimiteFactory factory)
    {
        _client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _empresaId = db.Empresas.Select(e => e.Id).First();

        if (!db.Users.Any(u => u.Email == EmailOperador))
        {
            var permisos = new[] { "view", "create", "update" }
                .Select(a => db.Permissions.FirstOrDefault(p => p.Name == "inspecciones." + a)
                    ?? new Permission { Name = "inspecciones." + a, Resource = "inspecciones", Action = a })
                .ToList();
            // Otras pruebas pueden haber creado estos roles con otros permisos: se completan.
            Role Rol(string nombre)
            {
                var rol = db.Roles.Include(r => r.RolePermissions).FirstOrDefault(r => r.Name == nombre);
                if (rol is null) db.Roles.Add(rol = new Role { Name = nombre });
                foreach (var p in permisos.Where(p => rol.RolePermissions.All(rp => rp.PermissionId != p.Id || p.Id == 0)))
                    rol.RolePermissions.Add(new RolePermission { Permission = p });
                return rol;
            }
            var supervisor = Rol("Supervisor");
            // Cualquier rol que no sea Administrador ni Supervisor sigue las reglas del inspector.
            var operador = Rol("Inspector de planificación");

            var ficha = new Personal { Dni = "PLAN-OSCAR", Nombres = "Óscar", ApellidoPaterno = "Quispe", EmpresaId = _empresaId, Inspector = true };
            var otra = new Personal { Dni = "PLAN-ROSA", Nombres = "Rosa", ApellidoPaterno = "Paredes", EmpresaId = _empresaId, Inspector = true };
            db.Personal.AddRange(ficha, otra);
            db.Users.AddRange(
                Usuario(EmailSupervisor, supervisor, null),
                Usuario(EmailOperador, operador, ficha),
                Usuario(EmailOperadorSinFicha, operador, null));
            db.SaveChanges();
        }

        _fichaOperador = db.Personal.First(p => p.Dni == "PLAN-OSCAR").Id;
        _otraFicha = db.Personal.First(p => p.Dni == "PLAN-ROSA").Id;
    }

    private static User Usuario(string email, Role rol, Personal? ficha) => new()
    {
        Name = email, Email = email, Password = BaseDePruebaFixture.HashLaravel, Activo = true, Personal = ficha,
        UserRoles = [new UserRole { Role = rol }],
    };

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

    private object Inspeccion(string localId, string tipo, bool conVigencia, long[] inspectores, long? version = null) => new
    {
        local_id = localId,
        empresa_id = _empresaId,
        tipo_inspeccion = tipo,
        vigencia_desde = conVigencia ? "2026-05-01T05:00:00.000Z" : null,
        vigencia_hasta = conVigencia ? "2026-05-31T05:00:00.000Z" : null,
        numero_registro = "PLAN-" + localId[..8],
        fecha_hora_inspeccion = "2026-05-10T15:30:00.000Z",
        updated_at = "2026-05-10T16:00:00.000Z",
        version,
        inspectores = inspectores.Select(id => new { personal_id = id, firma_digital = "firma-" + id }).ToArray(),
    };

    private static string Error(JsonElement data) =>
        Assert.Single(data.GetProperty("errores").EnumerateArray()).GetProperty("message").GetString()!;

    private static JsonElement Sincronizada(JsonElement data) =>
        Assert.Single(data.GetProperty("sincronizados").EnumerateArray());

    private static long[] Inspectores(JsonElement inspeccion) =>
        inspeccion.GetProperty("inspectores").EnumerateArray().Select(i => i.GetProperty("id").GetInt64()).ToArray();

    [Fact]
    public async Task El_inspector_solo_crea_no_planeadas_y_queda_como_unico_inspector()
    {
        var token = await Login(EmailOperador);

        var planeada = await Subir(token, Inspeccion(Guid.NewGuid().ToString(), "Planeada", true, [_fichaOperador]));
        Assert.Contains("no planeadas", Error(planeada));

        var localId = Guid.NewGuid().ToString();
        Sincronizada(await Subir(token, Inspeccion(localId, "No Planeada", true, [_otraFicha, _fichaOperador])));

        var guardada = await Descargar(token, localId);
        Assert.Equal([_fichaOperador], Inspectores(guardada));
        Assert.Equal(JsonValueKind.Null, guardada.GetProperty("vigencia_desde").ValueKind);
        var firma = Assert.Single(guardada.GetProperty("inspectores").EnumerateArray());
        Assert.Equal("firma-" + _fichaOperador, firma.GetProperty("pivot").GetProperty("firma_digital").GetString());

        var sinFicha = await Subir(await Login(EmailOperadorSinFicha), Inspeccion(Guid.NewGuid().ToString(), "No Planeada", false, []));
        Assert.Contains("ficha de personal", Error(sinFicha));
    }

    [Fact]
    public async Task El_supervisor_siempre_indica_la_vigencia()
    {
        var token = await Login(EmailSupervisor);

        var sinVigencia = await Subir(token, Inspeccion(Guid.NewGuid().ToString(), "No Planeada", false, []));
        Assert.Contains("vigencia", Error(sinVigencia));

        Sincronizada(await Subir(token, Inspeccion(Guid.NewGuid().ToString(), "Planeada", true, [_otraFicha])));
        Sincronizada(await Subir(token, Inspeccion(Guid.NewGuid().ToString(), "No Planeada", true, [])));
    }

    [Fact]
    public async Task El_administrador_planifica_con_inspectores_y_vigencia()
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);

        Assert.Contains("inspector", Error(await Subir(token, Inspeccion(Guid.NewGuid().ToString(), "Planeada", true, []))));
        Assert.Contains("vigencia", Error(await Subir(token, Inspeccion(Guid.NewGuid().ToString(), "Planeada", false, [_otraFicha]))));
        Sincronizada(await Subir(token, Inspeccion(Guid.NewGuid().ToString(), "No Planeada", false, [])));
    }

    [Fact]
    public async Task El_inspector_firma_una_planeada_sin_cambiar_tipo_vigencia_ni_inspectores()
    {
        var admin = await Login(BaseDePruebaFixture.EmailAdmin);
        var localId = Guid.NewGuid().ToString();
        var creada = Sincronizada(await Subir(admin, Inspeccion(localId, "Planeada", true, [_fichaOperador, _otraFicha])));
        var version = creada.GetProperty("version").GetInt64();

        // El inspector intenta quitar a Rosa, cambiar el tipo y borrar la vigencia; solo vale su firma.
        var operador = await Login(EmailOperador);
        Sincronizada(await Subir(operador, Inspeccion(localId, "No Planeada", false, [_fichaOperador], version)));

        var guardada = await Descargar(operador, localId);
        Assert.Equal("Planeada", guardada.GetProperty("tipo_inspeccion").GetString());
        Assert.NotEqual(JsonValueKind.Null, guardada.GetProperty("vigencia_desde").ValueKind);
        Assert.Equal(new[] { _fichaOperador, _otraFicha }.Order(), Inspectores(guardada).Order());
    }
}
