using System.Globalization;
using ClosedXML.Excel;
using Insst.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Insst.Api.Services;

/// <summary>
/// Formato de inspección en Excel (Recursos/inspecciones_internas.xlsx) lleno con los datos de una
/// inspección. Reproduce downloadTemplate de Laravel celda por celda.
///
/// Diferencias intencionales:
/// - Todo texto se guarda como texto. En Laravel, un valor que empezaba con "=" se guardaba como
///   fórmula y Excel lo ejecutaba al abrir el archivo (inyección de fórmulas).
/// - Un inspector sin cargo también aparece (Laravel lo omitía por unir con cargos).
/// - El domicilio y la actividad económica van en sus celdas visibles (F12 e I12).
/// - El RUC se guarda como texto, no como número.
/// </summary>
public class PlantillaExcel(AppDbContext db, FotoStorage fotos, ILogger<PlantillaExcel> log)
{
    // Filas de la plantilla original.
    private const int FilaPrimerHallazgo = 24;
    private const int FilaPrimeraFirma = 37;
    private const double AltoFotoHallazgo = 195;
    private const double AltoFirma = 70;

    private static readonly CultureInfo Cultura = CultureInfo.InvariantCulture;

    private sealed record Persona(string? Name, string? Nombres, string? ApellidoPaterno, string? ApellidoMaterno, string? Cargo);

