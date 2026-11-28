using System.Globalization;
using System.Text;
using Newtonsoft.Json.Linq;
using SRAUMOAR.Entidades.Colecturia;

namespace SRAUMOAR.Servicios.FacturacionElectronica;

public static class CsvFiscalMensual
{
    public static string TipoDte(string reporte) => reporte switch
    {
        "ventas-contribuyentes" => "03/05",
        "ventas-consumidor" => "01",
        "sujetos-excluidos" => "14",
        "f960" => "15",
        _ => throw new ArgumentException("Reporte desconocido.", nameof(reporte))
    };

    public static byte[] Codificar(IEnumerable<string> filas) =>
        new UTF8Encoding(false).GetBytes(string.Join("\r\n", filas) + "\r\n");

    public static IEnumerable<string> AgruparConsumidor(IEnumerable<string> filas)
    {
        var dias = filas.Select(fila => fila.Split(';')).GroupBy(c => c[0]);
        foreach (var dia in dias)
        {
            var registros = dia.ToArray();
            var columnas = (string[])registros[0].Clone();
            if (registros.Any(c => c[20] != columnas[20] || c[21] != columnas[21]))
                throw new InvalidOperationException($"El día {dia.Key} tiene distintas clasificaciones de renta. Revise los códigos del total diario del anexo 2.");

            columnas[8] = registros[^1][8];
            for (var i = 10; i <= 19; i++)
                columnas[i] = M(registros.Sum(c => decimal.Parse(c[i], CultureInfo.InvariantCulture)));
            yield return Unir(columnas);
        }
    }

