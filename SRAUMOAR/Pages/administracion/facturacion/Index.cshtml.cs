using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using SRAUMOAR.Entidades.FacturacionElectronica;
using SRAUMOAR.Entidades.Generales;
using SRAUMOAR.Servicios;
using SRAUMOAR.Servicios.FacturacionElectronica;

namespace SRAUMOAR.Pages.administracion.facturacion;

[Authorize(Roles = "Administrador,Administracion")]
public class IndexModel : PageModel
{
    private readonly IConfiguracionFeService _configuracion;
    private readonly ISmtpConfigurationService _smtp;
    private readonly ICatalogoFeService _catalogos;
    private readonly IOptions<EmisorConfig> _emisor;

    public IndexModel(IConfiguracionFeService configuracion, ISmtpConfigurationService smtp, ICatalogoFeService catalogos, IOptions<EmisorConfig> emisor)
    {
        _configuracion = configuracion;
        _smtp = smtp;
        _catalogos = catalogos;
        _emisor = emisor;
    }

    [BindProperty] public AmbienteForm Form00 { get; set; } = new() { AmbienteFiscal = "00" };
    [BindProperty] public AmbienteForm Form01 { get; set; } = new() { AmbienteFiscal = "01" };
    [BindProperty] public SmtpForm Smtp { get; set; } = new();
    public string? AmbienteActivo { get; private set; }
    public string? Mensaje { get; private set; }
    public string? Error { get; private set; }
    public IReadOnlyList<CatalogoFeItem> CatalogoDepartamentos { get; private set; } = Array.Empty<CatalogoFeItem>();
    public IReadOnlyList<CatalogoFeItem> CatalogoMunicipios { get; private set; } = Array.Empty<CatalogoFeItem>();
    public IReadOnlyList<CatalogoFeItem> CatalogoDistritos { get; private set; } = Array.Empty<CatalogoFeItem>();
    public IReadOnlyList<CatalogoFeItem> CatalogoActividades { get; private set; } = Array.Empty<CatalogoFeItem>();
    public IReadOnlyList<CatalogoFeItem> CatalogoEstablecimientos { get; private set; } = Array.Empty<CatalogoFeItem>();

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await CargarAsync(cancellationToken);
    }

    public async Task<IActionResult> OnPostGuardarAmbienteAsync(string ambienteFiscal, IFormFile? certificado, CancellationToken cancellationToken)
    {
        var ambiente = ConfiguracionFeService.NormalizarAmbiente(ambienteFiscal);
        var form = ambiente == "00" ? Form00 : Form01;

        // El formulario del ambiente 01 solo muestra sus credenciales y el certificado.
        // Los datos generales se presentan como compartidos con 00, por lo que deben
        // copiarse desde la configuración persistida antes de validar/guardar.
        if (ambiente == "01")
        {
            var ambiente00 = await _configuracion.ObtenerParaEdicionAsync("00", cancellationToken);
            CopiarDatosCompartidos(ambiente00.Entidad, form);
        }

        if (!ModelState.IsValid) { await CargarAsync(cancellationToken); return Page(); }

        try
        {
            string? ruta = null;
            byte[]? certificadoCrt = null;
            try
            {
                var actual = await _configuracion.ObtenerParaEdicionAsync(ambiente, cancellationToken);
                ruta = actual.Entidad.RutaCertificado;
            }
            catch (InvalidOperationException)
            {
                // Primera configuración: la migración deja filas base sin secretos.
            }
            if (certificado is { Length: > 0 })
            {
                await using var contenido = new MemoryStream();
                await certificado.CopyToAsync(contenido, cancellationToken);
                certificadoCrt = contenido.ToArray();
                await using var validacion = new MemoryStream(certificadoCrt, writable: false);
                FirmadorDteService.LeerCertificadoValidado(validacion, form.NitEmisor ?? _emisor.Value.NIT);
                ruta = null;
            }

            if (!string.IsNullOrWhiteSpace(form.CodigoActividad))
            {
                var actividades = await _catalogos.ObtenerAsync("CAT-019", "1.1", cancellationToken);
                var codigoActividad = form.CodigoActividad.Trim();
                var actividad = actividades.FirstOrDefault(x => x.Activo
                    && string.Equals(x.Codigo?.Trim(), codigoActividad, StringComparison.OrdinalIgnoreCase));
                if (actividad is null)
                    throw new InvalidOperationException("La actividad económica seleccionada no existe en el catálogo fiscal.");
                form.CodigoActividad = actividad.Codigo.Trim();
                form.DescripcionActividad = actividad.Descripcion;
            }

            await _configuracion.GuardarAsync(new ConfiguracionFeInput(
                ambiente, form.Habilitado, null, null, null, null,
                null, form.UsuarioHacienda, form.CredencialHacienda,
                form.PasswordCertificado, ruta, form.CodigoEstablecimientoMh, form.CodigoEstablecimiento,
                form.CodigoPuntoVentaMh, form.CodigoPuntoVenta,
                form.TimeoutSegundos, form.MaxReintentos, form.EsAmbienteFiscalActivo,
                form.NitEmisor, form.NrcEmisor, form.NombreEmisor, form.NombreComercial,
                form.CodigoActividad, form.DescripcionActividad, form.TipoEstablecimiento,
                form.TipoEstablecimientoDescripcion, form.CodigoDepartamento, form.DepartamentoDescripcion,
                form.CodigoMunicipio, form.MunicipioDescripcion, form.CodigoDistrito, form.DistritoDescripcion,
                form.ComplementoDireccion, form.TelefonoEmisor, form.CorreoEmisor, certificadoCrt,
                form.ModoNumeracionControl, form.EjercicioInicioNumeracionControl), cancellationToken);
            Mensaje = $"Configuración del ambiente fiscal {ambiente} guardada.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new EmptyResult();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
        }
        await CargarAsync(cancellationToken);
        return Page();
    }

    private static void CopiarDatosCompartidos(ConfiguracionFacturacionElectronica origen, AmbienteForm destino)
    {
        destino.CodigoEstablecimientoMh = origen.CodigoEstablecimientoMh;
        destino.CodigoEstablecimiento = origen.CodigoEstablecimiento;
        destino.CodigoPuntoVentaMh = origen.CodigoPuntoVentaMh;
        destino.CodigoPuntoVenta = origen.CodigoPuntoVenta;
        destino.NitEmisor = origen.NitEmisor;
        destino.NrcEmisor = origen.NrcEmisor;
        destino.NombreEmisor = origen.NombreEmisor;
        destino.NombreComercial = origen.NombreComercial;
        destino.CodigoActividad = origen.CodigoActividad;
        destino.DescripcionActividad = origen.DescripcionActividad;
        destino.TipoEstablecimiento = origen.TipoEstablecimiento;
        destino.TipoEstablecimientoDescripcion = origen.TipoEstablecimientoDescripcion;
        destino.CodigoDepartamento = origen.CodigoDepartamento;
        destino.DepartamentoDescripcion = origen.DepartamentoDescripcion;
        destino.CodigoMunicipio = origen.CodigoMunicipio;
        destino.MunicipioDescripcion = origen.MunicipioDescripcion;
        destino.CodigoDistrito = origen.CodigoDistrito;
        destino.DistritoDescripcion = origen.DistritoDescripcion;
        destino.ComplementoDireccion = origen.ComplementoDireccion;
        destino.TelefonoEmisor = origen.TelefonoEmisor;
        destino.CorreoEmisor = origen.CorreoEmisor;
        destino.TimeoutSegundos = origen.TimeoutSegundos;
        destino.MaxReintentos = origen.MaxReintentos;
    }

    public async Task<IActionResult> OnPostActivarAmbienteAsync(string ambienteFiscal, CancellationToken cancellationToken)
    {
        try
        {
            await _configuracion.SeleccionarAmbienteActivoAsync(ambienteFiscal, cancellationToken);
            Mensaje = $"El ambiente fiscal activo ahora es {ConfiguracionFeService.NormalizarAmbiente(ambienteFiscal)}.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new EmptyResult();
        }
        catch (Exception ex) { Error = ex.Message; }
        await CargarAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostProbarSmtpAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(Smtp.CorreoDestinoPrueba))
                throw new InvalidOperationException("Indique el correo destino para la prueba SMTP.");

            await _smtp.EnviarPruebaAsync(Smtp.CorreoDestinoPrueba, cancellationToken);
            Mensaje = $"Correo de prueba enviado a {Smtp.CorreoDestinoPrueba}. Revise la bandeja de entrada y spam.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new EmptyResult();
        }
        catch (Exception ex) { Error = $"La prueba SMTP falló: {ex.Message}"; }
        await CargarAsync(cancellationToken);
        return Page();
    }

    public async Task<IActionResult> OnPostGuardarSmtpAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _smtp.GuardarAsync(new SmtpConfigurationInput(Smtp.Servidor, Smtp.Puerto, Smtp.Usuario, Smtp.Password, Smtp.EmailRemitente, Smtp.NombreRemitente, Smtp.CopiaOculta, Smtp.UsarSsl, Smtp.UsarTls, Smtp.MaxReintentos), cancellationToken);
            Mensaje = "Configuración SMTP guardada.";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new EmptyResult();
        }
        catch (Exception ex) { Error = ex.Message; }
        await CargarAsync(cancellationToken);
        return Page();
    }

    private async Task CargarAsync(CancellationToken cancellationToken)
    {
        CatalogoDepartamentos = await _catalogos.ObtenerAsync("CAT-012", "1.1", cancellationToken);
        CatalogoMunicipios = await _catalogos.ObtenerAsync("CAT-013", "1.1", cancellationToken);
        CatalogoDistritos = await _catalogos.ObtenerAsync("CAT-008", "1.1", cancellationToken);
        CatalogoActividades = await _catalogos.ObtenerAsync("CAT-019", "1.1", cancellationToken);
        CatalogoEstablecimientos = await _catalogos.ObtenerAsync("CAT-009", "1.1", cancellationToken);

        var ambientes = await _configuracion.ObtenerTodasAsync(cancellationToken);
        foreach (var ambiente in ambientes)
        {
            var form = ambiente.Entidad.AmbienteFiscal == "00" ? Form00 : Form01;
            form.AmbienteFiscal = ambiente.Entidad.AmbienteFiscal;
            form.Habilitado = ambiente.Entidad.Habilitado;
            form.EsAmbienteFiscalActivo = ambiente.Entidad.EsAmbienteFiscalActivo;

            form.UsuarioHacienda = ambiente.Entidad.UsuarioHacienda;
            form.CodigoEstablecimientoMh = ambiente.Entidad.CodigoEstablecimientoMh;
            form.CodigoEstablecimiento = ambiente.Entidad.CodigoEstablecimiento;
            form.CodigoPuntoVentaMh = ambiente.Entidad.CodigoPuntoVentaMh;
            form.CodigoPuntoVenta = ambiente.Entidad.CodigoPuntoVenta;
            form.ModoNumeracionControl = string.IsNullOrWhiteSpace(ambiente.Entidad.ModoNumeracionControl)
                ? DteNumeracionReglas.Establecimiento : ambiente.Entidad.ModoNumeracionControl;
            form.EjercicioInicioNumeracionControl = ambiente.Entidad.EjercicioInicioNumeracionControl > 0
                ? ambiente.Entidad.EjercicioInicioNumeracionControl : 2027;
            form.NitEmisor = ambiente.Entidad.NitEmisor;
            form.NrcEmisor = ambiente.Entidad.NrcEmisor;
            form.NombreEmisor = ambiente.Entidad.NombreEmisor;
            form.NombreComercial = ambiente.Entidad.NombreComercial;
            form.CodigoActividad = ambiente.Entidad.CodigoActividad;
            form.DescripcionActividad = ambiente.Entidad.DescripcionActividad;
            form.TipoEstablecimiento = ambiente.Entidad.TipoEstablecimiento;
            form.TipoEstablecimientoDescripcion = ambiente.Entidad.TipoEstablecimientoDescripcion;
            form.CodigoDepartamento = ambiente.Entidad.CodigoDepartamento;
            form.DepartamentoDescripcion = ambiente.Entidad.DepartamentoDescripcion;
            form.CodigoMunicipio = ambiente.Entidad.CodigoMunicipio;
            form.MunicipioDescripcion = ambiente.Entidad.MunicipioDescripcion;
            form.CodigoDistrito = ambiente.Entidad.CodigoDistrito;
            form.DistritoDescripcion = ambiente.Entidad.DistritoDescripcion;
            form.ComplementoDireccion = ambiente.Entidad.ComplementoDireccion;
            form.TelefonoEmisor = ambiente.Entidad.TelefonoEmisor;
            form.CorreoEmisor = ambiente.Entidad.CorreoEmisor;
            form.TimeoutSegundos = ambiente.Entidad.TimeoutSegundos;
            form.MaxReintentos = ambiente.Entidad.MaxReintentos;
            form.TieneCertificado = ambiente.Entidad.CertificadoCrt is { Length: > 0 }
                            || !string.IsNullOrWhiteSpace(ambiente.Entidad.RutaCertificado);
            if (ambiente.Entidad.EsAmbienteFiscalActivo) AmbienteActivo = ambiente.Entidad.AmbienteFiscal;
        }

        var smtp = await _smtp.ObtenerAsync(cancellationToken);
        if (smtp.Entidad is not null)
        {
            Smtp.Servidor = smtp.Entidad.Servidor;
            Smtp.Puerto = smtp.Entidad.Puerto;
            Smtp.Usuario = smtp.Entidad.Usuario;
            Smtp.EmailRemitente = smtp.Entidad.EmailRemitente;
            if (string.IsNullOrWhiteSpace(Smtp.CorreoDestinoPrueba))
                Smtp.CorreoDestinoPrueba = smtp.Entidad.EmailRemitente;
            Smtp.NombreRemitente = smtp.Entidad.NombreRemitente;
            Smtp.CopiaOculta = smtp.Entidad.CopiaOculta;
            Smtp.UsarSsl = smtp.Entidad.UsarSsl;
            Smtp.UsarTls = smtp.Entidad.UsarTls;
            Smtp.MaxReintentos = smtp.Entidad.MaxReintentos;
            Smtp.TienePassword = smtp.TienePassword;
        }
    }

    public class AmbienteForm
    {
        public string AmbienteFiscal { get; set; } = string.Empty;
        public bool Habilitado { get; set; } = true;
        public bool EsAmbienteFiscalActivo { get; set; }

        public string? UsuarioHacienda { get; set; }
        public string? CredencialHacienda { get; set; }
        public string? PasswordCertificado { get; set; }
        public string? CodigoEstablecimientoMh { get; set; } = "M001";
        public string? CodigoEstablecimiento { get; set; } = "M001";
        public string? CodigoPuntoVentaMh { get; set; } = "P001";
        public string? CodigoPuntoVenta { get; set; } = "P001";
        public string ModoNumeracionControl { get; set; } = DteNumeracionReglas.Establecimiento;
        public int EjercicioInicioNumeracionControl { get; set; } = 2027;
        public string? NitEmisor { get; set; }
        public string? NrcEmisor { get; set; }
        public string? NombreEmisor { get; set; }
        public string? NombreComercial { get; set; }
        public string? CodigoActividad { get; set; }
        public string? DescripcionActividad { get; set; }
        public string? TipoEstablecimiento { get; set; }
        public string? TipoEstablecimientoDescripcion { get; set; }
        public string? CodigoDepartamento { get; set; }
        public string? DepartamentoDescripcion { get; set; }
        public string? CodigoMunicipio { get; set; }
        public string? MunicipioDescripcion { get; set; }
        public string? CodigoDistrito { get; set; }
        public string? DistritoDescripcion { get; set; }
        public string? ComplementoDireccion { get; set; }
        public string? TelefonoEmisor { get; set; }
        public string? CorreoEmisor { get; set; }
        public int TimeoutSegundos { get; set; } = 60;
        public int MaxReintentos { get; set; } = 3;
        public bool TieneCertificado { get; set; }
    }

    public class SmtpForm
    {
        public string Servidor { get; set; } = string.Empty;
        public int Puerto { get; set; } = 587;
        public string? Usuario { get; set; }
        public string? Password { get; set; }
        public string EmailRemitente { get; set; } = string.Empty;
        public string CorreoDestinoPrueba { get; set; } = string.Empty;
        public string? NombreRemitente { get; set; }
        public string? CopiaOculta { get; set; }
        public bool UsarSsl { get; set; }
        public bool UsarTls { get; set; } = true;
        public int MaxReintentos { get; set; } = 5;
        public bool TienePassword { get; set; }
    }
}
