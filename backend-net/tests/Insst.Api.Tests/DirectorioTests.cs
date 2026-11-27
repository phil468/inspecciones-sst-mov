using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services.Directorio;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Insst.Api.Tests;

/// <summary>Lista fija en lugar de la base general del .31.</summary>
public class FuenteDirectorioFalsa(bool configurada = true) : IFuenteDirectorio
{
    public static readonly FilaDirectorio[] Filas =
    [
        new("1", "00469781", "Pérez", "García", "Juan Carlos", "Supervisor", "Sede Norte", "SSOMAC", "VIGENTE", "jperez@empresa.test", "juan@personal.test", null),
        new("2", "70000002", "Quispe", "Mamani", "María", "Analista", "Sede Sur", "Logística", "VIGENTE", null, null, null),
        new("3", "41234567", "Pereyra", "Luna", "Juana", "Técnico", "Sede Norte", "Taller", "VIGENTE", null, null, null),
        // Solo para la prueba de registro desde una inspección (ninguna otra prueba la usa).
        new("5", "45678123", "Rojas", "Paz", "Rosa", "Inspectora de calidad", "Sede Este", "Calidad", "VIGENTE", "rrojas@empresa.test", null, null),
        new("4", "071100009", "Cesado", "Reciente", "Pedro", "Operario", "Sede Sur", "Taller", "CESADO", null, null, new DateOnly(2026, 11, 15)),
    ];

    public bool Configurada => configurada;
    public Task<IReadOnlyList<FilaDirectorio>> LeerAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<FilaDirectorio>>(Filas);
}

public class ApiConDirectorioFactory : ApiSinLimiteFactory
{
    protected virtual bool Configurado => true;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Directorio:MinutosEntreCesados", "0"); // la prueba la ejecuta a mano
        builder.UseSetting("Directorio:HorasEntreImportaciones", "0");
        builder.ConfigureTestServices(s => s.AddSingleton<IFuenteDirectorio>(new FuenteDirectorioFalsa(Configurado)));
    }
}

public class ApiSinDirectorioFactory : ApiConDirectorioFactory
{
    protected override bool Configurado => false;
}

