using Insst.Api.Data;
using Insst.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Insst.Api.Tests;

/// <summary>El comando crear-admin, que da el primer acceso en una base nueva.</summary>
[Collection("api")]
public class ComandoAdministradorTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Email = "primer.admin@prueba.test";

    private async Task<int> Ejecutar(string clave, params string[] opciones)
    {
        var anterior = Console.In;
        Console.SetIn(new StringReader(clave + Environment.NewLine));
        try
        {
            return await ComandoAdministrador.EjecutarAsync(factory.Services, ["crear-admin", .. opciones]);
        }
        finally
        {
            Console.SetIn(anterior);
        }
    }

    private async Task<Models.User> Cuenta()
    {
        using var scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.AsNoTracking()
            .Include(u => u.UserRoles).ThenInclude(r => r.Role)
            .SingleAsync(u => u.Email == Email);
    }

    [Fact]
    public async Task Crea_el_administrador_y_solo_cambia_una_cuenta_existente_si_se_pide()
    {
        // Este comando lee la clave de la entrada estándar solo si viene redirigida, como en las pruebas.
        if (!Console.IsInputRedirected) return;

        Assert.Equal(2, await Ejecutar("clave-muy-segura-1"));                        // falta --email
        Assert.Equal(1, await Ejecutar("corta", "--email", Email));                  // clave corta
        Assert.Equal(0, await Ejecutar("clave-muy-segura-1", "--email", Email, "--nombre", "Primer Admin"));

        var cuenta = await Cuenta();
        Assert.True(cuenta.Activo);
        Assert.Equal("Primer Admin", cuenta.Name);
        Assert.Equal("Administrador", Assert.Single(cuenta.UserRoles).Role!.Name);
        Assert.StartsWith("$2y$", cuenta.Password);
        Assert.True(BCrypt.Net.BCrypt.Verify("clave-muy-segura-1", cuenta.Password));

        // Sin --restablecer no toca una cuenta que ya existe.
        Assert.Equal(1, await Ejecutar("otra-clave-segura-2", "--email", Email));
        Assert.True(BCrypt.Net.BCrypt.Verify("clave-muy-segura-1", (await Cuenta()).Password));

        Assert.Equal(0, await Ejecutar("otra-clave-segura-2", "--email", Email, "--restablecer"));
        cuenta = await Cuenta();
        Assert.True(BCrypt.Net.BCrypt.Verify("otra-clave-segura-2", cuenta.Password));
        Assert.Single(cuenta.UserRoles);
    }
}
