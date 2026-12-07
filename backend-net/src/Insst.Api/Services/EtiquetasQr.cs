using ClosedXML.Excel;
using Insst.Api.Dtos;
using Insst.Api.Models;
using QRCoder;

namespace Insst.Api.Services;

/// <summary>
/// QR de los botiquines. Cada QR lleva la dirección pública del botiquín
/// (&lt;FrontendUrl&gt;/botiquin/&lt;código&gt;), que abre el formulario de uso sin iniciar sesión.
/// </summary>
public static class EtiquetasQr
{
    public static string Url(string frontendUrl, string codigo) =>
        $"{frontendUrl.TrimEnd('/')}/botiquin/{Uri.EscapeDataString(codigo)}";

    /// <summary>PNG del QR, con nivel de corrección Q (sigue leyéndose con el adhesivo algo gastado).</summary>
    public static byte[] Png(string contenido, int pixelesPorModulo = 20)
    {
        using var generador = new QRCodeGenerator();
        using var datos = generador.CreateQrCode(contenido, QRCodeGenerator.ECCLevel.Q);
        return new PngByteQRCode(datos).GetGraphic(pixelesPorModulo);
    }

    /// <summary>
    /// Hoja Excel lista para imprimir en A4: 3 etiquetas por fila, cada una con el QR, el código en
    /// grande y la sede/ubicación o la placa. Se recortan por las líneas grises.
    /// </summary>
    public static byte[] HojaImprimible(IReadOnlyList<Botiquin> botiquines, string frontendUrl)
    {
        const int Columnas = 3;
        const int FilasPorEtiqueta = 4; // QR, código, descripción, separación
        using var libro = new XLWorkbook();
        var hoja = libro.AddWorksheet("QR botiquines");
        hoja.ShowGridLines = false;
        for (var c = 1; c <= Columnas; c++) hoja.Column(c).Width = 30;

        for (var i = 0; i < botiquines.Count; i++)
        {
            var b = botiquines[i];
            var fila = i / Columnas * FilasPorEtiqueta + 1;
            var col = i % Columnas + 1;

            hoja.Row(fila).Height = 165;
            hoja.Row(fila + 1).Height = 26;
            hoja.Row(fila + 2).Height = 30;
            hoja.Row(fila + 3).Height = 12;

            var celdaQr = hoja.Cell(fila, col);
            using (var flujo = new MemoryStream(Png(Url(frontendUrl, b.Codigo), 10)))
            {
                var foto = hoja.AddPicture(flujo);
                const double Lado = 200; // px
                var anchoCelda = 30 * 7 + 5; // aprox. px de una columna de ancho 30
                foto.MoveTo(celdaQr, (int)Math.Max(0, (anchoCelda - Lado) / 2), 10).WithSize((int)Lado, (int)Lado);
            }

            var codigo = hoja.Cell(fila + 1, col);
            codigo.Value = b.Codigo;
            codigo.Style.Font.SetBold().Font.SetFontSize(16);

            var desc = hoja.Cell(fila + 2, col);
            var tipo = b.Tipo == ValoresBotiquin.Portatil ? "Botiquín portátil" : "Botiquín fijo";
            desc.Value = $"{tipo}\n{BotiquinMapa.Descripcion(b)}";
            desc.Style.Font.SetFontSize(9).Alignment.SetWrapText();

            var etiqueta = hoja.Range(fila, col, fila + 2, col);
            etiqueta.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center)
                .Alignment.SetVertical(XLAlignmentVerticalValues.Center);
            etiqueta.Style.Border.SetOutsideBorder(XLBorderStyleValues.Dashed)
                .Border.SetOutsideBorderColor(XLColor.FromHtml("#BBBBBB"));

            // Cada 3 filas de etiquetas, salto de página para que ninguna quede partida.
            if (col == Columnas && (i / Columnas + 1) % 3 == 0 && i < botiquines.Count - 1)
                hoja.PageSetup.AddHorizontalPageBreak(fila + FilasPorEtiqueta - 1);
        }

        hoja.PageSetup.PaperSize = XLPaperSize.A4Paper;
        hoja.PageSetup.PageOrientation = XLPageOrientation.Portrait;
        hoja.PageSetup.Margins.SetLeft(0.4).SetRight(0.4).SetTop(0.5).SetBottom(0.5);
        hoja.PageSetup.CenterHorizontally = true;
        hoja.PageSetup.FitToPages(1, 0);

        using var salida = new MemoryStream();
        libro.SaveAs(salida);
        return salida.ToArray();
    }
}
