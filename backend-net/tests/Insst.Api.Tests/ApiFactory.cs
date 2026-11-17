using Insst.Api.Data;
using Insst.Api.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Insst.Api.Tests;

/// <summary>
/// Levanta la API completa en memoria contra una base de prueba propia
/// (InspeccionesSST_Test), que se borra y se vuelve a crear en cada ejecución.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    public const string BaseDePrueba = "InspeccionesSST_Test";

    public static string ConnectionString =>
        Environment.GetEnvironmentVariable("INSST_TEST_CONNECTION")
        ?? $@"Server=localhost\MSSQL2022;Database={BaseDePrueba};Trusted_Connection=True;TrustServerCertificate=True";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // "Testing" evita cargar appsettings.Development.json, que apunta a la base de desarrollo.
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", ConnectionString);
        builder.UseSetting("Storage:FotosRoot", CarpetaFotos);
        // Nunca enviar correos de verdad: las pruebas procesan la cola a mano con un SMTP falso.
        builder.UseSetting("Notificaciones:ColaActiva", "false");
        builder.UseSetting("Correo:Host", "");
    }

    /// <summary>Carpeta temporal para las fotos que suben las pruebas.</summary>
    public static readonly string CarpetaFotos = Path.Combine(Path.GetTempPath(), "insst-pruebas-fotos");
}

/// <summary>API con el límite de login alto, para las pruebas que inician sesión muchas veces.</summary>
public class ApiSinLimiteFactory : ApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Auth:LoginLimitPerAccount", "1000");
        builder.UseSetting("Auth:LoginLimitPerIp", "1000");
    }
}

/// <summary>Crea la base de prueba una sola vez y carga los datos mínimos.</summary>
public class BaseDePruebaFixture : IDisposable
{
    // Hash generado con password_hash() de PHP ($2y$), como los que guarda Laravel.
    public const string Password = "secreto-de-prueba";
    public const string HashLaravel = "$2y$10$733lt9pDruzCyUfKa/sUqO0RFvj67wkfSig6MmSJL2Sv7sTeyOG/G";

    public const string EmailActivo = "activo@prueba.test";
    public const string EmailInactivo = "inactivo@prueba.test";
    public const string EmailParaDesactivar = "desactivar@prueba.test";

    public BaseDePruebaFixture()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(ApiFactory.ConnectionString).Options;
        using var db = new AppDbContext(options);

        // Protección: nunca borrar una base que no sea la de prueba.
        if (db.Database.GetDbConnection().Database != ApiFactory.BaseDePrueba)
            throw new InvalidOperationException("Las pruebas solo pueden usar la base " + ApiFactory.BaseDePrueba);

        db.Database.EnsureDeleted();
        db.Database.Migrate();
        // Producción corre en SQL Server 2019: la base de prueba se comporta como esa versión.
        db.Database.ExecuteSqlRaw($"ALTER DATABASE [{ApiFactory.BaseDePrueba}] SET COMPATIBILITY_LEVEL = 150");

        var verMias = new Permission { Name = "mis-inspecciones.view", Resource = "mis-inspecciones", Action = "view" };
        var verInspecciones = new Permission { Name = "inspecciones.view", Resource = "inspecciones", Action = "view" };
        var personal = new Role { Name = "Personal", RolePermissions = [new RolePermission { Permission = verMias }] };
        db.AddRange(verInspecciones, personal);

        var empresa = new Empresa { Name = "Empresa de prueba" };
        var ficha = new Personal
        {
            Dni = DniAna, Nombres = "Ana", ApellidoPaterno = "Núñez", Empresa = empresa, Inspector = true,
            CorreoEmpresa = "ana@prueba.test",
        };
        db.Add(ficha);

        var administrador = new Role
        {
            Name = "Administrador",
            RolePermissions =
            [
                new RolePermission { Permission = verInspecciones },
                new RolePermission { Permission = new Permission { Name = "inspecciones.create", Resource = "inspecciones", Action = "create" } },
                new RolePermission { Permission = new Permission { Name = "inspecciones.update", Resource = "inspecciones", Action = "update" } },
                new RolePermission { Permission = new Permission { Name = "inspecciones.delete", Resource = "inspecciones", Action = "delete" } },
            ],
        };
        var otro = Usuario(EmailOtro, true, personal, null);
        db.AddRange(
            Usuario(EmailActivo, true, personal, ficha),
            Usuario(EmailInactivo, false, personal, null),
            Usuario(EmailParaDesactivar, true, personal, null),
            Usuario(EmailAdmin, true, administrador, null),
            otro);

        // Inspecciones creadas por otro usuario: en una participa la ficha de Ana como inspectora
        // (sin cargo asignado, caso que Laravel ocultaba), en otra no, y una está borrada.
        db.AddRange(
            Inspeccion(LocalIdConAna, otro, empresa, new DateTime(2026, 3, 2, 9, 0, 0),
                inspector: ficha, hallazgos: ["Bajo", "Alto", "Medio"]),
            Inspeccion(LocalIdAjena, otro, empresa, new DateTime(2026, 3, 1, 9, 0, 0)),
            Inspeccion(LocalIdBorrada, otro, empresa, new DateTime(2026, 2, 1, 9, 0, 0), borrada: true));

        db.Add(new Campania { Nombre = "Campaña 2026", AnioInicio = 2026, AnioFin = 2027 });
        db.SaveChanges();
    }

    public const string EmailAdmin = "admin@prueba.test";
    public const string DniAna = "12345678";
    public const string EmailOtro = "otro@prueba.test";
    public const string LocalIdConAna = "00000000-0000-4000-8000-000000000001";
    public const string LocalIdAjena = "00000000-0000-4000-8000-000000000002";
    public const string LocalIdBorrada = "00000000-0000-4000-8000-000000000003";

    private static Inspeccion Inspeccion(string localId, User autor, Empresa empresa, DateTime fecha,
        Personal? inspector = null, string[]? hallazgos = null, bool borrada = false)
    {
        var inspeccion = new Inspeccion
        {
            LocalId = localId,
            User = autor,
            Empresa = empresa,
            NumeroRegistro = "REG-" + localId[^1],
            FechaHoraInspeccion = fecha,
            ServerUpdatedAt = DateTime.UtcNow,
            DeletedAt = borrada ? DateTime.UtcNow : null,
        };
        if (inspector is not null)
        {
            inspeccion.Inspectores.Add(new InspeccionInspector
            {
                LocalId = Guid.NewGuid().ToString(),
                Personal = inspector,
                FechaFirma = new DateOnly(2026, 3, 2),
            });
        }
        foreach (var nivel in hallazgos ?? [])
        {
            inspeccion.Resultados.Add(new ResultadoInspeccion
            {
                LocalId = Guid.NewGuid().ToString(),
                Descripcion = "Hallazgo " + nivel,
                NivelRiesgo = nivel,
            });
        }
        return inspeccion;
    }

    private static User Usuario(string email, bool activo, Role rol, Personal? ficha) => new()
    {
        Name = email,
        Email = email,
        Password = HashLaravel,
        Activo = activo,
        Personal = ficha,
        UserRoles = [new UserRole { Role = rol }],
    };

    public void Dispose() { }
}

[CollectionDefinition("api")]
public class ApiCollection : ICollectionFixture<BaseDePruebaFixture>;
