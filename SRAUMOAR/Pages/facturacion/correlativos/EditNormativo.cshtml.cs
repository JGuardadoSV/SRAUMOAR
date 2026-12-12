using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using SRAUMOAR.Entidades.Procesos;
using SRAUMOAR.Modelos;
using SRAUMOAR.Servicios;

namespace SRAUMOAR.Pages.facturacion.correlativos;

[Authorize(Roles = "Administrador,Administracion,Contabilidad")]
public class EditNormativoModel : PageModel
{
    private readonly Contexto _context;
    private readonly ICorrelativoService _correlativos;

    public EditNormativoModel(Contexto context, ICorrelativoService correlativos)
    {
        _context = context;
        _correlativos = correlativos;
    }

    [BindProperty]
    public DteNumeradorFiscal Numerador { get; set; } = null!;

    public async Task<IActionResult> OnGetAsync(int? id, CancellationToken cancellationToken)
    {
        if (id is null) return NotFound();
        Numerador = await _context.DteNumeradoresFiscales.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return Numerador is null ? NotFound() : Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (Numerador is null) return NotFound();
        if (Numerador.UltimoNumero is < 0 or > DteNumeracionReglas.MaximoConsecutivo)
            ModelState.AddModelError("Numerador.UltimoNumero", "El valor debe estar entre 0 y 999999999999999.");
        if (!ModelState.IsValid) return Page();

        try
        {
            await _correlativos.AjustarNumeradorFiscalAsync(Numerador.Id, Numerador.UltimoNumero, cancellationToken);
            TempData["SuccessMessage"] = "Numerador fiscal actualizado sin retroceder sobre números utilizados.";
            return RedirectToPage("./Index");
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (Exception ex)
        {
            ModelState.AddModelError("Numerador.UltimoNumero", ex.Message);
            var actual = await _context.DteNumeradoresFiscales.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == Numerador.Id, cancellationToken);
            if (actual is not null)
            {
                Numerador.AmbienteFiscal = actual.AmbienteFiscal;
                Numerador.EjercicioFiscal = actual.EjercicioFiscal;
                Numerador.Alcance = actual.Alcance;
                Numerador.Establecimiento = actual.Establecimiento;
            }
            return Page();
        }
    }
}
