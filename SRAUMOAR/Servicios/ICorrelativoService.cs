using System.Data;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SRAUMOAR.Entidades.Colecturia;
using SRAUMOAR.Entidades.Procesos;
using SRAUMOAR.Modelos;
using SRAUMOAR.Modelos.FacturacionElectronica;

namespace SRAUMOAR.Servicios;

public sealed record DteNumeroControlReservado(
    string TipoDte,
    string Ambiente,
    string Establecimiento,
    string PuntoVenta,
    int EjercicioFiscal,
    string Alcance,
    long Consecutivo,
    string NumeroControl);

public static class DteNumeracionReglas
{
    public const string Legado = "LEGADO";
    public const string Establecimiento = "ESTABLECIMIENTO";
    public const string Centralizada = "CENTRALIZADA";
    public const long MaximoConsecutivo = 999_999_999_999_999L;

    private static readonly Regex CodigoUbicacion = new("^[A-Z0-9]{4}$", RegexOptions.CultureInvariant);
    private static readonly Regex TipoDte = new("^[0-9]{2}$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> TiposDteValidos = new(StringComparer.Ordinal)
        { "01", "03", "04", "05", "06", "07", "08", "09", "11", "14", "15", "18" };

    public static string NormalizarModo(string? modo)
    {
        var valor = modo?.Trim().ToUpperInvariant();
        return valor switch
        {
            Legado => Legado,
            Centralizada => Centralizada,
            Establecimiento or null or "" => Establecimiento,
            _ => throw new ArgumentException("El modo de numeración debe ser LEGADO, ESTABLECIMIENTO o CENTRALIZADA.", nameof(modo))
        };
    }

    public static string NormalizarTipoDte(string tipoDte)
    {
        var tipo = tipoDte?.Trim();
        if (tipo is null || !TipoDte.IsMatch(tipo) || !TiposDteValidos.Contains(tipo))
            throw new ArgumentException("El tipo de DTE no corresponde a un código válido del catálogo fiscal.", nameof(tipoDte));

        return tipo;
    }

    public static string NormalizarCodigoUbicacion(string codigo, string nombre)
    {
        var valor = codigo?.Trim().ToUpperInvariant();
        if (valor is null || !CodigoUbicacion.IsMatch(valor))
            throw new ArgumentException($"El {nombre} debe contener exactamente 4 caracteres alfanuméricos.", nombre);

        return valor;
    }

    public static void ValidarCodigosNormativos(string establecimiento, string puntoVenta)
    {
        _ = NormalizarCodigoUbicacion(establecimiento, "establecimiento");
        _ = NormalizarCodigoUbicacion(puntoVenta, "punto de venta");
    }

    public static string FormatearNumeroControl(string tipoDte, string establecimiento, string puntoVenta, long consecutivo)
    {
        var tipo = NormalizarTipoDte(tipoDte);
        var est = NormalizarCodigoUbicacion(establecimiento, "establecimiento");
        var pv = NormalizarCodigoUbicacion(puntoVenta, "punto de venta");
        if (consecutivo is < 1 or > MaximoConsecutivo)
            throw new ArgumentOutOfRangeException(nameof(consecutivo), "El consecutivo debe estar entre 1 y 999999999999999.");

        var numeroControl = $"DTE-{tipo}-{est}{pv}-{consecutivo:D15}";
        if (numeroControl.Length != 31)
            throw new InvalidOperationException("El Número de Control generado no tiene 31 caracteres.");

        return numeroControl;
    }

    public static bool TryObtenerPartes(string? numeroControl, out string tipoDte, out string codigoUbicacion, out long consecutivo)
    {
        tipoDte = string.Empty;
        codigoUbicacion = string.Empty;
        consecutivo = 0;

        if (string.IsNullOrWhiteSpace(numeroControl) || numeroControl.Length != 31
            || !numeroControl.StartsWith("DTE-", StringComparison.Ordinal)
            || numeroControl[6] != '-' || numeroControl[15] != '-')
            return false;

        var tipo = numeroControl.Substring(4, 2);
        var ubicacion = numeroControl.Substring(7, 8);
        var secuencia = numeroControl.Substring(16, 15);
        if (!TipoDte.IsMatch(tipo) || !TiposDteValidos.Contains(tipo)
            || !CodigoUbicacion.IsMatch(ubicacion[..4]) || !CodigoUbicacion.IsMatch(ubicacion[4..])
            || !long.TryParse(secuencia, out var numero) || numero is < 1 or > MaximoConsecutivo)
            return false;

        tipoDte = tipo;
        codigoUbicacion = ubicacion;
        consecutivo = numero;
        return true;
    }
}

public interface ICorrelativoService
{
    // Compatibilidad: conserva la numeración histórica separada por tipo y punto de venta.
    Task<long> ObtenerSiguienteCorrelativo(string tipoDocumento, string ambiente, string establecimiento = "M001", string puntoVenta = "P001");

