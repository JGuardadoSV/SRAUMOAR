using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json.Linq;
using OfficeOpenXml;
using OfficeOpenXml.Style;
using SRAUMOAR.Modelos;
using SRAUMOAR.Servicios.FacturacionElectronica;

namespace SRAUMOAR.Pages.facturas;

[Authorize(Roles = "Administrador,Administracion,Contabilidad")]
public class ReportesIvaModel(Contexto contexto) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Mes { get; set; }

    public DateTime Inicio { get; private set; }
    public DateTime Fin { get; private set; }
    public IReadOnlyList<DtePendiente> SinSello { get; private set; } = [];
    public IReadOnlyList<DtePendiente> DocumentosCsv { get; private set; } = [];
    public string? ReporteCsv { get; private set; }
    [BindProperty]
    public Dictionary<int, string> Clasificaciones { get; set; } = [];

    public Task<IActionResult> OnPostAsync(string csv, CancellationToken cancellationToken) =>
        OnGetAsync(null, csv, cancellationToken);

    public async Task<IActionResult> OnGetAsync(string? libro, string? csv, CancellationToken cancellationToken)
    {
        var hoy = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(-6));
        Mes ??= hoy.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        if (!DateTime.TryParseExact(Mes + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var inicio) || inicio.Year is < 2000 or > 9998)
        {
            return BadRequest("Seleccione un mes válido.");
        }

        Inicio = inicio;
        var siguienteMes = Inicio.AddMonths(1);
        Fin = siguienteMes.AddDays(-1);

        if (csv == "invalidados")
        {
            var inicioUtc = inicio.AddHours(6);
            var finUtc = siguienteMes.AddHours(6);
            var invalidados = await contexto.Facturas.AsNoTracking()
                .Where(f => f.FechaAnulacion >= inicioUtc && f.FechaAnulacion < finUtc &&
                            f.Anulada && f.SelloAnulacion != null && f.SelloAnulacion != "")
                .OrderBy(f => f.FechaAnulacion).ThenBy(f => f.FacturaId)
                .ToListAsync(cancellationToken);
            var filas = new List<string>();
            foreach (var dte in invalidados.Where(f => DteReporteReglas.Ambiente(f) == "01"))
            {
                var tipo = DteReporteReglas.Tipo(dte);
                if (tipo is not ("01" or "03" or "05" or "14")) continue;
                var sello = dte.SelloRecepcion?.Trim();
                if (sello?.Length != 40 || !sello.All(char.IsAsciiLetterOrDigit) ||
                    !Guid.TryParseExact(dte.CodigoGeneracion, "D", out _) ||
                    dte.NumeroControl.Length != 31 ||
                    !dte.NumeroControl.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
                    return BadRequest($"Revise los identificadores de {dte.CodigoGeneracion} antes de generar el CSV.");
                filas.Add(string.Join(';', dte.NumeroControl, "4", "0", "0", tipo, "D", sello, "0", "0", dte.CodigoGeneracion));
            }
            if (filas.Count == 0) return BadRequest("No hay DTE invalidados aplicables en el período.");
            return File(CsvFiscalMensual.Codificar(filas), "text/csv; charset=utf-8", $"invalidados-{Mes}.csv");
        }

        var candidatos = await contexto.Facturas.AsNoTracking()
            .Where(f => f.Fecha >= inicio && f.Fecha < siguienteMes &&
                        (f.AmbienteFiscal == "01" || f.AmbienteFiscal == null || f.AmbienteFiscal == ""))
            .OrderBy(f => f.Fecha).ThenBy(f => f.FacturaId)
            .ToListAsync(cancellationToken);

        SinSello = candidatos
            .Where(f => DteReporteReglas.Ambiente(f) == "01" &&
                        DteReporteReglas.Tipo(f) != null &&
                        string.IsNullOrWhiteSpace(f.SelloRecepcion))
            .Select(f => new DtePendiente(f.Fecha, DteReporteReglas.Tipo(f)!, f.CodigoGeneracion))
            .ToList();

        if (csv is not null)
        {
            if (csv is not ("ventas-contribuyentes" or "ventas-consumidor" or "sujetos-excluidos" or "f960"))
                return BadRequest();
            var tipos = CsvFiscalMensual.TipoDte(csv).Split('/');
            var documentos = candidatos.Where(f => DteReporteReglas.Ambiente(f) == "01" &&
                DteEstadoFiscal.EsAceptado(f) && tipos.Contains(DteReporteReglas.Tipo(f))).ToList();
            ReporteCsv = csv;
            var idsPorDia = documentos.GroupBy(f => f.Fecha.Date)
                .ToDictionary(grupo => grupo.Key, grupo => grupo.First().FacturaId);
            DocumentosCsv = documentos.Where(f => csv != "ventas-consumidor" ||
                    f.FacturaId == idsPorDia[f.Fecha.Date])
                .Select(f => new DtePendiente(f.Fecha, DteReporteReglas.Tipo(f)!,
                f.CodigoGeneracion, f.FacturaId)).ToArray();
            if (!HttpMethods.IsPost(Request.Method) || documentos.Count == 0) return Page();

            var filas = new List<string>();
            foreach (var documento in documentos)
            {
                var idClasificacion = csv == "ventas-consumidor" ? idsPorDia[documento.Fecha.Date] : documento.FacturaId;
                var codigos = Clasificaciones.GetValueOrDefault(idClasificacion, "")
                    .Split(',', StringSplitOptions.TrimEntries);
                try { filas.Add(CsvFiscalMensual.Fila(documento, csv, codigos, inicio)); }
                catch (InvalidOperationException ex) { ModelState.AddModelError(string.Empty, ex.Message); }
                catch (Exception ex) when (ex is Newtonsoft.Json.JsonException or FormatException or OverflowException)
                {
                    ModelState.AddModelError(string.Empty, $"Revise el JSON del DTE {documento.CodigoGeneracion}.");
                }
            }
            if (!ModelState.IsValid) return Page();
            try
            {
                var salida = csv == "ventas-consumidor" ? CsvFiscalMensual.AgruparConsumidor(filas) : filas;
                return File(CsvFiscalMensual.Codificar(salida), "text/csv; charset=utf-8", $"{csv}-{Mes}.csv");
            }
            catch (InvalidOperationException ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                return Page();
            }
        }

        if (libro is null) return Page();
        if (libro is not ("consumidor" or "contribuyentes")) return BadRequest();

        var consumidor = libro == "consumidor";
        var ventas = candidatos.Where(f => DteReporteReglas.Ambiente(f) == "01" &&
            DteEstadoFiscal.EsAceptado(f) &&
            (consumidor ? DteReporteReglas.Tipo(f) == "01" : DteReporteReglas.Tipo(f) is "03" or "05"))
            .OrderBy(f => f.Fecha).ThenBy(f => f.NumeroControl).ToArray();
        if (ventas.Length == 0) return BadRequest("El período no contiene DTE aceptados para este libro.");

        ExcelPackage.License.SetNonCommercialOrganization("Universidad");
        using var excel = new ExcelPackage();
        var hoja = excel.Workbook.Worksheets.Add(consumidor
            ? "LIBRO DE VENTAS A CONSUMIDOR" : "LIBRO DE VENTAS A CONTRIBUYENTE");
        hoja.View.ShowGridLines = false;
        var ultima = consumidor ? 16 : 17;
        void Etiqueta(string rango, string valor)
        {
            var celdas = hoja.Cells[rango];
            if (celdas.Rows > 1 || celdas.Columns > 1) celdas.Merge = true;
            hoja.Cells[celdas.Start.Row, celdas.Start.Column].Value = valor;
            celdas.Style.Font.Bold = true;
        }
        Etiqueta("B1:C1", "Nombre del Contribuyente:");
        Etiqueta("B2:C2", "NIT:");
        Etiqueta("B3:C3", "Periodo y Año:");
        Etiqueta("D3", inicio.ToString("MM/yyyy", CultureInfo.InvariantCulture));
        Etiqueta("J1:L1", "Facturación Electrónica");
        Etiqueta("J2:L2", "Reporte Generado el:");
        hoja.Cells["M2"].Value = hoy.Date;
        hoja.Cells["M2"].Style.Numberformat.Format = "yyyy-mm-dd";
        Etiqueta("B4:P4", consumidor ? hoja.Name : hoja.Name + "S");
        hoja.Cells["B4:P4"].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;

        var verticales = consumidor
            ? new[] { ("B", "No."), ("C", "Fecha"), ("O", "Total Ventas"), ("P", "Retención") }
            : new[] { ("B", "No."), ("C", "Fecha de Emisión"), ("D", "No. de Doc."), ("E", "Nombre del Cliente"),
                ("F", "NRC"), ("M", "FOVIAL"), ("N", "COTRANS"), ("O", "Total"), ("P", "IVA Percibido"), ("Q", "IVA Retenido") };
        foreach (var (columna, nombre) in verticales) Etiqueta(columna + "6:" + columna + "7", nombre);
        if (consumidor)
        {
            Etiqueta("D6:E6", "Código de Generación");
            Etiqueta("F6:G6", "Número de Correlativo");
            Etiqueta("H6:L6", "Ventas Propias");
            Etiqueta("M6:N6", "Venta a Cuenta de Terceros");
        }
        else
        {
            Etiqueta("G6:J6", "Operaciones de Venta Propias");
            Etiqueta("K6:L6", "Venta a Cuenta de Terceros");
        }
        var etiquetas = consumidor
            ? new[] { "Inicial", "Final", "Del", "Al", "Venta no Sujeta", "Exportaciones", "Exentas", "Gravadas", "Débito Fiscal", "Valor de Venta", "Débito Fiscal" }
            : new[] { "Exentas", "Ventas no Sujetas", "Gravadas", "Débito Fiscal", "Valor Ventas", "Débito Fiscal" };
        for (var i = 0; i < etiquetas.Length; i++)
            hoja.Cells[7, i + (consumidor ? 4 : 7)].Value = etiquetas[i];

        string? nit = null;
        for (var i = 0; i < ventas.Length; i++)
        {
            var venta = ventas[i];
            JObject dte;
            try { dte = JObject.Parse(venta.JsonDte ?? "{}"); }
            catch (Newtonsoft.Json.JsonException) { return BadRequest($"JSON inválido para {venta.CodigoGeneracion}."); }
            if (dte["ventaTercero"] is JObject ||
                !DateTime.TryParseExact((string?)dte["identificacion"]?["fecEmi"], "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha) || fecha < Inicio || fecha > Fin ||
                dte["resumen"] is not JObject resumen || dte["emisor"] is not JObject emisor)
                return BadRequest($"Revise los datos fiscales de {venta.CodigoGeneracion} antes de generar el libro.");
            var nitActual = (string?)emisor["nit"];
            if (string.IsNullOrWhiteSpace(nitActual) || nit != null && nit != nitActual)
                return BadRequest("Revise el NIT emisor de los DTE del período.");
            nit = nitActual;
            if (i == 0)
            {
                Etiqueta("D1", (string?)emisor["nombre"] ?? "");
                Etiqueta("D2", nit);
            }
            var signo = DteReporteReglas.Tipo(venta) == "05" ? -1 : 1;
            decimal Importe(string campo) => signo * (resumen.Value<decimal?>(campo) ?? 0m);
            decimal Tributo(string codigo) => signo * (resumen["tributos"] as JArray ?? new JArray())
                .OfType<JObject>().Where(t => t.Value<string>("codigo") == codigo).Sum(t => t.Value<decimal>("valor"));
            var receptor = dte["receptor"] as JObject;
            object[] fila = consumidor
                ? [i + 1, fecha, venta.CodigoGeneracion, venta.CodigoGeneracion, venta.NumeroControl, venta.NumeroControl,
                    Importe("totalNoSuj"), 0m, Importe("totalExenta"), Importe("totalGravada"), Importe("totalIva"),
                    0m, 0m, Importe("totalPagar"), signo * venta.IvaRetenido]
                : [i + 1, fecha, venta.CodigoGeneracion, receptor?.Value<string>("nombre") ?? "", receptor?.Value<string>("nrc") ?? "",
                    Importe("totalExenta"), Importe("totalNoSuj"), Importe("totalGravada"), Tributo("20"), 0m, 0m,
                    Tributo("D1"), Tributo("C8"), signo * (resumen.Value<decimal?>("totalPagar") ?? resumen.Value<decimal>("montoTotalOperacion")),
                    signo * (resumen.Value<decimal?>("ivaPerci") ?? resumen.Value<decimal?>("ivaPerci1") ?? 0m),
                    signo * venta.IvaRetenido];
            for (var columna = 0; columna < fila.Length; columna++)
                hoja.Cells[i + 8, columna + 2].Value = fila[columna];
        }

        var anchos = consumidor
            ? new[] { 12.5, 13.0234375, 42.00390625, 39.1953125, 35.12890625, 35.12890625, 17.71875, 16.2421875, 12.5, 12.5, 15.28125, 16.8046875, 15.28125, 12.5, 12.5 }
            : new[] { 12.5, 13.0234375, 42.00390625, 58.1640625, 12.5, 12.5, 19.41796875, 12.5, 15.28125, 15.16796875, 15.28125, 13.9375, 12.5, 12.5, 12.5, 12.5 };
        for (var i = 0; i < anchos.Length; i++) hoja.Column(i + 2).Width = anchos[i];
        var ultimaFila = ventas.Length + 7;
        hoja.DefaultRowHeight = 15;
        hoja.Cells["B1:C3"].Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
        hoja.Cells["J1:L2"].Style.HorizontalAlignment = ExcelHorizontalAlignment.Right;
        hoja.Cells[1, 2, ultimaFila, ultima].Style.Font.Name = "Calibri";
        hoja.Cells[1, 2, ultimaFila, ultima].Style.Font.Size = 10;
        hoja.Cells["M2"].Style.Font.Size = 11;
        hoja.Cells[6, 2, 7, ultima].Style.Font.Bold = true;
        hoja.Cells[6, 2, 7, ultima].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
        hoja.Cells[6, 2, 7, ultima].Style.VerticalAlignment = ExcelVerticalAlignment.Distributed;
        hoja.Cells[8, 2, ultimaFila, 3].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
        hoja.Cells[8, 3, ultimaFila, 3].Style.Numberformat.Format = "yyyy-mm-dd";
        hoja.Cells[8, consumidor ? 8 : 7, ultimaFila, ultima].Style.Numberformat.Format = "#,##0.00";
        if (!consumidor)
        {
            hoja.Cells[8, 7, ultimaFila, 7].Style.Numberformat.Format = "General";
            hoja.Cells[8, 7, ultimaFila, 7].Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;
            hoja.Cells[8, 17, ultimaFila, 17].Style.Numberformat.Format = "General";
            hoja.Cells[8, 17, ultimaFila, 17].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
        }
        for (var fila = 6; fila <= ultimaFila; fila++)
        for (var columna = 2; columna <= ultima; columna++)
            hoja.Cells[fila, columna].Style.Border.BorderAround(ExcelBorderStyle.Thin);

        return File(excel.GetAsByteArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            $"libro-{libro}-{Mes}.xlsx");
    }

    public record DtePendiente(DateTime Fecha, string Tipo, string CodigoGeneracion, int Id = 0);
}
