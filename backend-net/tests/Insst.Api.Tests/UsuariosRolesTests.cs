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
/// Usuarios y roles. Gerardo gestiona usuarios y roles, y tiene los permisos del rol Personal,
/// pero no los de inspecciones: no puede tocar al administrador ni repartir permisos que no tiene.
/// </summary>
[Collection("api")]
public class UsuariosRolesTests : IClassFixture<ApiSinLimiteFactory>
{
    private const string EmailGerardo = "gerardo@prueba.test";
    /// <summary>Gestiona usuarios y es Supervisora: puede registrar correos de otros dominios.</summary>
    private const string EmailSupervisora = "supervisora@prueba.test";
    private static readonly string[] PermisosGestor =
        ["users.view", "users.create", "users.update", "users.delete", "roles.view", "roles.create", "roles.update", "roles.delete"];

    private readonly ApiSinLimiteFactory _factory;
    private readonly HttpClient _client;

    public UsuariosRolesTests(ApiSinLimiteFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!db.Users.Any(u => u.Email == EmailGerardo))
        {
            var permisos = PermisosGestor
                .Select(n => db.Permissions.FirstOrDefault(p => p.Name == n)
                    ?? new Permission { Name = n, Resource = n.Split('.')[0], Action = n.Split('.')[1] })
                .Append(db.Permissions.First(p => p.Name == "mis-inspecciones.view"))
                .ToList();
            var rol = new Role { Name = "Gestor de usuarios", RolePermissions = permisos.Select(p => new RolePermission { Permission = p }).ToList() };
            db.Users.Add(new User
            {
                Name = "Gerardo", Email = EmailGerardo, Password = BaseDePruebaFixture.HashLaravel,
                UserRoles = [new UserRole { Role = rol }],
            });
            db.SaveChanges();
        }
        if (!db.Users.Any(u => u.Email == EmailSupervisora))
        {
            var gestor = db.Roles.Single(r => r.Name == "Gestor de usuarios");
            var supervisor = db.Roles.FirstOrDefault(r => r.Name == "Supervisor") ?? new Role { Name = "Supervisor" };
            db.Users.Add(new User
            {
                Name = "Supervisora", Email = EmailSupervisora, Password = BaseDePruebaFixture.HashLaravel,
                UserRoles = [new UserRole { Role = gestor }, new UserRole { Role = supervisor }],
            });
            db.SaveChanges();
        }
    }

    private async Task<string> Login(string email, string password = BaseDePruebaFixture.Password)
    {
        var res = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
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

    private long RolId(string nombre)
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>().Roles.Single(r => r.Name == nombre).Id;
    }

    private long UsuarioId(string email)
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Single(u => u.Email == email).Id;
    }

    private long PermisoId(string nombre)
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>().Permissions.Single(p => p.Name == nombre).Id;
    }

    private async Task<long> CrearUsuario(string token, string email, string password = "clave-inicial")
    {
        var (status, json) = await Enviar(HttpMethod.Post, "usuarios", token,
            new { name = "Usuario " + email, email, password, role_id = RolId("Personal") });
        Assert.Equal(HttpStatusCode.Created, status);
        return json.GetProperty("data").GetProperty("id").GetInt64();
    }

    [Fact]
    public async Task Ver_usuarios_roles_y_permisos_pide_su_permiso()
    {
        var ana = await Login(BaseDePruebaFixture.EmailActivo);
        var (status, json) = await Enviar(HttpMethod.Get, "usuarios", ana);
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("users.view", json.GetProperty("required_permission").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Get, "roles", ana)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Get, "permisos", ana)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Post, "roles", ana, new { name = "X" })).Status);

        var gerardo = await Login(EmailGerardo);
        (status, json) = await Enviar(HttpMethod.Get, "usuarios?buscar=gerardo", gerardo);
        Assert.Equal(HttpStatusCode.OK, status);
        var usuario = Assert.Single(json.GetProperty("data").EnumerateArray());
        Assert.False(usuario.TryGetProperty("password", out _));
        var rol = Assert.Single(usuario.GetProperty("roles").EnumerateArray());
        Assert.False(rol.TryGetProperty("permissions", out _));

        (status, json) = await Enviar(HttpMethod.Get, $"usuarios/{usuario.GetProperty("id").GetInt64()}", gerardo);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(JsonValueKind.Array, json.GetProperty("data").GetProperty("registros").ValueKind);
        Assert.NotEmpty(json.GetProperty("data").GetProperty("roles")[0].GetProperty("permissions").EnumerateArray());

        (status, json) = await Enviar(HttpMethod.Get, "permisos", gerardo);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains(json.GetProperty("data").EnumerateArray(), p => p.GetProperty("name").GetString() == "users.view");
    }

    [Fact]
    public async Task Crear_usuario_guarda_un_hash_compatible_con_Laravel_y_permite_entrar()
    {
        var gerardo = await Login(EmailGerardo);
        // Gerardo no es administrador ni supervisor: solo registra correos corporativos.
        var (statusDominio, jsonDominio) = await Enviar(HttpMethod.Post, "usuarios", gerardo,
            new { name = "Externo", email = "externo@prueba.test", role_id = RolId("Personal") });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, statusDominio);
        Assert.Contains("@movitecnica.com.pe", jsonDominio.GetProperty("errors").GetProperty("email")[0].GetString());

        // Un administrador o supervisor sí registra otros dominios: entran con contraseña temporal que deben cambiar.
        var supervisora = await Login(EmailSupervisora);
        var id = await CrearUsuario(supervisora, "nuevo@prueba.test");

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var u = await db.Users.Include(x => x.UserRoles).SingleAsync(x => x.Id == id);
            Assert.StartsWith("$2y$12$", u.Password);
            Assert.True(u.Activo);
            Assert.Equal(RolId("Personal"), Assert.Single(u.UserRoles).RoleId);
            Assert.True(u.DebeCambiarClave);
        }
        await Login("nuevo@prueba.test", "clave-inicial");

        var (status, json) = await Enviar(HttpMethod.Post, "usuarios", gerardo,
            new { name = "Repetido", email = "NUEVO@prueba.test", password = "123456" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.True(json.GetProperty("errors").TryGetProperty("email", out _));

        (status, json) = await Enviar(HttpMethod.Post, "usuarios", gerardo,
            new { name = "Corta", email = "corta@prueba.test", password = "123" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.True(json.GetProperty("errors").TryGetProperty("password", out _));
    }

    [Fact]
    public async Task Nadie_reparte_ni_toca_permisos_que_no_tiene()
    {
        var gerardo = await Login(EmailGerardo);

        // Asignar Administrador (con permisos de inspecciones que Gerardo no tiene).
        var (status, _) = await Enviar(HttpMethod.Post, "usuarios", gerardo,
            new { name = "Escalada", email = "escalada@movitecnica.com.pe", password = "123456", role_id = RolId("Administrador") });
        Assert.Equal(HttpStatusCode.Forbidden, status);
        var id = await CrearUsuario(gerardo, "victima@movitecnica.com.pe");
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Enviar(HttpMethod.Post, $"usuarios/{id}/roles", gerardo, new { role_id = RolId("Administrador") })).Status);

        // Tomar la cuenta del administrador cambiándole la contraseña o borrarla.
        var admin = UsuarioId(BaseDePruebaFixture.EmailAdmin);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Enviar(HttpMethod.Put, $"usuarios/{admin}", gerardo, new { password = "tomada-por-gerardo" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Delete, $"usuarios/{admin}", gerardo)).Status);
        await Login(BaseDePruebaFixture.EmailAdmin);

        // Darse permisos a través de un rol.
        (status, _) = await Enviar(HttpMethod.Post, "roles", gerardo,
            new { name = "Rol escalado", permissions = new[] { PermisoId("inspecciones.delete") } });
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Put, $"roles/{RolId("Gestor de usuarios")}", gerardo,
            new { permissions = PermisosGestor.Append("mis-inspecciones.view").Append("inspecciones.view").Select(PermisoId) })).Status);
    }

    [Fact]
    public async Task Nadie_se_desactiva_se_borra_ni_se_cambia_los_roles_a_si_mismo()
    {
        var gerardo = await Login(EmailGerardo);
        var yo = UsuarioId(EmailGerardo);
        var miRol = RolId("Gestor de usuarios");

        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Delete, $"usuarios/{yo}", gerardo)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Put, $"usuarios/{yo}", gerardo, new { activo = false })).Status);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Enviar(HttpMethod.Put, $"usuarios/{yo}", gerardo, new { role_id = RolId("Personal") })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Delete, $"usuarios/{yo}/roles/{miRol}", gerardo)).Status);

        // El formulario siempre manda role_id: con el mismo rol, editar el nombre propio sí se puede.
        var (status, json) = await Enviar(HttpMethod.Put, $"usuarios/{yo}", gerardo, new { name = " Gerardo ", role_id = miRol });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("Gerardo", json.GetProperty("data").GetProperty("name").GetString());
    }

    [Fact]
    public async Task Cambiar_la_contrasena_o_desactivar_cierra_las_sesiones_del_usuario()
    {
        var gerardo = await Login(EmailGerardo);
        var id = await CrearUsuario(await Login(EmailSupervisora), "sesiones@prueba.test");
        var sesion = await Login("sesiones@prueba.test", "clave-inicial");
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Get, "auth/me", sesion)).Status);

        // Vacía al editar: no cambia la contraseña ni cierra sesiones.
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Put, $"usuarios/{id}", gerardo, new { password = " " })).Status);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Get, "auth/me", sesion)).Status);

        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Put, $"usuarios/{id}", gerardo, new { password = "clave-nueva" })).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Enviar(HttpMethod.Get, "auth/me", sesion)).Status);
        sesion = await Login("sesiones@prueba.test", "clave-nueva");

        // Desactivar no borra la sesión (su teléfono aún puede subir lo registrado antes), pero ya no sirve.
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Put, $"usuarios/{id}", gerardo, new { activo = false })).Status);
        var (st, cuerpo) = await Enviar(HttpMethod.Get, "auth/me", sesion);
        Assert.Equal(HttpStatusCode.Unauthorized, st);
        Assert.Equal("usuario_inactivo", cuerpo.GetProperty("error_code").GetString());
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await db.PersonalAccessTokens.AnyAsync(t => t.TokenableId == id));
        Assert.NotNull((await db.Users.SingleAsync(u => u.Id == id)).InactivadoAt);
    }

    [Fact]
    public async Task Borrar_usuario_con_inspecciones_se_rechaza_y_sin_ellas_se_borra()
    {
        var gerardo = await Login(EmailGerardo);
        var (status, json) = await Enviar(HttpMethod.Delete, $"usuarios/{UsuarioId(BaseDePruebaFixture.EmailOtro)}", gerardo);
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains("Desactívalo", json.GetProperty("message").GetString());

        var id = await CrearUsuario(await Login(EmailSupervisora), "borrable@prueba.test");
        await Login("borrable@prueba.test", "clave-inicial");
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Delete, $"usuarios/{id}", gerardo)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Enviar(HttpMethod.Get, $"usuarios/{id}", gerardo)).Status);
        using var scope = _factory.Services.CreateScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().PersonalAccessTokens.AnyAsync(t => t.TokenableId == id));
    }

    [Fact]
    public async Task Asignar_y_quitar_un_rol_por_su_ruta()
    {
        var gerardo = await Login(EmailGerardo);
        var id = await CrearUsuario(gerardo, "roles-ruta@movitecnica.com.pe");
        var (_, rol) = await Enviar(HttpMethod.Post, "roles", gerardo,
            new { name = "Solo ver usuarios", permissions = new[] { PermisoId("users.view") } });
        var rolId = rol.GetProperty("data").GetProperty("id").GetInt64();

        var (status, json) = await Enviar(HttpMethod.Post, $"usuarios/{id}/roles", gerardo, new { role_id = rolId });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(2, json.GetProperty("data").GetProperty("roles").GetArrayLength());

        (status, json) = await Enviar(HttpMethod.Delete, $"usuarios/{id}/roles/{RolId("Personal")}", gerardo);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("Solo ver usuarios", Assert.Single(json.GetProperty("data").GetProperty("roles").EnumerateArray()).GetProperty("name").GetString());

        // Con usuarios asignados, el rol no se borra; sin ellos, sí.
        Assert.Equal(HttpStatusCode.BadRequest, (await Enviar(HttpMethod.Delete, $"roles/{rolId}", gerardo)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Delete, $"usuarios/{id}/roles/{rolId}", gerardo)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Delete, $"roles/{rolId}", gerardo)).Status);
    }

    [Fact]
    public async Task Rol_se_crea_edita_y_los_del_sistema_se_protegen()
    {
        var gerardo = await Login(EmailGerardo);
        var (status, json) = await Enviar(HttpMethod.Post, "roles", gerardo,
            new { name = "Auditor", description = "Solo lectura", permissions = new object[] { PermisoId("users.view"), PermisoId("roles.view").ToString() } });
        Assert.Equal(HttpStatusCode.Created, status);
        var id = json.GetProperty("data").GetProperty("id").GetInt64();
        Assert.Equal(2, json.GetProperty("data").GetProperty("permissions").GetArrayLength());

        (status, json) = await Enviar(HttpMethod.Put, $"roles/{id}", gerardo, new { permissions = new[] { PermisoId("users.view"), 999999 } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.True(json.GetProperty("errors").TryGetProperty("permissions.1", out _));

        (status, json) = await Enviar(HttpMethod.Put, $"roles/{id}", gerardo, new { description = "Ver usuarios", permissions = new[] { PermisoId("users.view") } });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("Auditor", json.GetProperty("data").GetProperty("name").GetString());
        Assert.Single(json.GetProperty("data").GetProperty("permissions").EnumerateArray());

        (status, json) = await Enviar(HttpMethod.Get, $"roles/{id}", gerardo);
        Assert.Equal(0, json.GetProperty("data").GetProperty("users_count").GetInt32());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Enviar(HttpMethod.Post, "roles", gerardo, new { name = "auditor" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Delete, $"roles/{RolId("Personal")}", gerardo)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Put, $"roles/{RolId("Personal")}", gerardo, new { name = "Personas" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Enviar(HttpMethod.Put, $"roles/{RolId("Administrador")}", gerardo, new { permissions = Array.Empty<long>() })).Status);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Delete, $"roles/{id}", gerardo)).Status);
    }
}