    Task<DteNumeroControlReservado> ReservarNumeroControlAsync(
        string tipoDte,
        string ambiente,
        string establecimiento,
        string puntoVenta,
        DateOnly fechaEmision,
        CancellationToken cancellationToken = default);

    Task AjustarNumeradorFiscalAsync(int id, long nuevoUltimoNumero, CancellationToken cancellationToken = default);
}

public class CorrelativoService : ICorrelativoService
{
    private readonly Contexto _context;

    public CorrelativoService(Contexto context) => _context = context;

    public async Task<long> ObtenerSiguienteCorrelativo(string tipoDocumento, string ambiente, string establecimiento = "M001", string puntoVenta = "P001")
    {
        for (var intento = 1; intento <= 3; intento++)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            try
            {
                var correlativo = await _context.DteCorrelativos
                    .SingleOrDefaultAsync(x => x.TipoDocumento == tipoDocumento && x.Ambiente == ambiente
                        && x.Establecimiento == establecimiento && x.PuntoVenta == puntoVenta);

                if (correlativo is null)
                {
                    correlativo = new DteCorrelativo
                    {
                        TipoDocumento = tipoDocumento,
                        Ambiente = ambiente,
                        Establecimiento = establecimiento,
                        PuntoVenta = puntoVenta,
                        Correlativo = 1,
                        UltimaActualizacion = DateTime.UtcNow
                    };
                    _context.DteCorrelativos.Add(correlativo);
                }
                else
                {
                    correlativo.Correlativo++;
                    correlativo.UltimaActualizacion = DateTime.UtcNow;
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();
                return correlativo.Correlativo;
            }
            catch (DbUpdateException) when (intento < 3)
            {
                await transaction.RollbackAsync();
                _context.ChangeTracker.Clear();
                await Task.Delay(25 * intento);
            }
        }

        throw new InvalidOperationException("No se pudo reservar un correlativo DTE después de varios intentos.");
    }

    public async Task<DteNumeroControlReservado> ReservarNumeroControlAsync(
        string tipoDte,
        string ambiente,
        string establecimiento,
        string puntoVenta,
        DateOnly fechaEmision,
        CancellationToken cancellationToken = default)
    {
        var tipo = DteNumeracionReglas.NormalizarTipoDte(tipoDte);
        if (tipo == DteTipos.EventoRetorno)
            throw new InvalidOperationException("El evento ERET 18 conserva su flujo histórico y no reserva Número de Control normativo.");
        var ambienteNormalizado = NormalizarAmbiente(ambiente);
        var configuracion = await _context.ConfiguracionesFacturacionElectronica
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.AmbienteFiscal == ambienteNormalizado, cancellationToken);
        var modo = DteNumeracionReglas.NormalizarModo(configuracion?.ModoNumeracionControl);
        var ejercicioInicio = configuracion?.EjercicioInicioNumeracionControl > 0
            ? configuracion.EjercicioInicioNumeracionControl
            : 2027;

        if (modo == DteNumeracionReglas.Legado || fechaEmision.Year < ejercicioInicio)
        {
            var numeroHistorico = await ObtenerSiguienteCorrelativo(tipo, ambienteNormalizado, establecimiento, puntoVenta);
            // El modo legado conserva la composición histórica, incluso si una
            // instalación antigua utilizaba códigos de más de cuatro caracteres.
            var numeroControlHistorico = $"DTE-{tipo}-{establecimiento}{puntoVenta}-{numeroHistorico:D15}";
            return new DteNumeroControlReservado(tipo, ambienteNormalizado, establecimiento, puntoVenta,
                fechaEmision.Year, DteNumeracionReglas.Legado, numeroHistorico, numeroControlHistorico);
        }

        var est = DteNumeracionReglas.NormalizarCodigoUbicacion(establecimiento, "establecimiento");
        var pv = DteNumeracionReglas.NormalizarCodigoUbicacion(puntoVenta, "punto de venta");
        var alcance = modo == DteNumeracionReglas.Centralizada
            ? DteNumeracionReglas.Centralizada
            : DteNumeracionReglas.Establecimiento;
        var claveEstablecimiento = alcance == DteNumeracionReglas.Centralizada ? "*" : est;

