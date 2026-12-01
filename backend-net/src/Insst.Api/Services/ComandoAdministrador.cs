using System.Text;
using Insst.Api.Auth;
using Insst.Api.Controllers;
using Insst.Api.Data;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Services;

/// <summary>
/// Comando de consola para crear el primer administrador en una base nueva (o recuperar el acceso):
///
///   dotnet Insst.Api.dll crear-admin --email admin@empresa.pe [--nombre "Nombre"] [--restablecer]
///
/// La clave se pide por teclado sin mostrarla (o se lee de la entrada estándar si viene redirigida),
/// así no queda en el historial de la consola ni en ningún archivo. Usa la misma cadena de conexión
/// que la API. Con --restablecer, a una cuenta que ya existe le cambia la clave, la activa y le da
/// el rol Administrador.
/// </summary>
public static class ComandoAdministrador
{
    public const string Nombre = "crear-admin";
    private const int LargoMinimo = 12;

    public static async Task<int> EjecutarAsync(IServiceProvider servicios, string[] args)
    {
        if (!Console.IsOutputRedirected) Console.OutputEncoding = Encoding.UTF8;
        var email = Valor(args, "--email")?.Trim();
        var nombre = Valor(args, "--nombre")?.Trim();
        var restablecer = args.Contains("--restablecer");
        if (string.IsNullOrEmpty(email) || !email.Contains('@'))
        {
            Console.Error.WriteLine($"Uso: dotnet Insst.Api.dll {Nombre} --email admin@empresa.pe [--nombre \"Nombre\"] [--restablecer]");
            return 2;
        }

        using var scope = servicios.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var rol = await db.Roles.FirstOrDefaultAsync(r => r.Name == Privilegios.RolAdministrador);
        if (rol is null)
        {
            Console.Error.WriteLine("No existe el rol Administrador: ejecuta antes deploy/sembrar-roles-permisos.sql.");
            return 1;
        }

        var usuario = await db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.Email == email);
        if (usuario is not null && !restablecer)
        {
            Console.Error.WriteLine($"Ya existe una cuenta con {email}. Para cambiarle la clave y hacerla administradora, agrega --restablecer.");
            return 1;
        }

        var clave = PedirClave();
        if (clave is null) return 1;

        if (usuario is null)
        {
            usuario = new User { Email = email, Name = string.IsNullOrEmpty(nombre) ? "Administrador" : nombre };
            db.Users.Add(usuario);
        }
        else if (!string.IsNullOrEmpty(nombre))
        {
            usuario.Name = nombre;
        }
        usuario.Password = Privilegios.HashClave(clave);
        usuario.Activo = true;
        // Es la cuenta de emergencia: puede entrar con contraseña aunque su correo sea corporativo
        // (cada ingreso se avisa a los responsables del sistema).
        usuario.Emergencia = true;
        usuario.DebeCambiarClave = false;
        if (usuario.UserRoles.All(r => r.RoleId != rol.Id))
            usuario.UserRoles.Add(new UserRole { RoleId = rol.Id });

        // Una clave nueva invalida las sesiones abiertas de esa cuenta.
        if (usuario.Id != 0)
            await db.PersonalAccessTokens
                .Where(t => t.TokenableType == TokenService.TipoUsuario && t.TokenableId == usuario.Id)
                .ExecuteDeleteAsync();

        await db.SaveChangesAsync();
        Console.WriteLine(restablecer && usuario.Id != 0
            ? $"Listo: {email} es administrador y tiene la clave nueva."
            : $"Listo: se creó el administrador {email}.");
        return 0;
    }

    private static string? PedirClave()
    {
        string? clave, repetida;
        if (Console.IsInputRedirected)
        {
            clave = Console.ReadLine();
            repetida = clave;
        }
        else
        {
            clave = LeerOculto($"Clave (mínimo {LargoMinimo} caracteres): ");
            repetida = LeerOculto("Repite la clave: ");
        }

        if (string.IsNullOrEmpty(clave) || clave.Length < LargoMinimo)
        {
            Console.Error.WriteLine($"La clave debe tener al menos {LargoMinimo} caracteres.");
            return null;
        }
        if (Encoding.UTF8.GetByteCount(clave) > 72)
        {
            Console.Error.WriteLine("La clave no debe superar 72 bytes.");
            return null;
        }
        if (clave != repetida)
        {
            Console.Error.WriteLine("Las claves no coinciden.");
            return null;
        }
        return clave;
    }

    private static string LeerOculto(string mensaje)
    {
        Console.Write(mensaje);
        var texto = new StringBuilder();
        while (true)
        {
            var tecla = Console.ReadKey(intercept: true);
            if (tecla.Key == ConsoleKey.Enter) break;
            if (tecla.Key == ConsoleKey.Backspace)
            {
                if (texto.Length > 0) texto.Length--;
            }
            else if (!char.IsControl(tecla.KeyChar))
            {
                texto.Append(tecla.KeyChar);
            }
        }
        Console.WriteLine();
        return texto.ToString();
    }

    private static string? Valor(string[] args, string opcion)
    {
        var i = Array.IndexOf(args, opcion);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
