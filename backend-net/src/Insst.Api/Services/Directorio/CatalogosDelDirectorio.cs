using Insst.Api.Data;
using Insst.Api.Dtos;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Services.Directorio;

/// <summary>Resultado de buscar (o crear) un dato del catálogo a partir del directorio.</summary>
/// <param name="estado">
/// existe | inactivo (existe, desactivado) | falta | creado | reactivado | sin_permiso |
/// sin_empresa (área sin empresa elegida: las áreas son de una empresa)
/// </param>
public record DatoDeCatalogo(string nombre, string estado, long? id, object? item);

public record CatalogosResueltos(DatoDeCatalogo? sede, DatoDeCatalogo? cargo, DatoDeCatalogo? area);

/// <summary>
/// Sede, cargo (puesto) y área del directorio frente a los catálogos de la app, comparando nombres sin
/// tildes ni mayúsculas, así no se duplican aunque el dispositivo tenga catálogos viejos. Con crear,
/// crea lo que falta y reactiva lo desactivado (si <c>puedeCrear</c> lo permite para ese catálogo).
/// </summary>
public class CatalogosDelDirectorio(AppDbContext db)
{
    public async Task<CatalogosResueltos> ResolverAsync(long? empresaId, string? sede, string? puesto, string? area,
        bool crear, Func<string, bool> puedeCrear, CancellationToken ct)
    {
        sede = Limpio(sede);
        puesto = Limpio(puesto);
        area = Limpio(area);

        // Lo creado o reactivado recibe su id y sus datos después de guardar.
        var pendientes = new List<(Func<DatoDeCatalogo> Final, Action<DatoDeCatalogo> Asignar)>();
        DatoDeCatalogo? datoSede = null, datoCargo = null, datoArea = null;

        DatoDeCatalogo Resolver<T>(T? existente, bool activo, string nombre, string permiso, Func<T> nueva,
            Action<T> activar, Func<T, string> nombreDe, Func<T, object> item, Action<DatoDeCatalogo> asignar) where T : EntidadBase
        {
            if (existente is not null && activo) return new(nombreDe(existente), "existe", existente.Id, item(existente));
            if (!puedeCrear(permiso)) return new(existente is null ? nombre : nombreDe(existente), "sin_permiso", existente?.Id, null);
            if (!crear) return existente is null ? new(nombre, "falta", null, null) : new(nombreDe(existente), "inactivo", existente.Id, null);

            var entidad = existente ?? nueva();
            if (existente is null) db.Add(entidad);
            else activar(entidad);
            var estado = existente is null ? "creado" : "reactivado";
            pendientes.Add((() => new(nombreDe(entidad), estado, entidad.Id, item(entidad)), asignar));
            return new(nombreDe(entidad), estado, null, null);
        }

        if (sede is not null)
        {
            var f = (await db.Fundos.ToListAsync(ct)).Where(x => Igual(x.Nombre, sede))
                .OrderByDescending(x => x.Activo).FirstOrDefault();
            datoSede = Resolver(f, f?.Activo == true, sede, "fundos.create", () => new Fundo { Nombre = sede },
                x => x.Activo = true, x => x.Nombre, x => Catalogo.Fundo(x), d => datoSede = d);
        }

        if (puesto is not null)
        {
            var c = (await db.Cargos.ToListAsync(ct)).Where(x => Igual(x.Name, puesto))
                .OrderByDescending(x => x.Estado).FirstOrDefault();
            datoCargo = Resolver(c, c?.Estado == 1, puesto, "cargos.create",
                () => new Cargo { Name = puesto, EmpresaId = empresaId, Estado = 1 },
                x => x.Estado = 1, x => x.Name ?? puesto, x => Catalogo.Cargo(x), d => datoCargo = d);
        }

        if (area is not null)
        {
            if (empresaId is not { } idEmpresa) datoArea = new(area, "sin_empresa", null, null);
            else
            {
                var a = (await db.Areas.Where(x => x.EmpresaId == idEmpresa).ToListAsync(ct))
                    .Where(x => Igual(x.Name, area)).OrderByDescending(x => x.Activo).FirstOrDefault();
                var empresa = await db.Empresas.Where(x => x.Id == idEmpresa).Select(x => new IdNombre(x.Id, x.Name)).FirstAsync(ct);
                datoArea = Resolver(a, a?.Activo == true, area, "areas.create",
                    () => new Area { Name = area, EmpresaId = idEmpresa },
                    x => x.Activo = true, x => x.Name, x => Catalogo.Area(x, empresa), d => datoArea = d);
            }
        }

        if (pendientes.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            foreach (var (final, asignar) in pendientes) asignar(final());
        }
        return new CatalogosResueltos(datoSede, datoCargo, datoArea);
    }

    public static string? Limpio(string? texto) =>
        string.IsNullOrWhiteSpace(texto) ? null : string.Join(' ', texto.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static bool Igual(string? a, string b) =>
        a is not null && TextoBusqueda.Normalizar(a) == TextoBusqueda.Normalizar(b);
}