        for (var intento = 1; intento <= 3; intento++)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
            try
            {
                var numerador = await _context.DteNumeradoresFiscales
                    .SingleOrDefaultAsync(x => x.AmbienteFiscal == ambienteNormalizado
                        && x.EjercicioFiscal == fechaEmision.Year
                        && x.Alcance == alcance
                        && x.Establecimiento == claveEstablecimiento, cancellationToken);

                if (numerador is null)
                {
                    var historico = await ObtenerMaximoHistoricoCompatibleAsync(
                        ambienteNormalizado, fechaEmision.Year, alcance, est, cancellationToken);
                    numerador = new DteNumeradorFiscal
                    {
                        AmbienteFiscal = ambienteNormalizado,
                        EjercicioFiscal = fechaEmision.Year,
                        Alcance = alcance,
                        Establecimiento = claveEstablecimiento,
                        UltimoNumero = historico
                    };
                    _context.DteNumeradoresFiscales.Add(numerador);
                }

                if (numerador.UltimoNumero >= DteNumeracionReglas.MaximoConsecutivo)
                    throw new InvalidOperationException("Se agotó el rango de 15 dígitos del numerador fiscal.");

                numerador.UltimoNumero++;
                numerador.UltimaActualizacion = DateTime.UtcNow;
                await _context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                var numeroControl = DteNumeracionReglas.FormatearNumeroControl(tipo, est, pv, numerador.UltimoNumero);
                return new DteNumeroControlReservado(tipo, ambienteNormalizado, est, pv, fechaEmision.Year,
                    alcance, numerador.UltimoNumero, numeroControl);
            }
            catch (DbUpdateException) when (intento < 3)
            {
                await transaction.RollbackAsync(cancellationToken);
                _context.ChangeTracker.Clear();
                await Task.Delay(25 * intento, cancellationToken);
            }
        }

        throw new InvalidOperationException("No se pudo reservar el Número de Control después de varios intentos.");
    }

    public async Task AjustarNumeradorFiscalAsync(int id, long nuevoUltimoNumero, CancellationToken cancellationToken = default)
    {
        if (nuevoUltimoNumero is < 0 or > DteNumeracionReglas.MaximoConsecutivo)
            throw new ArgumentOutOfRangeException(nameof(nuevoUltimoNumero), "El numerador debe estar entre 0 y 999999999999999.");

        await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var numerador = await _context.DteNumeradoresFiscales.SingleOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new KeyNotFoundException("No existe el numerador fiscal indicado.");
        var historico = await ObtenerMaximoHistoricoCompatibleAsync(
            numerador.AmbienteFiscal, numerador.EjercicioFiscal, numerador.Alcance, numerador.Establecimiento, cancellationToken);
        var minimoSeguro = Math.Max(numerador.UltimoNumero, historico);
        if (nuevoUltimoNumero < minimoSeguro)
            throw new InvalidOperationException($"No se permite retroceder el numerador por debajo de {minimoSeguro:D15}; podría duplicar un Número de Control ya utilizado.");

        numerador.UltimoNumero = nuevoUltimoNumero;
        numerador.UltimaActualizacion = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<long> ObtenerMaximoHistoricoCompatibleAsync(
        string ambiente,
        int ejercicio,
        string alcance,
        string establecimiento,
        CancellationToken cancellationToken)
    {
        var controles = await _context.Facturas
            .AsNoTracking()
            .Where(x => x.AmbienteFiscal == ambiente && x.Fecha.Year == ejercicio && x.TipoDteCodigo != DteTipos.EventoRetorno)
            .Select(x => new { x.NumeroControl })
            .ToListAsync(cancellationToken);

        long maximo = 0;
        foreach (var factura in controles)
        {
            if (!DteNumeracionReglas.TryObtenerPartes(factura.NumeroControl, out var tipo, out var ubicacion, out var numero)
                || tipo == DteTipos.EventoRetorno)
                continue;

            if (alcance == DteNumeracionReglas.Establecimiento
                && !string.Equals(ubicacion[..4], establecimiento, StringComparison.OrdinalIgnoreCase))
                continue;

            maximo = Math.Max(maximo, numero);
        }

        return maximo;
    }

    private static string NormalizarAmbiente(string ambiente)
        => ambiente?.Trim() switch
        {
            "00" => "00",
            "01" => "01",
            _ => throw new ArgumentException("El ambiente fiscal debe ser 00 o 01.", nameof(ambiente))
        };
}
