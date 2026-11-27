using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using SRAUMOAR.Entidades.Generales;
using SRAUMOAR.Modelos;

namespace SRAUMOAR.Pages.administracion;

[Authorize(Roles = "Administrador,Administracion")]
public class AnunciosModel : PageModel
{
    private readonly Contexto _context;

    public AnunciosModel(Contexto context) => _context = context;

    public IList<Anuncio> Anuncios { get; private set; } = [];

    [BindProperty]
    public Anuncio Anuncio { get; set; } = NuevoAnuncio();

    public bool Editando => Anuncio.AnuncioId > 0;

    public async Task OnGetAsync(int? id)
    {
        if (id.HasValue)
        {
            var anuncio = await _context.Anuncios.FindAsync(id.Value);
            if (anuncio is not null) Anuncio = anuncio;
        }

        await CargarAnunciosAsync();
    }

    public async Task<IActionResult> OnPostGuardarAsync()
    {
        Anuncio.Destinatario = Anuncio.Destinatario?.Trim() ?? "";
        if (Anuncio.FechaFin < Anuncio.FechaInicio)
            ModelState.AddModelError("Anuncio.FechaFin", "La fecha de fin debe ser posterior o igual a la fecha de inicio.");
        if (Anuncio.Destinatario is not ("Alumnos" or "Docentes" or "Ambos"))
            ModelState.AddModelError("Anuncio.Destinatario", "Seleccione un destinatario válido.");

        if (!ModelState.IsValid)
        {
            await CargarAnunciosAsync();
            return Page();
        }

        if (Anuncio.AnuncioId == 0)
        {
            Anuncio.FechaCreacion = DateTime.Now;
            _context.Anuncios.Add(Anuncio);
        }
        else
        {
            var existente = await _context.Anuncios.FindAsync(Anuncio.AnuncioId);
            if (existente is null) return NotFound();
            existente.Titulo = Anuncio.Titulo;
            existente.Contenido = Anuncio.Contenido;
            existente.FechaInicio = Anuncio.FechaInicio;
            existente.FechaFin = Anuncio.FechaFin;
            existente.Destinatario = Anuncio.Destinatario;
            existente.Activo = Anuncio.Activo;
        }

        await _context.SaveChangesAsync();
        TempData["AnuncioMensaje"] = Anuncio.AnuncioId == 0 ? "Anuncio creado correctamente." : "Anuncio actualizado correctamente.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostEliminarAsync(int id)
    {
        var anuncio = await _context.Anuncios.FindAsync(id);
        if (anuncio is not null)
        {
            _context.Anuncios.Remove(anuncio);
            await _context.SaveChangesAsync();
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostCambiarEstadoAsync(int id)
    {
        var anuncio = await _context.Anuncios.FindAsync(id);
        if (anuncio is not null)
        {
            anuncio.Activo = !anuncio.Activo;
            await _context.SaveChangesAsync();
        }
        return RedirectToPage();
    }

    private async Task CargarAnunciosAsync()
        => Anuncios = await _context.Anuncios.OrderByDescending(x => x.FechaInicio).ThenByDescending(x => x.AnuncioId).ToListAsync();

    private static Anuncio NuevoAnuncio()
    {
        var inicio = DateTime.Now;
        return new Anuncio
        {
            FechaInicio = inicio,
            FechaFin = inicio.AddDays(7),
            Destinatario = "Ambos",
            Activo = true
        };
    }
}