public class BusquedaDirectorioTests
{
    private static DirectorioPersonal.Instantanea Datos()
    {
        var d = new DirectorioPersonal(new FuenteDirectorioFalsa(),
            Microsoft.Extensions.Options.Options.Create(new OpcionesDirectorio()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<DirectorioPersonal>.Instance);
        return d.ObtenerAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    [Theory]
    [InlineData("juan perez")]
    [InlineData("perez juan")]
    [InlineData("PÉREZ garcía")]
    [InlineData("per gar jua")]
    [InlineData("469781")]
    [InlineData("00469781")]
    [InlineData("carlos")]
    public void Encuentra_en_cualquier_orden_sin_tildes_y_por_documento(string consulta)
    {
        var resultado = DirectorioPersonal.Buscar(Datos(), consulta, 10).ToList();
        Assert.Contains(resultado, f => f.Documento == "00469781");
    }

    [Fact]
    public void Exige_todas_las_palabras_y_pone_primero_la_coincidencia_exacta()
    {
        var datos = Datos();
        Assert.Empty(DirectorioPersonal.Buscar(datos, "juan quispe", 10));
        // "pere" coincide con Pérez y Pereyra; "juana" es exacta solo para Pereyra.
        Assert.Equal("41234567", DirectorioPersonal.Buscar(datos, "pere juana", 10).First().Documento);
    }

    [Fact]
    public void Nunca_devuelve_cesados()
    {
        Assert.Empty(DirectorioPersonal.Buscar(Datos(), "pedro", 10));
        Assert.Single(Datos().Cesados);
    }
}

[Collection("api")]
public class DirectorioApiTests : IClassFixture<ApiConDirectorioFactory>
{
    private const string EmailDora = "dora.directorio@prueba.test";
    private readonly ApiConDirectorioFactory _factory;
    private readonly HttpClient _client;

    public DirectorioApiTests(ApiConDirectorioFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!db.Users.Any(u => u.Email == EmailDora))
        {
            var permiso = db.Permissions.FirstOrDefault(p => p.Name == "personal.create")
                ?? new Permission { Name = "personal.create", Resource = "personal", Action = "create" };
            db.Users.Add(new User
            {
                Name = "Dora", Email = EmailDora, Password = BaseDePruebaFixture.HashLaravel,
                UserRoles = [new UserRole { Role = new Role { Name = "AltaDePersonal", RolePermissions = [new RolePermission { Permission = permiso }] } }],
            });
            db.SaveChanges();
        }
        if (!db.Users.Any(u => u.Email == EmailCarla))
        {
            Permission Permiso(string nombre) => db.Permissions.FirstOrDefault(p => p.Name == nombre)
                ?? new Permission { Name = nombre, Resource = nombre.Split('.')[0], Action = nombre.Split('.')[1] };
            db.Users.Add(new User
            {
                Name = "Carla", Email = EmailCarla, Password = BaseDePruebaFixture.HashLaravel,
                UserRoles =
                [
                    new UserRole
                    {
                        Role = new Role
                        {
                            Name = "AltaDePersonalYCatalogos",
                            RolePermissions = new[] { "personal.create", "fundos.create", "cargos.create", "areas.create" }
                                .Select(n => new RolePermission { Permission = Permiso(n) }).ToList(),
                        },
                    },
                ],
            });
            db.SaveChanges();
        }
    }

    private const string EmailCarla = "carla.directorio@prueba.test";

    private async Task<string> Login(string email)
    {
        var res = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = BaseDePruebaFixture.Password });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("token").GetString()!;
    }

    private async Task<HttpResponseMessage> Get(string url, string token, string? siNoCoincide = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/" + url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (siNoCoincide is not null) req.Headers.TryAddWithoutValidation("If-None-Match", siNoCoincide);
        return await _client.SendAsync(req);
    }

    [Fact]
    public async Task Busca_personal_vigente_con_los_campos_del_directorio()
    {
        var res = await Get("directorio/personal?q=perez%20juan", await Login(EmailDora));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var data = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        var juan = data.EnumerateArray().Single(x => x.GetProperty("documento").GetString() == "00469781");
        Assert.Equal("Juan Carlos", juan.GetProperty("nombres").GetString());
        Assert.Equal("jperez@empresa.test", juan.GetProperty("correo").GetString());
        Assert.Equal("juan@personal.test", juan.GetProperty("correo_personal").GetString());
        Assert.Equal("Supervisor", juan.GetProperty("puesto").GetString());
    }

    [Fact]
    public async Task El_paquete_trae_vigentes_y_documentos_cesados_y_no_se_repite_si_no_cambio()
    {
        var token = await Login(EmailDora);
        var res = await Get("directorio/personal/paquete", token);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(4, json.GetProperty("personal").GetArrayLength());
        Assert.Equal("071100009", json.GetProperty("cesados")[0].GetString());

        var segunda = await Get("directorio/personal/paquete", token, res.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.NotModified, segunda.StatusCode);
    }

    private async Task<JsonElement> Catalogos(string token, object cuerpo)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/directorio/catalogos") { Content = JsonContent.Create(cuerpo) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
    }

    [Fact]
    public async Task Sede_cargo_y_area_del_directorio_se_informan_y_se_crean_solo_al_confirmar()
    {
        var admin = await Login(EmailCarla);
        var sufijo = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        long empresaId, inactivoId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            empresaId = db.Empresas.Select(e => e.Id).First();
            var inactivo = new Cargo { Name = $"Técnico {sufijo}", Estado = 0 };
            db.Cargos.Add(inactivo);
            db.SaveChanges();
            inactivoId = inactivo.Id;
        }
        var cuerpo = new { empresa_id = empresaId, sede = $"OFICINA  MIRAFLORES {sufijo}", puesto = $"PROGRAMADOR SENIOR {sufijo}", area = $"SISTEMAS {sufijo}", crear = false };

        // 1) Consulta: nada se crea todavía.
        var data = await Catalogos(admin, cuerpo);
        Assert.Equal("falta", data.GetProperty("sede").GetProperty("estado").GetString());
        Assert.Equal($"OFICINA MIRAFLORES {sufijo}", data.GetProperty("sede").GetProperty("nombre").GetString());
        Assert.Equal("falta", data.GetProperty("cargo").GetProperty("estado").GetString());
        Assert.Equal("falta", data.GetProperty("area").GetProperty("estado").GetString());

        // 2) Confirmado: se crean y vuelven con su id y sus datos para el catálogo del dispositivo.
        data = await Catalogos(admin, new { cuerpo.empresa_id, cuerpo.sede, cuerpo.puesto, cuerpo.area, crear = true });
        foreach (var campo in new[] { "sede", "cargo", "area" })
        {
            Assert.Equal("creado", data.GetProperty(campo).GetProperty("estado").GetString());
            Assert.True(data.GetProperty(campo).GetProperty("id").GetInt64() > 0);
            Assert.Equal(data.GetProperty(campo).GetProperty("id").GetInt64(), data.GetProperty(campo).GetProperty("item").GetProperty("id").GetInt64());
        }

        // 3) Otra vez, escrito distinto (minúsculas, tildes): ya existen, no se duplican.
        data = await Catalogos(admin, new { empresa_id = empresaId, sede = $"oficina miraflóres {sufijo}", puesto = $"programador senior {sufijo}", area = $"sistemas {sufijo}", crear = true });
        foreach (var campo in new[] { "sede", "cargo", "area" })
            Assert.Equal("existe", data.GetProperty(campo).GetProperty("estado").GetString());

        // 4) Un cargo desactivado se reactiva en lugar de crear otro.
        data = await Catalogos(admin, new { puesto = $"TECNICO {sufijo}", crear = false });
        Assert.Equal("inactivo", data.GetProperty("cargo").GetProperty("estado").GetString());
        data = await Catalogos(admin, new { puesto = $"TECNICO {sufijo}", crear = true });
        Assert.Equal("reactivado", data.GetProperty("cargo").GetProperty("estado").GetString());
        Assert.Equal(inactivoId, data.GetProperty("cargo").GetProperty("id").GetInt64());

        // 5) Sin empresa no se puede crear el área (las áreas son de una empresa).
        data = await Catalogos(admin, new { area = $"OTRA {sufijo}", crear = true });
        Assert.Equal("sin_empresa", data.GetProperty("area").GetProperty("estado").GetString());

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(1, db.Cargos.Count(c => c.Name!.EndsWith(sufijo) && c.Name.StartsWith("PROGRAMADOR")));
            Assert.Equal(1, db.Fundos.Count(f => f.Nombre.EndsWith(sufijo)));
        }
    }

    [Fact]
    public async Task Sin_permiso_del_catalogo_informa_pero_no_crea()
    {
        var dora = await Login(EmailDora); // solo personal.create
        var sufijo = Guid.NewGuid().ToString("N")[..6];
        var data = await Catalogos(dora, new { puesto = $"Cargo {sufijo}", sede = $"Sede {sufijo}", crear = true });
        Assert.Equal("sin_permiso", data.GetProperty("cargo").GetProperty("estado").GetString());
        Assert.Equal("sin_permiso", data.GetProperty("sede").GetProperty("estado").GetString());
        using var scope = _factory.Services.CreateScope();
        Assert.False(scope.ServiceProvider.GetRequiredService<AppDbContext>().Cargos.Any(c => c.Name == $"Cargo {sufijo}"));
    }

    private async Task<(HttpStatusCode Status, JsonElement Json)> Registrar(string token, object cuerpo)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/directorio/registrar") { Content = JsonContent.Create(cuerpo) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await _client.SendAsync(req);
        return (res.StatusCode, await res.Content.ReadFromJsonAsync<JsonElement>());
    }

    [Fact]
    public async Task Quien_arma_inspecciones_registra_a_una_persona_del_directorio_con_sus_catalogos()
    {
        long empresaId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Personal.IgnoreQueryFilters().Where(p => p.Dni == "45678123").ExecuteDeleteAsync();
            empresaId = db.Empresas.Select(e => e.Id).First();
        }
        // El administrador de prueba solo tiene permisos de inspecciones (ni personal ni catálogos).
        var admin = await Login(BaseDePruebaFixture.EmailAdmin);

        var (status, json) = await Registrar(admin, new { documento = "45678123", empresa_id = empresaId });
        Assert.Equal(HttpStatusCode.Created, status);
        var data = json.GetProperty("data");
        Assert.Equal("creado", data.GetProperty("estado").GetString());
        var p = data.GetProperty("personal");
        Assert.Equal("45678123", p.GetProperty("dni").GetString());
        Assert.Equal("Rosa", p.GetProperty("nombres").GetString());
        Assert.Equal("Rojas", p.GetProperty("apellido_paterno").GetString());
        // Cargo, área y sede se crearon (o ya existían) aunque no tenga esos permisos.
        var cargo = data.GetProperty("catalogos").GetProperty("cargo");
        Assert.Contains(cargo.GetProperty("estado").GetString(), new[] { "creado", "existe", "reactivado" });
        Assert.Equal(cargo.GetProperty("id").GetInt64(), p.GetProperty("cargo_id").GetInt64());
        Assert.Equal(data.GetProperty("catalogos").GetProperty("area").GetProperty("id").GetInt64(), p.GetProperty("area_id").GetInt64());
        Assert.Contains(data.GetProperty("catalogos").GetProperty("sede").GetProperty("estado").GetString(), new[] { "creado", "existe", "reactivado" });

        // Otra vez (o con ceros a la izquierda): ya existe, no se duplica.
        (status, json) = await Registrar(admin, new { documento = "045678123", empresa_id = empresaId });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("existente", json.GetProperty("data").GetProperty("estado").GetString());
        Assert.Equal(p.GetProperty("id").GetInt64(), json.GetProperty("data").GetProperty("personal").GetProperty("id").GetInt64());

        // Solo personas vigentes del directorio: ni cesados ni documentos inventados.
        Assert.Equal(HttpStatusCode.NotFound, (await Registrar(admin, new { documento = "071100009" })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Registrar(admin, new { documento = "11112222" })).Status);
    }

    [Fact]
    public async Task Sin_permiso_de_personal_ni_inspecciones_responde_403()
    {
        var ana = await Login(BaseDePruebaFixture.EmailActivo);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get("directorio/personal?q=juan", ana)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Get("directorio/personal/paquete", ana)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Registrar(ana, new { documento = "45678123" })).Status);
    }

    [Fact]
    public async Task Marca_como_cesado_solo_a_quien_ya_existe_en_la_app()
    {
        long idCesado, idVigente;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            // Mismo documento sin los ceros de la izquierda.
            // La base de prueba puede venir de una ejecución anterior: se reutilizan y se reactivan.
            var cesado = await db.Personal.FirstOrDefaultAsync(p => p.Dni == "71100009")
                ?? db.Personal.Add(new Personal { Dni = "71100009", Nombres = "Pedro", ApellidoPaterno = "Cesado" }).Entity;
            var vigente = await db.Personal.FirstOrDefaultAsync(p => p.Dni == "70000002")
                ?? db.Personal.Add(new Personal { Dni = "70000002", Nombres = "María", ApellidoPaterno = "Quispe" }).Entity;
            cesado.Cesado = 0; cesado.FechaCese = null;
            vigente.Cesado = 0;
            await db.SaveChangesAsync();
            (idCesado, idVigente) = (cesado.Id, vigente.Id);
        }

        var marcados = await _factory.Services.GetRequiredService<SincronizacionCesados>().AplicarAsync(CancellationToken.None);
        Assert.True(marcados >= 1);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var cesado = await db.Personal.AsNoTracking().SingleAsync(p => p.Id == idCesado);
            Assert.Equal(1, cesado.Cesado);
            Assert.Equal(new DateOnly(2026, 11, 15), cesado.FechaCese);
            Assert.Equal(0, (await db.Personal.AsNoTracking().SingleAsync(p => p.Id == idVigente)).Cesado);
            // Nunca crea personal: Pedro existía; nadie más del directorio se agregó.
            Assert.False(await db.Personal.AnyAsync(p => p.Dni == "41234567"));
        }
    }
}

[Collection("api")]
public class DirectorioSinConfigurarTests(ApiSinDirectorioFactory factory) : IClassFixture<ApiSinDirectorioFactory>
{
    [Fact]
    public async Task Sin_conexion_configurada_responde_503_con_un_mensaje_claro()
    {
        const string email = "dario.directorio@prueba.test";
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!db.Users.Any(u => u.Email == email))
            {
                var permiso = db.Permissions.FirstOrDefault(p => p.Name == "inspecciones.create")
                    ?? new Permission { Name = "inspecciones.create", Resource = "inspecciones", Action = "create" };
                db.Users.Add(new User
                {
                    Name = "Darío", Email = email, Password = BaseDePruebaFixture.HashLaravel,
                    UserRoles = [new UserRole { Role = new Role { Name = "InspectorDirectorio", RolePermissions = [new RolePermission { Permission = permiso }] } }],
                });
                db.SaveChanges();
            }
        }
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = BaseDePruebaFixture.Password });
        login.EnsureSuccessStatusCode();
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("token").GetString();
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/directorio/personal?q=juan");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
    }
}
