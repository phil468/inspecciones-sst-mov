using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Insst.Api.Controllers;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Insst.Api.Tests;

/// <summary>
/// Reglas de usuario y personal: correo corporativo solo con Microsoft (salvo la cuenta de emergencia),
/// contraseña temporal para otros dominios, cese, traspaso del correo al reemplazo sin mezclar historial,
/// subida de lo registrado antes de la desactivación y correos escritos sin conexión.
/// </summary>
[Collection("api")]
public class CuentasUsuarioTests : IClassFixture<ApiNotificacionesFactory>
{
    private const string EmailCampo = "campo@prueba.test";

    private readonly ApiNotificacionesFactory _factory;
    private readonly HttpClient _client;
    private readonly long _empresaId;

    public CuentasUsuarioTests(ApiNotificacionesFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _empresaId = db.Empresas.Select(e => e.Id).First();
        if (!db.Users.Any(u => u.Email == EmailCampo))
        {
            var permisos = new[] { "view", "create", "update" }
                .Select(a => db.Permissions.FirstOrDefault(p => p.Name == "inspecciones." + a)
                    ?? new Permission { Name = "inspecciones." + a, Resource = "inspecciones", Action = a })
                .ToList();
            var rol = new Role { Name = "Inspector de campo" };
            foreach (var p in permisos) rol.RolePermissions.Add(new RolePermission { Permission = p });
            db.Users.Add(new User
            {
                Name = "Inspector De Campo", Email = EmailCampo, Password = BaseDePruebaFixture.HashLaravel, Activo = true,
                Personal = new Personal { Dni = "CAMPO-01", Nombres = "Inspector", ApellidoPaterno = "De Campo", EmpresaId = _empresaId, Inspector = true },
                UserRoles = [new UserRole { Role = rol }],
            });
            db.SaveChanges();
        }
    }

