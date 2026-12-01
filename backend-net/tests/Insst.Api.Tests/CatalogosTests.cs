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
/// Pantallas de mantenimiento. Marta tiene los permisos de catálogos (create/update/delete, sin
/// ".manage"); Ana (rol Personal) solo puede leer. Cada prueba usa nombres propios.
/// </summary>
[Collection("api")]
public class CatalogosTests : IClassFixture<ApiSinLimiteFactory>
{
    private const string EmailMarta = "marta@prueba.test";
    private static readonly string[] Recursos = ["empresas", "areas", "fundos", "campanias", "cargos", "personal"];

    private readonly ApiSinLimiteFactory _factory;
    private readonly HttpClient _client;

    public CatalogosTests(ApiSinLimiteFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!db.Users.Any(u => u.Email == EmailMarta))
        {
            var permisos = Recursos.SelectMany(r => new[] { "view", "create", "update", "delete" }.Select(a => (r, a)))
                .Select(x => db.Permissions.FirstOrDefault(p => p.Name == $"{x.r}.{x.a}")
                    ?? new Permission { Name = $"{x.r}.{x.a}", Resource = x.r, Action = x.a })
                .ToList();
            var rol = new Role { Name = "Mantenimiento", RolePermissions = permisos.Select(p => new RolePermission { Permission = p }).ToList() };
            if (!db.Roles.Any(r => r.Name == "Operador")) db.Roles.Add(new Role { Name = "Operador" });
            db.Users.Add(new User
            {
                Name = "Marta", Email = EmailMarta, Password = BaseDePruebaFixture.HashLaravel,
                UserRoles = [new UserRole { Role = rol }],
            });
            db.SaveChanges();
        }
    }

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

    [Fact]
    public async Task Leer_basta_con_iniciar_sesion_pero_escribir_pide_el_permiso_de_la_accion()
    {
        var ana = await Login(BaseDePruebaFixture.EmailActivo);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Get, "empresas", ana)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Get, "cargos", ana)).Status);

        var (status, json) = await Enviar(HttpMethod.Post, "empresas", ana, new { name = "No debe crearse" });
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("empresas.create", json.GetProperty("required_permission").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Post, "fundos", ana, new { nombre = "X" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Get, "personal", ana)).Status);
    }

    [Fact]
    public async Task Empresa_se_crea_edita_y_borra()
    {
        var marta = await Login(EmailMarta);
        var (status, json) = await Enviar(HttpMethod.Post, "empresas", marta, new { name = "Empresa Nueva", ruc = "20123456789", activo = true });
        Assert.Equal(HttpStatusCode.Created, status);
        var id = json.GetProperty("data").GetProperty("id").GetInt64();
        Assert.Equal("Empresa creada exitosamente", json.GetProperty("message").GetString());

        (status, json) = await Enviar(HttpMethod.Put, $"empresas/{id}", marta, new { domicilio = "Av. Uno 1" });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("Empresa Nueva", json.GetProperty("data").GetProperty("name").GetString());
        Assert.Equal("Av. Uno 1", json.GetProperty("data").GetProperty("domicilio").GetString());

        (status, json) = await Enviar(HttpMethod.Get, $"empresas/{id}", marta);
        Assert.Equal(JsonValueKind.Array, json.GetProperty("data").GetProperty("areas").ValueKind);

        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Delete, $"empresas/{id}", marta)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Enviar(HttpMethod.Get, $"empresas/{id}", marta)).Status);
    }

    [Fact]
    public async Task Los_largos_se_validan_contra_la_columna()
    {
        var marta = await Login(EmailMarta);
        var (status, json) = await Enviar(HttpMethod.Post, "empresas", marta, new { name = new string('x', 101) });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.True(json.GetProperty("errors").TryGetProperty("name", out _));

        (status, _) = await Enviar(HttpMethod.Post, "empresas", marta, new { razon_social = "Sin nombre" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
    }

    [Fact]
    public async Task Un_area_no_puede_apuntar_a_una_empresa_borrada()
    {
        var marta = await Login(EmailMarta);
        var (_, empresa) = await Enviar(HttpMethod.Post, "empresas", marta, new { name = "Empresa Temporal" });
        var empresaId = empresa.GetProperty("data").GetProperty("id").GetInt64();

        var (status, json) = await Enviar(HttpMethod.Post, "areas", marta, new { empresa_id = empresaId, name = "Almacén" });
        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal("Empresa Temporal", json.GetProperty("data").GetProperty("empresa").GetProperty("name").GetString());

        await Enviar(HttpMethod.Delete, $"empresas/{empresaId}", marta);
        (status, json) = await Enviar(HttpMethod.Post, "areas", marta, new { empresa_id = empresaId, name = "Patio" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.True(json.GetProperty("errors").TryGetProperty("empresa_id", out _));
    }

    [Fact]
    public async Task Una_campania_editada_no_puede_terminar_antes_de_empezar()
    {
        var marta = await Login(EmailMarta);
        var (status, json) = await Enviar(HttpMethod.Post, "campanias", marta, new { nombre = "Campaña prueba", anio_inicio = 2026, anio_fin = 2027 });
        Assert.Equal(HttpStatusCode.Created, status);
        var id = json.GetProperty("data").GetProperty("id").GetInt64();

        (status, json) = await Enviar(HttpMethod.Put, $"campanias/{id}", marta, new { anio_fin = 2025 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.True(json.GetProperty("errors").TryGetProperty("anio_fin", out _));

        (status, _) = await Enviar(HttpMethod.Post, "campanias", marta, new { nombre = "Fuera de rango", anio_inicio = 1990, anio_fin = 2027 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
    }

    [Fact]
    public async Task Cargo_responde_sin_envoltorio_y_no_se_borra_con_personal_asignado()
    {
        var marta = await Login(EmailMarta);
        var (status, json) = await Enviar(HttpMethod.Post, "cargos", marta, new { name = "Jefe de prueba" });
        Assert.Equal(HttpStatusCode.Created, status);
        Assert.False(json.TryGetProperty("success", out _));
        var id = json.GetProperty("data").GetProperty("id").GetInt64();
        Assert.True(json.GetProperty("data").GetProperty("estado").GetBoolean());

        (status, json) = await Enviar(HttpMethod.Get, "cargos", marta);
        Assert.Equal(JsonValueKind.Array, json.ValueKind);

        (status, _) = await Enviar(HttpMethod.Put, $"cargos/{id}", marta, new { reporta_a = id });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);

        await Enviar(HttpMethod.Post, "personal", marta, new { dni = "70000001", nombres = "Rafael", apellido_paterno = "Gil", cargo_id = id });
        (status, json) = await Enviar(HttpMethod.Delete, $"cargos/{id}", marta);
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("No se puede eliminar el cargo porque tiene personal asignado", json.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Personal_se_crea_con_nombre_completo_y_dni_unico()
    {
        var marta = await Login(EmailMarta);
        var (status, json) = await Enviar(HttpMethod.Post, "personal", marta,
            new { dni = "70000002", nombres = "Lucía", apellido_paterno = "Ramos", apellido_materno = "Díaz", celular_empresa = "999" });
        Assert.Equal(HttpStatusCode.Created, status);
        var data = json.GetProperty("data");
        Assert.Equal("Lucía Ramos Díaz", data.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("usuario_accion").ValueKind);
        var id = data.GetProperty("id").GetInt64();

        (status, json) = await Enviar(HttpMethod.Post, "personal", marta, new { dni = "70000002", nombres = "Otra", apellido_paterno = "Persona" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Equal("Errores de validación", json.GetProperty("message").GetString());

        (status, json) = await Enviar(HttpMethod.Get, "personal?per_page=1&page=1&search=70000002", marta);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(1, json.GetProperty("pagination").GetProperty("total").GetInt32());
        Assert.Equal(id, json.GetProperty("data")[0].GetProperty("id").GetInt64());

        (status, json) = await Enviar(HttpMethod.Post, $"personal/{id}/marcar-cesado", marta);
        Assert.True(json.GetProperty("data").GetProperty("cesado").GetBoolean());
        (status, json) = await Enviar(HttpMethod.Post, $"personal/{id}/reactivar", marta);
        Assert.False(json.GetProperty("data").GetProperty("cesado").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("data").GetProperty("fecha_cese").ValueKind);
    }

    [Fact]
    public async Task Un_inspector_necesita_correo_y_recibe_una_cuenta_de_operador()
    {
        var marta = await Login(EmailMarta);
        var (status, json) = await Enviar(HttpMethod.Post, "personal", marta,
            new { dni = "70000003", nombres = "Iván", apellido_paterno = "Soto", inspector = true });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.True(json.GetProperty("errors").TryGetProperty("correo_empresa", out _));

        (status, json) = await Enviar(HttpMethod.Post, "personal", marta,
            new { dni = "70000003", nombres = "Iván", apellido_paterno = "Soto", inspector = true, correo_empresa = "ivan.soto@movitecnica.com.pe" });
        Assert.Equal(HttpStatusCode.Created, status);
        Assert.Equal("usuario_creado", json.GetProperty("usuario_accion").GetString());

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var cuenta = await db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role).SingleAsync(u => u.Email == "ivan.soto@movitecnica.com.pe");
        Assert.Equal("Operador", Assert.Single(cuenta.UserRoles).Role!.Name);
        Assert.Equal(json.GetProperty("data").GetProperty("id").GetInt64(), cuenta.PersonalId);
    }

    [Fact]
    public async Task Un_inspector_no_puede_usar_el_correo_de_la_cuenta_de_otra_persona()
    {
        var marta = await Login(EmailMarta);
        var (status, json) = await Enviar(HttpMethod.Post, "personal", marta,
            new { dni = "70000006", nombres = "Elsa", apellido_paterno = "Ríos", inspector = true, correo_empresa = BaseDePruebaFixture.EmailActivo });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.True(json.GetProperty("errors").TryGetProperty("correo_empresa", out _));

        using var scope = _factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Personal.AnyAsync(p => p.Dni == "70000006"));
    }

    [Fact]
    public async Task Dos_altas_simultaneas_con_el_mismo_dni_guardan_una_y_rechazan_la_otra()
    {
        var marta = await Login(EmailMarta);
        var cuerpo = new { dni = "70000007", nombres = "Doble", apellido_paterno = "Clic" };
        var resultados = await Task.WhenAll(
            Enviar(HttpMethod.Post, "personal", marta, cuerpo),
            Enviar(HttpMethod.Post, "personal", marta, cuerpo));

        Assert.Single(resultados, r => r.Status == HttpStatusCode.Created);
        var rechazada = Assert.Single(resultados, r => r.Status != HttpStatusCode.Created);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rechazada.Status);
        Assert.True(rechazada.Json.GetProperty("errors").TryGetProperty("dni", out _));
    }

    [Fact]
    public async Task Validar_notificacion_pide_permiso_para_ver_datos_personales()
    {
        var personalId = await IdDePersonal(BaseDePruebaFixture.DniAna);
        var ana = await Login(BaseDePruebaFixture.EmailActivo);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Get, $"personal/{personalId}/validar-notificacion", ana)).Status);

        var admin = await Login(BaseDePruebaFixture.EmailAdmin);
        var (status, json) = await Enviar(HttpMethod.Get, $"personal/{personalId}/validar-notificacion", admin);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(json.GetProperty("data").GetProperty("tiene_correo").GetBoolean());
        Assert.True(json.GetProperty("data").GetProperty("tiene_usuario").GetBoolean());
    }

    [Fact]
    public async Task Quien_arma_inspecciones_cambia_correos_de_personas_sin_cuenta_de_trabajo()
    {
        var marta = await Login(EmailMarta);
        var (_, sinCorreo) = await Enviar(HttpMethod.Post, "personal", marta, new { dni = "70000004", nombres = "Nora", apellido_paterno = "Vidal" });
        var (_, conCorreo) = await Enviar(HttpMethod.Post, "personal", marta,
            new { dni = "70000005", nombres = "Óscar", apellido_paterno = "Luna", correo_empresa = "oscar@movitecnica.com.pe" });
        var nora = sinCorreo.GetProperty("data").GetProperty("id").GetInt64();
        var oscar = conCorreo.GetProperty("data").GetProperty("id").GetInt64();

        // El administrador de la base de prueba tiene inspecciones.create, pero no personal.update.
        var inspector = await Login(BaseDePruebaFixture.EmailAdmin);
        var (status, json) = await Enviar(HttpMethod.Post, $"personal/{nora}/asegurar-acceso",
            inspector, new { correo_empresa = "nora@prueba.test" });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("usuario_creado", json.GetProperty("data").GetProperty("accion").GetString());
        Assert.False(json.GetProperty("data").GetProperty("usuario").TryGetProperty("password", out _));

        // Óscar no tiene cuenta: el inspector puede cambiar su correo.
        (status, _) = await Enviar(HttpMethod.Post, $"personal/{oscar}/asegurar-acceso",
            inspector, new { correo_empresa = "buzon.oscar@prueba.test" });
        Assert.Equal(HttpStatusCode.OK, status);

        // Correo compartido: primero avisa; al confirmar, pasa a Óscar y Nora deja de recibir avisos.
        (status, json) = await Enviar(HttpMethod.Post, $"personal/{oscar}/asegurar-acceso",
            inspector, new { correo_empresa = "nora@prueba.test" });
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("CORREO_EN_USO", json.GetProperty("error_code").GetString());
        (status, json) = await Enviar(HttpMethod.Post, $"personal/{oscar}/asegurar-acceso",
            inspector, new { correo_empresa = "nora@prueba.test", forzar_reasignacion = true });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("reasignado", json.GetProperty("data").GetProperty("accion").GetString());
        Assert.Equal(nora, Assert.Single(json.GetProperty("data").GetProperty("correo_liberado_en").EnumerateArray()).GetInt64());

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Null(await db.Personal.Where(p => p.Id == nora).Select(p => p.CorreoEmpresa).SingleAsync());
            Assert.Equal("nora@prueba.test", await db.Personal.Where(p => p.Id == oscar).Select(p => p.CorreoEmpresa).SingleAsync());
            Assert.Equal(oscar, await db.Users.Where(u => u.Email == "nora@prueba.test").Select(u => u.PersonalId).SingleAsync());
            // La cuenta de Óscar cambió de correo; la de Nora queda inactiva con su historial y su correo anterior.
            Assert.False(await db.Users.AnyAsync(u => u.Email == "buzon.oscar@prueba.test"));
            var deNora = await db.Users.SingleAsync(u => u.PersonalId == nora);
            Assert.False(deNora.Activo);
            Assert.Equal("nora@prueba.test", deNora.EmailAnterior);
            Assert.NotEqual("nora@prueba.test", deNora.Email);
        }

        // El usuario de acceso de una cuenta con rol de trabajo no se toca.
        (status, json) = await Enviar(HttpMethod.Post, $"personal/{oscar}/asegurar-acceso",
            inspector, new { correo_empresa = BaseDePruebaFixture.EmailAdmin, forzar_reasignacion = true });
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("CUENTA_PROTEGIDA", json.GetProperty("error_code").GetString());

        var ana = await Login(BaseDePruebaFixture.EmailActivo);
        (status, _) = await Enviar(HttpMethod.Post, $"personal/{oscar}/asegurar-acceso",
            ana, new { correo_empresa = "x@prueba.test" });
        Assert.Equal(HttpStatusCode.Forbidden, status);
    }

    private async Task<long> IdDePersonal(string dni)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Personal.Where(p => p.Dni == dni).Select(p => p.Id).SingleAsync();
    }

    [Fact]
    public async Task Sede_guarda_el_numero_de_trabajadores()
    {
        var marta = await Login(EmailMarta);
        var (status, json) = await Enviar(HttpMethod.Post, "fundos", marta, new { nombre = "Sede Chilca", numero_trabajadores = 85 });
        Assert.Equal(HttpStatusCode.Created, status);
        var id = json.GetProperty("data").GetProperty("id").GetInt64();
        Assert.Equal(85, json.GetProperty("data").GetProperty("numero_trabajadores").GetInt32());

        // Editar sin mandarlo no lo borra; con null, sí.
        (status, json) = await Enviar(HttpMethod.Put, $"fundos/{id}", marta, new { ubicacion = "Chilca" });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(85, json.GetProperty("data").GetProperty("numero_trabajadores").GetInt32());
        (status, json) = await Enviar(HttpMethod.Put, $"fundos/{id}", marta, new { numero_trabajadores = (int?)null });
        Assert.Equal(JsonValueKind.Null, json.GetProperty("data").GetProperty("numero_trabajadores").ValueKind);

        (status, json) = await Enviar(HttpMethod.Put, $"fundos/{id}", marta, new { numero_trabajadores = -3 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.True(json.GetProperty("errors").TryGetProperty("numero_trabajadores", out _));
    }
}
