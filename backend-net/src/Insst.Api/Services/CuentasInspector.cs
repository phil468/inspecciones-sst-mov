using System.Security.Cryptography;
using Insst.Api.Data;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Services;

/// <summary>Origen de la marca de inspector de una ficha (columna personal.inspector_origen).</summary>
public static class OrigenInspector
{
    /// <summary>La puso la tarea del directorio por el área (p. ej. SSOMAC).</summary>
    public const string Automatico = "auto";
    /// <summary>Un administrador la quitó aunque el área la daría: la tarea no la vuelve a poner.</summary>
    public const string Excluido = "excluido";
    // null = la puso o quitó una persona (o es anterior a esta regla). Aun así, si la persona sale del
    // área inspectora, la tarea le quita la marca.
}

/// <summary>
/// Cuenta de acceso de un inspector: la necesita para firmar y aprobar fotos. Se crea con rol
/// Operador, o se le da ese rol a la existente salvo que sea Administrador o Supervisor.
/// </summary>
public static class CuentasInspector
{
    /// <param name="soloCuentaLibre">
    /// Para la marca automática: no toca una cuenta de ese correo que ya pertenece a otra persona.
    /// </param>
    public static async Task<string> AsegurarAsync(AppDbContext db, Personal personal, bool soloCuentaLibre, CancellationToken ct)
    {
        var operador = await db.Roles.FirstOrDefaultAsync(r => r.Name == "Operador", ct);
        var usuario = await db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role)
            .FirstOrDefaultAsync(u => u.Email == personal.CorreoEmpresa, ct);
        string accion;

        if (usuario is null)
        {
            usuario = new User
            {
                Name = personal.Name ?? string.Empty, Email = personal.CorreoEmpresa!, Activo = true,
                PersonalId = personal.Id, Password = ClaveAleatoria(),
                // Correo de otro dominio: nadie conoce esta clave; queda pendiente hasta que se le envíe una temporal.
                DebeCambiarClave = !CuentasUsuario.EsCorporativo(personal.CorreoEmpresa),
            };
            if (operador is not null) usuario.UserRoles.Add(new UserRole { RoleId = operador.Id });
            db.Users.Add(usuario);
            accion = "usuario_creado";
        }
        else if (soloCuentaLibre && usuario.PersonalId is { } otro && otro != personal.Id)
        {
            accion = "correo_de_otra_persona";
        }
        else
        {
            var roles = usuario.UserRoles.Select(r => r.Role?.Name).ToList();
            if (roles.Contains("Administrador") || roles.Contains("Supervisor")) accion = "sin_cambios_por_rol_superior";
            else if (roles.Contains("Personal") && operador is not null)
            {
                usuario.UserRoles.Clear();
                usuario.UserRoles.Add(new UserRole { RoleId = operador.Id });
                accion = "rol_actualizado_a_operador";
            }
            else if (usuario.UserRoles.Count == 0 && operador is not null)
            {
                usuario.UserRoles.Add(new UserRole { RoleId = operador.Id });
                accion = "rol_asignado_operador";
            }
            else accion = "sin_cambios";

            usuario.PersonalId ??= personal.Id;
        }
        await db.SaveChangesAsync(ct);
        return accion;
    }

    /// <summary>Contraseña que nadie conoce: se entra con Microsoft o se restablece.</summary>
    public static string ClaveAleatoria() =>
        BCrypt.Net.BCrypt.HashPassword(Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)), 12);
}