    private async Task<HttpResponseMessage> LoginRaw(string email, string password = BaseDePruebaFixture.Password) =>
        await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });

    private async Task<string> Login(string email, string password = BaseDePruebaFixture.Password)
    {
        var res = await LoginRaw(email, password);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("token").GetString()!;
    }

    private async Task<(HttpStatusCode Status, JsonElement Json)> Enviar(HttpMethod metodo, string url, string token, object? cuerpo = null)
    {
        using var req = new HttpRequestMessage(metodo, url);
        if (cuerpo is not null) req.Content = JsonContent.Create(cuerpo);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await _client.SendAsync(req);
        var texto = await res.Content.ReadAsStringAsync();
        return (res.StatusCode, texto.Length == 0 ? default : JsonDocument.Parse(texto).RootElement.Clone());
    }

    private async Task<T> ConDb<T>(Func<AppDbContext, Task<T>> f)
    {
        using var scope = _factory.Services.CreateScope();
        return await f(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private Task<long> NuevaFicha(string dni, string nombre, string? correo = null) => ConDb(async db =>
    {
        await db.Personal.IgnoreQueryFilters().Where(p => p.Dni == dni).ExecuteDeleteAsync();
        var p = new Personal { Dni = dni, Nombres = nombre, Name = nombre, CorreoEmpresa = correo, EmpresaId = _empresaId };
        db.Personal.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    });

    [Fact]
    public async Task Correo_corporativo_solo_entra_con_Microsoft_salvo_la_cuenta_de_emergencia()
    {
        const string email = "jefe.planta@movitecnica.com.pe";
        await ConDb(async db =>
        {
            if (!await db.Users.AnyAsync(u => u.Email == email))
                db.Users.Add(new User { Name = "Jefe", Email = email, Password = BaseDePruebaFixture.HashLaravel, Activo = true });
            await db.Users.Where(u => u.Email == email).ExecuteUpdateAsync(s => s.SetProperty(u => u.Emergencia, false));
            return await db.SaveChangesAsync();
        });

        var res = await LoginRaw(email);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal("usar_microsoft", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error_code").GetString());

        await ConDb(db => db.Users.Where(u => u.Email == email).ExecuteUpdateAsync(s => s.SetProperty(u => u.Emergencia, true)));
        Assert.Equal(HttpStatusCode.OK, (await LoginRaw(email)).StatusCode);
    }

    [Fact]
    public async Task La_contrasena_temporal_obliga_a_cambiarla_antes_de_usar_la_app()
    {
        const string email = "contratista@externo.test";
        await ConDb(async db =>
        {
            await db.Users.Where(u => u.Email == email).ExecuteDeleteAsync();
            db.Users.Add(new User { Name = "Contratista", Email = email, Password = Privilegios.HashClave("Temporal23"), Activo = true, DebeCambiarClave = true });
            return await db.SaveChangesAsync();
        });

        var login = await LoginRaw(email, "Temporal23");
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var datos = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.True(datos.GetProperty("user").GetProperty("debe_cambiar_clave").GetBoolean());
        var token = datos.GetProperty("token").GetString()!;

        var (status, json) = await Enviar(HttpMethod.Get, "/api/v1/mi-firma", token);
        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal("debe_cambiar_clave", json.GetProperty("error_code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Get, "/api/v1/auth/me", token)).Status);

        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Enviar(HttpMethod.Post, "/api/v1/auth/cambiar-clave", token, new { actual = "otra", nueva = "Nueva2026x" })).Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Enviar(HttpMethod.Post, "/api/v1/auth/cambiar-clave", token, new { actual = "Temporal23", nueva = "sololetras" })).Status);
        Assert.Equal(HttpStatusCode.OK,
            (await Enviar(HttpMethod.Post, "/api/v1/auth/cambiar-clave", token, new { actual = "Temporal23", nueva = "Nueva2026x" })).Status);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Get, "/api/v1/mi-firma", token)).Status);
        Assert.Equal(HttpStatusCode.OK, (await LoginRaw(email, "Nueva2026x")).StatusCode);
    }

    [Fact]
    public async Task Al_cesar_se_inactiva_su_usuario_y_el_correo_pasa_al_reemplazo_sin_mezclar_historial()
    {
        const string correo = "jefe.almacen@movitecnica.com.pe";
        var saliente = await NuevaFicha("CESE-01", "Carlos Saliente", correo);
        var reemplazo = await NuevaFicha("CESE-02", "Rita Reemplazo");
        var usuarioAnterior = await ConDb(async db =>
        {
            await db.Users.Where(u => u.Email == correo || u.Email.StartsWith(correo + "#")).ExecuteDeleteAsync();
            var u = new User { Name = "Carlos Saliente", Email = correo, Password = BaseDePruebaFixture.HashLaravel, Activo = true, PersonalId = saliente };
            db.Users.Add(u);
            await db.SaveChangesAsync();
            // Cesa: la tarea del directorio (o «Marcar cesado») lo marca e inactiva su usuario.
            await db.Personal.Where(p => p.Id == saliente).ExecuteUpdateAsync(s => s.SetProperty(p => p.Cesado, (byte)1));
            await CuentasUsuario.InactivarDePersonalAsync(db, [saliente], null, CancellationToken.None);
            return u.Id;
        });
        Assert.False(await ConDb(db => db.Users.Where(u => u.Id == usuarioAnterior).Select(u => u.Activo).SingleAsync()));

        // El correo pasa al reemplazo sin pedir confirmación (quien lo tenía ya cesó).
        var admin = await Login(BaseDePruebaFixture.EmailAdmin);
        var (status, json) = await Enviar(HttpMethod.Post, $"/api/v1/personal/{reemplazo}/asegurar-acceso", admin, new { correo_empresa = correo });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("reasignado", json.GetProperty("data").GetProperty("accion").GetString());

        await ConDb(async db =>
        {
            var anterior = await db.Users.SingleAsync(u => u.Id == usuarioAnterior);
            Assert.False(anterior.Activo);
            Assert.Equal(saliente, anterior.PersonalId); // su historial sigue siendo suyo
            Assert.Equal(correo, anterior.EmailAnterior);
            var nuevo = await db.Users.SingleAsync(u => u.Email == correo);
            Assert.NotEqual(usuarioAnterior, nuevo.Id);
            Assert.Equal(reemplazo, nuevo.PersonalId);
            Assert.Equal("Rita Reemplazo", nuevo.Name);
            Assert.True(nuevo.Activo);
            Assert.Null(await db.Personal.Where(p => p.Id == saliente).Select(p => p.CorreoEmpresa).SingleAsync());
            return 0;
        });
    }

    [Fact]
    public async Task Desactivado_solo_sube_lo_registrado_antes_y_los_correos_escritos_sin_conexion_se_aplican()
    {
        var token = await Login(EmailCampo);
        var ficha = await ConDb(db => db.Personal.Where(p => p.Dni == "CAMPO-01").Select(p => p.Id).SingleAsync());
        var responsable = await NuevaFicha("CAMPO-RESP", "Ruth Responsable");
        var externo = await NuevaFicha("CAMPO-EXT", "Ezequiel Externo");
        await ConDb(db => db.Users.Where(u => u.Email == "ruth.responsable@movitecnica.com.pe").ExecuteDeleteAsync());

        object Inspeccion(DateTime actualizada, bool conCorreos) => new
        {
            local_id = Guid.NewGuid().ToString(), empresa_id = _empresaId, tipo_inspeccion = "No Planeada",
            fundo_id = (long?)null, sede_otro = "Patio", fecha_hora_inspeccion = actualizada.ToString("o"),
            updated_at = actualizada.ToString("o"), created_at = actualizada.ToString("o"),
            inspectores = new[] { new { personal_id = ficha } },
            resultados = new[]
            {
                new { local_id = Guid.NewGuid().ToString(), descripcion = "Cable suelto", nivel_riesgo = "Medio", estado = "Abierto",
                    fecha_limite = "2026-12-30", responsable_id = (long?)responsable },
            },
            correos_personal = conCorreos
                ? new object[]
                {
                    new { personal_id = responsable, correo = "Ruth.Responsable@movitecnica.com.pe" },
                    new { personal_id = externo, correo = "ezequiel@gmail.com" },
                }
                : Array.Empty<object>(),
        };

        // Activo: se guarda y se aplican los correos, también el de otro dominio (quien edita inspecciones puede).
        var (status, json) = await Enviar(HttpMethod.Post, "/api/v1/sync/inspecciones", token,
            new { inspecciones = new[] { Inspeccion(DateTime.UtcNow.AddMinutes(-30), conCorreos: true) } });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Single(json.GetProperty("data").GetProperty("sincronizados").EnumerateArray());
        Assert.Empty(json.GetProperty("data").GetProperty("avisos").EnumerateArray());
        await ConDb(async db =>
        {
            var cuenta = await db.Users.SingleAsync(u => u.Email == "ruth.responsable@movitecnica.com.pe");
            Assert.Equal(responsable, cuenta.PersonalId);
            Assert.Equal("Ruth Responsable", cuenta.Name);
            Assert.Equal("ruth.responsable@movitecnica.com.pe", await db.Personal.Where(p => p.Id == responsable).Select(p => p.CorreoEmpresa).SingleAsync());
            Assert.Equal("ezequiel@gmail.com", await db.Personal.Where(p => p.Id == externo).Select(p => p.CorreoEmpresa).SingleAsync());
            var deExterno = await db.Users.SingleAsync(u => u.Email == "ezequiel@gmail.com");
            Assert.Equal(externo, deExterno.PersonalId);
            Assert.True(deExterno.DebeCambiarClave); // otro dominio: entra con contraseña temporal
            return 0;
        });

        // Se desactiva: la app ya no le sirve, pero su teléfono aún sube lo que registró antes.
        await ConDb(db => db.Users.Where(u => u.Email == EmailCampo).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.Activo, false).SetProperty(u => u.InactivadoAt, DateTime.UtcNow)));
        try
        {
            var (st, cuerpo) = await Enviar(HttpMethod.Get, "/api/v1/auth/me", token);
            Assert.Equal(HttpStatusCode.Unauthorized, st);
            Assert.Equal("usuario_inactivo", cuerpo.GetProperty("error_code").GetString());

            (status, json) = await Enviar(HttpMethod.Post, "/api/v1/sync/inspecciones", token, new
            {
                inspecciones = new[] { Inspeccion(DateTime.UtcNow.AddHours(-2), false), Inspeccion(DateTime.UtcNow.AddHours(1), false) },
            });
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Single(json.GetProperty("data").GetProperty("sincronizados").EnumerateArray());
            var rechazada = Assert.Single(json.GetProperty("data").GetProperty("errores").EnumerateArray());
            Assert.Contains("desactivado", rechazada.GetProperty("message").GetString());
        }
        finally
        {
            await ConDb(db => db.Users.Where(u => u.Email == EmailCampo).ExecuteUpdateAsync(s => s
                .SetProperty(u => u.Activo, true).SetProperty(u => u.InactivadoAt, (DateTime?)null)));
        }
    }
}