    public static string Fila(Factura factura, string reporte, string[] codigos, DateTime inicio)
    {
        var tipo = DteReporteReglas.Tipo(factura);
        var dte = JObject.Parse(factura.JsonDte ?? "{}");
        var identificacion = dte["identificacion"] as JObject ?? throw Error("falta identificación");
        var resumen = dte["resumen"] as JObject ?? throw Error("falta resumen");
        var receptor = (tipo == "15" ? dte["donante"] ?? dte["receptor"] : dte["receptor"]) as JObject;
        var sello = factura.SelloRecepcion?.Trim();
        if (sello?.Length != 40 || !sello.All(char.IsAsciiLetterOrDigit) ||
            !Guid.TryParseExact(factura.CodigoGeneracion, "D", out _))
            throw Error("sello o código de generación inválido");
        if (!DateTime.TryParseExact(identificacion.Value<string>("fecEmi"), "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var fecha) ||
            fecha < inicio || fecha >= inicio.AddMonths(1))
            throw Error("fecha de emisión fuera del período");

        var dia = fecha.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var generacion = LimpiarId(factura.CodigoGeneracion);
        var control = LimpiarId(factura.NumeroControl);
        var documento = LimpiarId(receptor?.Value<string>("nit") ?? receptor?.Value<string>("numDocumento"));
        var tipoId = receptor?.Value<string>("tipoDocumento");
        var dui = tipoId == "13" ? documento : "";
        var nit = tipoId == "13" ? "" : documento;
        var nombre = receptor?.Value<string>("nombre")?.Trim() ?? "";
        var total = resumen.Value<decimal?>("montoTotalOperacion") ?? resumen.Value<decimal?>("totalPagar");
        decimal Valor(string campo) => resumen.Value<decimal?>(campo) ?? 0m;
        InvalidOperationException Error(string detalle) => new($"{factura.CodigoGeneracion}: {detalle}.");
        if (reporte == "f960")
        {
            var domicilio = receptor?.Value<int?>("codDomiciliado");
            if (codigos.Length != 1 || codigos[0].Length != 4 || !codigos[0].All(char.IsAsciiDigit))
                throw Error("ingrese la nacionalidad de cuatro dígitos del catálogo F-960");
            if (domicilio is not (1 or 2) || nombre.Length is 0 or > 100 ||
                (domicilio == 2 ? nit.Length is 0 or > 14 :
                    dui.Length == 9 ? !dui.All(char.IsAsciiDigit) :
                    nit.Length != 14 || !nit.All(char.IsAsciiDigit)))
                throw Error("revise domicilio, nombre e identificación del donante");
            var monto = M(resumen.Value<decimal?>("valorTotal") ?? throw Error("falta el valor donado"));
            if (monto.Length > 11) throw Error("el valor donado supera la longitud permitida");
            return Unir(domicilio == 1 ? "1" : "0", nit, nombre.ToUpperInvariant().Replace(",", "").Replace("\"", ""),
                codigos[0], "4", sello, generacion, monto, dui, inicio.ToString("MMyyyy", CultureInfo.InvariantCulture));
        }
        if (reporte == "sujetos-excluidos")
        {
            if (nombre.Length == 0 || documento.Length == 0 || tipoId is not ("36" or "13" or "02" or "03" or "37"))
                throw Error("falta la identificación del sujeto excluido");
            if (!CompraValida(codigos)) throw Error("revise los cuatro códigos de clasificación del anexo 5");
            var compra = resumen.Value<decimal?>("totalCompra") ?? throw Error("falta el total de la compra");
            return Unir([tipoId == "36" ? "1" : tipoId == "13" ? "2" : "3", documento,
                nombre, dia, sello, generacion, M(compra), "0.00", .. codigos, "5"]);
        }
        if (total is null) throw Error("falta el monto total");
        if (dte["ventaTercero"] is JObject) throw Error("requiere clasificación de la venta a cuenta de terceros");
        if (codigos.Length != 2 ||
            codigos[0] is not ("1" or "2" or "3" or "4" or "12" or "13") ||
            codigos[1] is not ("1" or "2" or "3" or "4" or "5" or "6" or "7" or "8" or "9" or "10" or "12" or "13"))
            throw Error("ingrese el tipo de operación y el tipo de ingreso del F-07");
        if (reporte == "ventas-consumidor")
            return Unir(dia, "4", "01", "N/A", "N/A", "N/A", "N/A", generacion, generacion, "",
                M(Valor("totalExenta")), "0.00", M(Valor("totalNoSuj")), M(Valor("totalGravada")),
                "0.00", "0.00", "0.00", "0.00", "0.00", M(total.Value), codigos[0], codigos[1], "2");

        if (nombre.Length == 0 || (nit.Length == 0 && dui.Length == 0) || control.Length == 0)
            throw Error("falta identificación del cliente o número de control");
        var iva = (resumen["tributos"] as JArray ?? new JArray()).OfType<JObject>()
            .Where(t => t.Value<string>("codigo") == "20").Sum(t => t.Value<decimal>("valor"));
        return Unir(dia, "4", tipo!, control, sello, generacion, "", nit, nombre,
            M(Valor("totalExenta")), M(Valor("totalNoSuj")), M(Valor("totalGravada")), M(iva),
            "0.00", "0.00", M(total.Value), dui, codigos[0], codigos[1], "1");
    }

    private static bool CompraValida(string[] codigos)
    {
        if (codigos.Length != 4) return false;
        var (operacion, clasificacion, sector, costo) = (codigos[0], codigos[1], codigos[2], codigos[3]);
        if (operacion is "8" or "9") return codigos.All(c => c == operacion);
        if (operacion is not ("1" or "2" or "3" or "4") || sector is not ("1" or "2" or "3" or "4")) return false;
        return clasificacion switch
        {
            "1" => (costo is "4" or "5") || (sector == "1" && costo is "6" or "7"),
            "2" => costo is "1" or "2" or "3",
            _ => false
        };
    }

    private static string LimpiarId(string? valor) => new((valor ?? "").Where(char.IsAsciiLetterOrDigit).ToArray());
    private static string M(decimal valor) => valor.ToString("0.00", CultureInfo.InvariantCulture);
    private static string Unir(params string[] valores) => string.Join(';', valores.Select(v =>
        v.IndexOfAny([';', '"', '\r', '\n']) < 0 ? v : "\"" + v.Replace("\"", "\"\"") + "\""));
}
