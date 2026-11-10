using System.Security.Cryptography;
using System.Text;
using Insst.Api.Data;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Auth;

/// <summary>
/// Tokens de acceso con el mismo formato que Laravel Sanctum: el cliente recibe "id|texto"
/// y la base guarda solo el SHA-256 del texto. Así los tokens emitidos por Laravel siguen
/// valiendo con este backend, y viceversa.
/// </summary>
public class TokenService(AppDbContext db, IConfiguration config)
{
    public const string TipoUsuario = @"App\Models\User";
    private const string Caracteres = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    /// <summary>Vigencia en minutos desde la creación (como SANCTUM_EXPIRATION). Por defecto, 30 días.</summary>
    private int ExpiracionMinutos => config.GetValue("Auth:TokenExpirationMinutes", 43200);

    public async Task<string> CrearAsync(User user, CancellationToken ct)
    {
        var texto = RandomNumberGenerator.GetString(Caracteres, 48);
        var token = new PersonalAccessToken
        {
            TokenableType = TipoUsuario,
            TokenableId = user.Id,
            Name = "auth-token",
            Token = Hash(texto),
            Abilities = "[\"*\"]",
        };
        db.PersonalAccessTokens.Add(token);
        await db.SaveChangesAsync(ct);
        return $"{token.Id}|{texto}";
    }

    /// <summary>Devuelve el token vigente que corresponde al texto recibido, o null.</summary>
    public async Task<PersonalAccessToken?> BuscarVigenteAsync(string recibido, CancellationToken ct)
    {
        PersonalAccessToken? token;
        string texto;

        var separador = recibido.IndexOf('|');
        if (separador > 0)
        {
            if (!long.TryParse(recibido[..separador], out var id)) return null;
            texto = recibido[(separador + 1)..];
            token = await db.PersonalAccessTokens.FirstOrDefaultAsync(t => t.Id == id, ct);
        }
        else
        {
            texto = recibido;
            var hash = Hash(texto);
            token = await db.PersonalAccessTokens.FirstOrDefaultAsync(t => t.Token == hash, ct);
        }

        if (token is null || token.TokenableType != TipoUsuario) return null;

        // Comparación en tiempo constante, para no filtrar información por el tiempo de respuesta.
        var esperado = Encoding.ASCII.GetBytes(token.Token);
        var calculado = Encoding.ASCII.GetBytes(Hash(texto));
        if (!CryptographicOperations.FixedTimeEquals(esperado, calculado)) return null;

        var ahora = DateTime.UtcNow;
        if (token.CreatedAt is { } creado && creado.AddMinutes(ExpiracionMinutos) <= ahora) return null;
        if (token.ExpiresAt is { } expira && expira <= ahora) return null;

        return token;
    }

    public static string Hash(string texto) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(texto)));
}
