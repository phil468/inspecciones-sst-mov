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

    /// <summary>
    /// Gestiona personal y usuarios. Sin <paramref name="administrador"/> no es administrador; con él, además
    /// tiene el rol Administrador (y el de Personal, para poder editar a usuarios de ese rol).
    /// </summary>
    private async Task<string> LoginGestor(bool administrador = false)
    {
        var email = administrador ? "admin.cuentas@prueba.test" : "gestor.accesos@prueba.test";
        await ConDb(async db =>
        {
            if (await db.Users.AnyAsync(u => u.Email == email)) return 0;
            var rol = await db.Roles.FirstOrDefaultAsync(r => r.Name == "Gestor de accesos");
            if (rol is null)
            {
                rol = new Role { Name = "Gestor de accesos" };
                foreach (var nombre in new[] { "personal.view", "personal.update", "users.update" })
                    rol.RolePermissions.Add(new RolePermission { Permission = await db.Permissions.FirstOrDefaultAsync(x => x.Name == nombre)
                        ?? new Permission { Name = nombre, Resource = nombre.Split('.')[0], Action = nombre.Split('.')[1] } });
            }
            var u = new User { Name = "Gestor", Email = email, Password = BaseDePruebaFixture.HashLaravel, Activo = true, UserRoles = [new UserRole { Role = rol }] };
            if (administrador)
                foreach (var nombre in new[] { "Administrador", "Personal" })
                    u.UserRoles.Add(new UserRole { Role = await db.Roles.SingleAsync(r => r.Name == nombre) });
            db.Users.Add(u);
            return await db.SaveChangesAsync();
        });
        return await Login(email);
    }

    /// <summary>Usuario de una ficha, con contraseña conocida y el rol indicado.</summary>
    private Task<long> NuevoUsuario(long personalId, string email, string rol = "Personal", string clave = "Clave2026x") => ConDb(async db =>
    {
        await db.Users.Where(u => u.Email == email || u.Email.StartsWith(email + "#")).ExecuteDeleteAsync();
        var r = await db.Roles.FirstOrDefaultAsync(x => x.Name == rol) ?? new Role { Name = rol };
        var u = new User { Name = "Usuario", Email = email, Password = Privilegios.HashClave(clave), Activo = true, PersonalId = personalId,
            UserRoles = [new UserRole { Role = r }] };
        db.Users.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    });

    private Task<(HttpStatusCode Status, JsonElement Json)> EditarFicha(string token, long id, string dni, string? correo) =>
        Enviar(HttpMethod.Put, $"/api/v1/personal/{id}", token, new { dni, nombres = "Sofía", apellido_paterno = "Sincronía", correo_empresa = correo });

    [Fact]
    public async Task El_correo_del_usuario_y_el_de_su_ficha_cambian_juntos()
    {
        var ficha = await NuevaFicha("SINC-01", "Sofía Sincronía", "sofia@contratista.test");
        var otra = await NuevaFicha("SINC-02", "Otra Ficha", "sofia.nueva@contratista.test");
        var usuario = await NuevoUsuario(ficha, "sofia@contratista.test");
        foreach (var c in new[] { "sofia.final@contratista.test", "sofia.sinc@movitecnica.com.pe", "sofia.otra@contratista.test" })
            await ConDb(db => db.Users.Where(u => u.Email == c).ExecuteDeleteAsync());
        var admin = await LoginGestor(administrador: true);
        Task<User> Cuenta() => ConDb(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == usuario));
        Task<string?> Correo(long id) => ConDb(db => db.Personal.Where(p => p.Id == id).Select(p => p.CorreoEmpresa).SingleAsync());

        // 1. Desde Usuarios: la ficha toma el correo nuevo y la otra ficha que lo tenía lo pierde.
        var (status, _) = await Enviar(HttpMethod.Put, $"/api/v1/usuarios/{usuario}", admin, new { email = "sofia.nueva@contratista.test" });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("sofia.nueva@contratista.test", await Correo(ficha));
        Assert.Null(await Correo(otra));

        // 2. Desde Personal: el usuario cambia de correo y conserva su contraseña.
        (status, var json) = await EditarFicha(admin, ficha, "SINC-01", "sofia.final@contratista.test");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("correo_actualizado", json.GetProperty("usuario_accion").GetString());
        Assert.False(json.GetProperty("acceso_pendiente").GetBoolean());
        Assert.Equal("sofia.final@contratista.test", (await Cuenta()).Email);
        Assert.Equal(HttpStatusCode.OK, (await LoginRaw("sofia.final@contratista.test", "Clave2026x")).StatusCode);

        // A correo corporativo: entra con Microsoft. De vuelta a otro dominio: queda pendiente de contraseña.
        (status, _) = await EditarFicha(admin, ficha, "SINC-01", "sofia.sinc@movitecnica.com.pe");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("sofia.sinc@movitecnica.com.pe", (await Cuenta()).Email);
        (status, json) = await EditarFicha(admin, ficha, "SINC-01", "sofia.otra@contratista.test");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(json.GetProperty("acceso_pendiente").GetBoolean());
        Assert.True((await Cuenta()).DebeCambiarClave);
        Assert.Equal(usuario, (await Cuenta()).Id); // siempre el mismo usuario

        // El correo del usuario activo de otra persona no se puede tomar, ni dejar la ficha sin correo.
        var ocupada = await NuevaFicha("SINC-03", "Ocupa Correo", "ocupado@contratista.test");
        await NuevoUsuario(ocupada, "ocupado@contratista.test");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await EditarFicha(admin, ficha, "SINC-01", "ocupado@contratista.test")).Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await EditarFicha(admin, ficha, "SINC-01", null)).Status);
        Assert.Equal("sofia.otra@contratista.test", (await Cuenta()).Email);

        // Quien gestiona personal sin ser administrador no cambia el acceso de un supervisor.
        var supervisora = await NuevaFicha("SINC-04", "Sara Supervisora", "sara.sup@contratista.test");
        await NuevoUsuario(supervisora, "sara.sup@contratista.test", rol: "Supervisor");
        var gestor = await LoginGestor();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await EditarFicha(gestor, supervisora, "SINC-04", "sara.otra@contratista.test")).Status);
    }

    [Fact]
    public async Task Pasar_un_usuario_con_historial_a_otra_persona_crea_uno_nuevo_y_los_pendientes_se_traspasan()
    {
        const string correo = "puesto.almacen@contratista.test";
        var previo = await NuevaFicha("TRAS-01", "Pablo Previo");
        var nueva = await NuevaFicha("TRAS-02", "Nora Nueva");
        var usuario = await NuevoUsuario(previo, correo);
        var (abierto, cerrado, inspeccion) = await ConDb(async db =>
        {
            // Historial del usuario: una inspección suya con un hallazgo abierto y otro cerrado de Pablo.
            var i = new Inspeccion
            {
                LocalId = Guid.NewGuid().ToString(), UserId = usuario, EmpresaId = _empresaId, NumeroRegistro = "TRAS-1",
                ServerUpdatedAt = DateTime.UtcNow, // la base es compartida: que no aparezca en otras descargas
                Resultados =
                [
                    new ResultadoInspeccion { LocalId = Guid.NewGuid().ToString(), Descripcion = "Extintor vencido", NivelRiesgo = "Alto", ResponsableId = previo },
                    new ResultadoInspeccion { LocalId = Guid.NewGuid().ToString(), Descripcion = "Piso mojado", NivelRiesgo = "Bajo", ResponsableId = previo,
                        Estado = Valores.Cerrado },
                ],
            };
            db.Inspecciones.Add(i);
            await db.SaveChangesAsync();
            return (i.Resultados[0].Id, i.Resultados[1].Id, i.Id);
        });
        var admin = await LoginGestor(administrador: true);

        // 5. Primero avisa; al confirmar, el usuario de Pablo se queda con su historial y Nora recibe uno nuevo.
        var (status, json) = await Enviar(HttpMethod.Put, $"/api/v1/usuarios/{usuario}", admin, new { personal_id = nueva });
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("TRASPASO_REQUERIDO", json.GetProperty("error_code").GetString());
        (status, json) = await Enviar(HttpMethod.Put, $"/api/v1/usuarios/{usuario}", admin, new { personal_id = nueva, confirmar_traspaso = true });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(1, json.GetProperty("pendientes_anterior").GetProperty("hallazgos_abiertos").GetInt32());
        await ConDb(async db =>
        {
            var anterior = await db.Users.SingleAsync(u => u.Id == usuario);
            Assert.False(anterior.Activo);
            Assert.Equal(previo, anterior.PersonalId);
            Assert.Equal(correo, anterior.EmailAnterior);
            var nuevo = await db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role).SingleAsync(u => u.Email == correo);
            Assert.Equal(nueva, nuevo.PersonalId);
            Assert.Equal("Personal", Assert.Single(nuevo.UserRoles).Role!.Name);
            Assert.True(nuevo.DebeCambiarClave);
            Assert.Equal(correo, await db.Personal.Where(p => p.Id == nueva).Select(p => p.CorreoEmpresa).SingleAsync());
            return 0;
        });
        Assert.Single(_factory.Correo.Para(correo)); // su contraseña temporal

        // 6. Los hallazgos abiertos de Pablo pasan a Nora; el cerrado sigue siendo de Pablo.
        var version = await ConDb(db => db.Inspecciones.Where(i => i.Id == inspeccion).Select(i => i.Version).SingleAsync());
        Assert.Equal(1, (await Enviar(HttpMethod.Get, $"/api/v1/personal/{previo}/pendientes", admin)).Json
            .GetProperty("data").GetProperty("hallazgos_abiertos").GetInt32());
        (status, json) = await Enviar(HttpMethod.Post, $"/api/v1/personal/{previo}/traspasar-pendientes", admin, new { a_personal_id = nueva });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(1, json.GetProperty("data").GetProperty("traspasados").GetInt32());
        await ConDb(async db =>
        {
            Assert.Equal(nueva, await db.ResultadosInspeccion.Where(r => r.Id == abierto).Select(r => r.ResponsableId).SingleAsync());
            Assert.Equal(previo, await db.ResultadosInspeccion.Where(r => r.Id == cerrado).Select(r => r.ResponsableId).SingleAsync());
            Assert.True(await db.Inspecciones.Where(i => i.Id == inspeccion).Select(i => i.Version).SingleAsync() > version);
            Assert.Contains(await db.AuditoriaInspecciones.Where(a => a.InspeccionId == inspeccion).Select(a => a.Detalle).ToListAsync(),
                d => d != null && d.Contains("traspaso de pendientes"));
            // Nora recibe el aviso «Hallazgos pendientes» (queda en el historial); a Pablo no se le avisa.
            Assert.True(await db.NotificationLogs.AnyAsync(l => l.InspeccionId == inspeccion && l.PersonalId == nueva && l.Canal == "email"
                && l.Estado != "omitted"));
            Assert.False(await db.NotificationLogs.AnyAsync(l => l.InspeccionId == inspeccion && l.PersonalId == previo));
            // La base es compartida con otras pruebas que cuentan inspecciones.
            await db.NotificationLogs.Where(l => l.InspeccionId == inspeccion).ExecuteDeleteAsync();
            await db.AuditoriaInspecciones.Where(a => a.InspeccionId == inspeccion).ExecuteDeleteAsync();
            await db.ResultadosInspeccion.IgnoreQueryFilters().Where(r => r.InspeccionId == inspeccion).ExecuteDeleteAsync();
            await db.Inspecciones.IgnoreQueryFilters().Where(i => i.Id == inspeccion).ExecuteDeleteAsync();
            return 0;
        });

        // Un usuario sin historial sí cambia de persona directamente (corregir una vinculación equivocada).
        var sinUso = await NuevaFicha("TRAS-03", "Ficha Equivocada");
        var correcta = await NuevaFicha("TRAS-04", "Ficha Correcta");
        var limpio = await NuevoUsuario(sinUso, "sin.uso@contratista.test");
        (status, _) = await Enviar(HttpMethod.Put, $"/api/v1/usuarios/{limpio}", admin, new { personal_id = correcta });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(correcta, await ConDb(db => db.Users.Where(u => u.Id == limpio).Select(u => u.PersonalId).SingleAsync()));
    }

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

    [Fact]
    public async Task La_ficha_muestra_el_estado_del_acceso_y_se_reenvia_la_contrasena_temporal()
    {
        const string externo = "acceso.externo@contratista.test";
        await ConDb(db => db.Users.Where(u => u.Email == externo).ExecuteDeleteAsync());
        var sinCorreo = await NuevaFicha("ACC-01", "Sin Correo");
        var corporativo = await NuevaFicha("ACC-02", "Con Microsoft", "acceso.corp@movitecnica.com.pe");
        var otroDominio = await NuevaFicha("ACC-03", "Contratista Externo", externo);
        var admin = await LoginGestor();

        async Task<string> Estado(long id)
        {
            var (status, json) = await Enviar(HttpMethod.Get, $"/api/v1/personal/accesos?ids={id}", admin);
            Assert.Equal(HttpStatusCode.OK, status);
            return json.GetProperty("data")[0].GetProperty("estado").GetString()!;
        }

        Assert.Equal("sin_correo", await Estado(sinCorreo));
        Assert.Equal("microsoft", await Estado(corporativo));
        Assert.Equal("sin_acceso", await Estado(otroDominio));

        // Dar acceso: crea el usuario y envía la contraseña temporal.
        var (dar, _) = await Enviar(HttpMethod.Post, $"/api/v1/personal/{otroDominio}/asegurar-acceso", admin, new { correo_empresa = externo });
        Assert.Equal(HttpStatusCode.OK, dar);
        Assert.Equal("pendiente", await Estado(otroDominio));
        Assert.Single(_factory.Correo.Para(externo));

        // Sin permisos de gestión no se reenvía; el administrador sí.
        var campo = await Login(EmailCampo);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Post, $"/api/v1/personal/{otroDominio}/reenviar-acceso", campo)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Post, $"/api/v1/personal/{otroDominio}/reenviar-acceso", admin)).Status);
        Assert.Equal(2, _factory.Correo.Para(externo).Count);

        // Ya eligió su contraseña: queda con acceso.
        await ConDb(db => db.Users.Where(u => u.Email == externo).ExecuteUpdateAsync(s => s.SetProperty(u => u.DebeCambiarClave, false)));
        Assert.Equal("con_acceso", await Estado(otroDominio));

        // Sin usuario no hay nada que reenviar.
        Assert.Equal(HttpStatusCode.NotFound, (await Enviar(HttpMethod.Post, $"/api/v1/personal/{sinCorreo}/reenviar-acceso", admin)).Status);
    }
}