    public async Task<(byte[] Contenido, string Nombre)?> GenerarAsync(long inspeccionId, CancellationToken ct)
    {
        var i = await db.Inspecciones.AsNoTracking().Where(x => x.Id == inspeccionId)
            .Select(x => new
            {
                x.Id, x.NumeroRegistro, x.RazonSocial, x.Ruc, x.Domicilio, x.ActividadEconomica,
                x.FechaHoraInspeccion, x.TipoInspeccion, x.TipoInspeccionOtro, x.Objetivo, x.DescripcionCausa,
                x.ConclusionesRecomendaciones,
                Empresa = x.Empresa == null ? null : new { x.Empresa.RazonSocial, x.Empresa.Ruc, x.Empresa.Domicilio, x.Empresa.ActividadEconomica },
                Area = x.Area == null ? null : x.Area.Name,
                Areas = x.Areas.Where(a => a.Area != null).OrderBy(a => a.Id).Select(a => a.Area!.Name).ToList(),
                Inspectores = x.Inspectores.Where(a => a.Personal != null).OrderBy(a => a.Id)
                    .Select(a => new
                    {
                        Persona = new Persona(a.Personal!.Name, a.Personal.Nombres, a.Personal.ApellidoPaterno,
                            a.Personal.ApellidoMaterno, a.Personal.Cargo == null ? null : a.Personal.Cargo.Name),
                        a.FechaFirma, a.FirmaDigital,
                    }).ToList(),
                Registro = x.ResponsableRegistro == null ? null : new
                {
                    Persona = x.ResponsableRegistro.Personal == null ? null : new Persona(x.ResponsableRegistro.Personal.Name,
                        x.ResponsableRegistro.Personal.Nombres, x.ResponsableRegistro.Personal.ApellidoPaterno,
                        x.ResponsableRegistro.Personal.ApellidoMaterno,
                        x.ResponsableRegistro.Personal.Cargo == null ? null : x.ResponsableRegistro.Personal.Cargo.Name),
                    x.ResponsableRegistro.FechaFirma, x.ResponsableRegistro.FirmaDigital,
                },
                Resultados = x.Resultados.OrderBy(r => r.Id).Select(r => new
                {
                    r.Descripcion, r.NivelRiesgo, r.AccionTomar, r.Estado, r.FechaCierre,
                    r.RegistroFotograficoInicial, r.RegistroFotograficoFinal,
                    Responsable = r.Responsable == null ? null : r.Responsable.Name,
                    Cargo = r.Responsable == null || r.Responsable.Cargo == null ? null : r.Responsable.Cargo.Name,
                }).ToList(),
            })
            .AsSplitQuery()
            .FirstOrDefaultAsync(ct);
        if (i is null) return null;

        using var plantilla = typeof(PlantillaExcel).Assembly.GetManifestResourceStream("inspecciones_internas.xlsx")
            ?? throw new InvalidOperationException("Falta el recurso inspecciones_internas.xlsx");
        using var libro = new XLWorkbook(plantilla);
        var hoja = libro.Worksheets.FirstOrDefault(w => w.TabActive) ?? libro.Worksheet(1);
        var imagenes = new List<(string Celda, string? Valor, double Alto, int Desplazamiento)>();

        // 1) N° de registro y datos del empleador.
        Texto(hoja, "B8", i.NumeroRegistro);
        Texto(hoja, "A12", i.RazonSocial ?? i.Empresa?.RazonSocial);
        Texto(hoja, "D12", i.Ruc ?? i.Empresa?.Ruc);
        // Laravel escribía en E12 y H12, ocultas dentro de las celdas combinadas D12:E12 y F12:H12,
        // y el Excel mostraba el domicilio y la actividad de ejemplo de la plantilla.
        Texto(hoja, "F12", i.Domicilio ?? i.Empresa?.Domicilio);
        Texto(hoja, "I12", i.ActividadEconomica ?? i.Empresa?.ActividadEconomica);

        // 2) Datos de la inspección.
        var areas = string.Join(", ", i.Areas);
        Texto(hoja, "A14", areas.Length == 0 ? i.Area : areas);
        if (i.FechaHoraInspeccion is { } fecha)
        {
            Texto(hoja, "D14", fecha.ToString("dd/MM/yyyy", Cultura));
            Texto(hoja, "A17", fecha.ToString("hh:mm tt", Cultura));
        }
        Texto(hoja, "G14", string.Join(", ", i.Resultados.Select(r => r.Responsable ?? string.Empty)
            .Where(n => n.Length > 0).Distinct()));
        Texto(hoja, "J14", string.Join(", ", i.Inspectores
            .Select(x => $"{x.Persona.ApellidoPaterno} {x.Persona.ApellidoMaterno} {x.Persona.Nombres}".Trim())
            .Where(n => n.Length > 0)));
        switch (i.TipoInspeccion)
        {
            case "Otro": Texto(hoja, "I17", i.TipoInspeccionOtro); break;
            case "Planeada": Texto(hoja, "D17", "X"); break;
            case "No Planeada": Texto(hoja, "F17", "X"); break;
        }
        Texto(hoja, "A19", i.Objetivo);

        // 3) Hallazgos: una fila por hallazgo desde la 24; luego se quitan las filas vacías
        //    de la plantilla (23 a 27). Todo lo de abajo se mueve "desplazamiento" filas.
        var n = i.Resultados.Count;
        var desplazamiento = 0;
        if (n > 0)
        {
            for (var k = 0; k < n; k++)
                hoja.Row(FilaPrimerHallazgo + k).InsertRowsAbove(1);
            for (var k = 3; k >= 0; k--)
                hoja.Row(FilaPrimerHallazgo + n + k).Delete();
            hoja.Row(23).Delete();
            desplazamiento = n - 5;

            for (var k = 0; k < n; k++)
            {
                var r = i.Resultados[k];
                var fila = 23 + k;
                hoja.Row(fila).Height = 150; // en puntos, como setRowHeight de PhpSpreadsheet
                Texto(hoja, $"A{fila}", r.Descripcion);
                hoja.Range($"A{fila}:B{fila}").Merge();
                hoja.Range($"C{fila}:D{fila}").Merge();
                Texto(hoja, $"E{fila}", r.NivelRiesgo);
                Texto(hoja, $"F{fila}", r.AccionTomar);
                Texto(hoja, $"G{fila}", r.Responsable);
                Texto(hoja, $"H{fila}", r.Cargo);
                Texto(hoja, $"I{fila}", r.Estado);
                Texto(hoja, $"J{fila}", r.FechaCierre?.ToString("dd/MM/yyyy", Cultura));
                imagenes.Add(($"C{fila}", r.RegistroFotograficoInicial, AltoFotoHallazgo, 1));
                imagenes.Add(($"K{fila}", r.RegistroFotograficoFinal, AltoFotoHallazgo, 1));
            }
        }

        Texto(hoja, $"A{29 + desplazamiento}", i.DescripcionCausa);
        Texto(hoja, $"A{32 + desplazamiento}", i.ConclusionesRecomendaciones);

        // 4) Firmas: una fila por inspector (la plantilla trae una); si no hay inspectores,
        //    el responsable del registro.
        var primeraFirma = FilaPrimeraFirma + desplazamiento;
        if (i.Inspectores.Count > 0)
        {
            for (var k = 0; k < i.Inspectores.Count; k++)
            {
                var x = i.Inspectores[k];
                var fila = primeraFirma + k;
                if (k >= 1) hoja.Row(fila).InsertRowsAbove(1);
                var nombre = $"{x.Persona.ApellidoPaterno} {x.Persona.ApellidoMaterno}, {x.Persona.Nombres}".Trim();
                Texto(hoja, $"A{fila}", $"Nombre: {nombre}");
                Texto(hoja, $"E{fila}", $"Cargo: {x.Persona.Cargo}");
                Texto(hoja, $"H{fila}", $"Fecha: {x.FechaFirma?.ToString("dd/MM/yyyy", Cultura)}");
                Texto(hoja, $"J{fila}", "Firma: ");
                hoja.Row(fila).Height = 51;
                imagenes.Add(($"K{fila}", x.FirmaDigital, AltoFirma, 0));
            }
            hoja.PageSetup.PrintAreas.Clear();
            hoja.PageSetup.PrintAreas.Add($"A1:K{primeraFirma + i.Inspectores.Count - 1}");
        }
        else if (i.Registro is { } reg)
        {
            Texto(hoja, $"A{primeraFirma}", $"Nombre: {reg.Persona?.Name}");
            Texto(hoja, $"D{primeraFirma}", $"Cargo: {reg.Persona?.Cargo}");
            Texto(hoja, $"H{primeraFirma}", $"Fecha: {reg.FechaFirma?.ToString("dd/MM/yyyy", Cultura)}");
            Texto(hoja, $"J{primeraFirma}", "Firma: ");
            imagenes.Add(($"K{primeraFirma}", reg.FirmaDigital, AltoFirma, 0));
        }

        // 5) Imágenes al final, ya en su fila definitiva.
        foreach (var (celda, valor, alto, margen) in imagenes)
        {
            var bytes = await fotos.LeerImagenAsync(valor, ct);
            if (bytes is null)
            {
                if (!string.IsNullOrWhiteSpace(valor)) log.LogWarning("Plantilla {Id}: imagen no disponible para {Celda}", i.Id, celda);
                continue;
            }
            try
            {
                using var imagen = new MemoryStream(bytes);
                var foto = hoja.AddPicture(imagen).MoveTo(hoja.Cell(celda), margen, margen);
                if (foto.OriginalHeight > 0) foto.Scale(alto / foto.OriginalHeight);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or NotSupportedException)
            {
                // Por ejemplo WebP, que Excel no admite.
                log.LogWarning("Plantilla {Id}: no se pudo insertar la imagen de {Celda}: {Error}", i.Id, celda, e.Message);
            }
        }

        using var salida = new MemoryStream();
        libro.SaveAs(salida);
        var numero = string.IsNullOrEmpty(i.NumeroRegistro) ? i.Id.ToString(Cultura) : i.NumeroRegistro;
        var limpio = string.Concat(numero.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is '"' ? '_' : c));
        return (salida.ToArray(), $"inspeccion_{limpio}.xlsx");
    }

    /// <summary>Siempre como texto: un "=..." recibido de un dispositivo nunca se vuelve fórmula.</summary>
    private static void Texto(IXLWorksheet hoja, string celda, string? valor) =>
        hoja.Cell(celda).SetValue(valor ?? string.Empty);
}
