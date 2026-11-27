using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using SRAUMOAR.Entidades.Alumnos;
using SRAUMOAR.Modelos;
using SRAUMOAR.Servicios;

namespace SRAUMOAR.Pages.portal.estudiante;

[Authorize(Roles = "Estudiantes")]
public class DocumentosModel(Contexto context, DocumentosAlumnoService documentos) : PageModel
{
    public Alumno Alumno { get; private set; } = default!;
    public IList<DocumentoAlumno> Documentos { get; private set; } = [];
    public IReadOnlyDictionary<string, string> TiposPermitidos => DocumentosAlumnoService.TiposPermitidos;
    [BindProperty] public string TipoDocumento { get; set; } = string.Empty;
    [BindProperty] public IFormFile? Archivo { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var alumno = await ObtenerAlumnoAsync(ct);
        if (alumno is null) return RedirectToPage("/Index");
        Alumno = alumno;
        Documentos = await context.DocumentosAlumno.Where(d => d.AlumnoId == alumno.AlumnoId).OrderBy(d => d.TipoDocumento).ToListAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var alumno = await ObtenerAlumnoAsync(ct);
        if (alumno is null) return RedirectToPage("/Index");
        var error = documentos.Validar(Archivo, TipoDocumento);
        if (error is not null) { TempData["ErrorMessage"] = error; return RedirectToPage(); }

        var nuevo = await documentos.GuardarAsync(alumno.AlumnoId, TipoDocumento, Archivo!, ct);
        var anterior = await context.DocumentosAlumno.SingleOrDefaultAsync(d => d.AlumnoId == alumno.AlumnoId && d.TipoDocumento == TipoDocumento, ct);
        if (anterior is not null) { documentos.EliminarArchivo(anterior); context.DocumentosAlumno.Remove(anterior); }
        context.DocumentosAlumno.Add(nuevo);
        await context.SaveChangesAsync(ct);
        TempData["SuccessMessage"] = "Documento cargado correctamente y enviado a revisión.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnGetVerAsync(int id, CancellationToken ct)
    {
        var alumno = await ObtenerAlumnoAsync(ct);
        var documento = alumno is null
            ? null
            : await context.DocumentosAlumno.AsNoTracking().SingleOrDefaultAsync(d => d.DocumentoAlumnoId == id && d.AlumnoId == alumno.AlumnoId, ct);
        if (documento is null) return NotFound();
        if (!EsPrevisualizable(documento.ContentType)) return BadRequest("Este formato no tiene previsualización disponible.");
        var ruta = documentos.RutaAbsoluta(documento);
        if (!System.IO.File.Exists(ruta)) return NotFound("El archivo no existe en el almacenamiento.");
        var resultado = new FileStreamResult(new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.Read), documento.ContentType)
        {
            EnableRangeProcessing = true
        };
        return resultado;
    }

    public async Task<IActionResult> OnGetDescargarAsync(int id, CancellationToken ct)
    {
        var alumno = await ObtenerAlumnoAsync(ct);
        var documento = alumno is null
            ? null
            : await context.DocumentosAlumno.AsNoTracking().SingleOrDefaultAsync(d => d.DocumentoAlumnoId == id && d.AlumnoId == alumno.AlumnoId, ct);
        if (documento is null) return NotFound();
        var ruta = documentos.RutaAbsoluta(documento);
        if (!System.IO.File.Exists(ruta)) return NotFound("El archivo no existe en el almacenamiento.");
        return File(new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.Read), documento.ContentType, documento.NombreOriginal);
    }

    private static bool EsPrevisualizable(string? contentType)
        => contentType is "application/pdf" or "image/jpeg" or "image/png";

    private Task<Alumno?> ObtenerAlumnoAsync(CancellationToken ct)
    {
        var claim = User.FindFirstValue("UserId");
        return int.TryParse(claim, out var usuarioId) ? context.Alumno.SingleOrDefaultAsync(a => a.UsuarioId == usuarioId, ct) : Task.FromResult<Alumno?>(null);
    }
}
