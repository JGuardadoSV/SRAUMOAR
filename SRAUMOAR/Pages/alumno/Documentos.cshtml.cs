using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using SRAUMOAR.Entidades.Alumnos;
using SRAUMOAR.Modelos;
using SRAUMOAR.Servicios;

namespace SRAUMOAR.Pages.alumno;

[Authorize(Roles = "Administrador,Administracion")]
public class DocumentosModel(Contexto context, DocumentosAlumnoService documentos) : PageModel
{
    public Alumno Alumno { get; private set; } = default!;
    public IList<DocumentoAlumno> Documentos { get; private set; } = [];
    public IReadOnlyDictionary<string, string> TiposPermitidos => DocumentosAlumnoService.TiposPermitidos;

    public async Task<IActionResult> OnGetAsync(int? id, CancellationToken ct)
    {
        if (id is null) return NotFound();
        var alumno = await context.Alumno.SingleOrDefaultAsync(a => a.AlumnoId == id, ct);
        if (alumno is null) return NotFound();
        Alumno = alumno;
        Documentos = await context.DocumentosAlumno.Where(d => d.AlumnoId == id).OrderBy(d => d.TipoDocumento).ToListAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnGetDescargarAsync(int id, CancellationToken ct)
    {
        var documento = await context.DocumentosAlumno.SingleOrDefaultAsync(d => d.DocumentoAlumnoId == id, ct);
        if (documento is null) return NotFound();
        var ruta = documentos.RutaAbsoluta(documento);
        if (!System.IO.File.Exists(ruta)) return NotFound("El archivo no existe en el almacenamiento.");
        return File(new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.Read), documento.ContentType, documento.NombreOriginal);
    }

    public async Task<IActionResult> OnGetVerAsync(int id, CancellationToken ct)
    {
        var documento = await context.DocumentosAlumno.AsNoTracking().SingleOrDefaultAsync(d => d.DocumentoAlumnoId == id, ct);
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

    private static bool EsPrevisualizable(string? contentType)
        => contentType is "application/pdf" or "image/jpeg" or "image/png";

    public async Task<IActionResult> OnPostRevisarAsync(int documentoId, string estado, string? observacion, CancellationToken ct)
    {
        if (estado is not ("Pendiente" or "Aprobado" or "Rechazado")) return BadRequest();
        var documento = await context.DocumentosAlumno.FindAsync([documentoId], ct);
        if (documento is null) return NotFound();
        documento.Estado = estado;
        documento.Observacion = string.IsNullOrWhiteSpace(observacion) ? null : observacion.Trim();
        documento.RevisadoPor = User.Identity?.Name;
        documento.FechaRevision = DateTime.Now;
        await context.SaveChangesAsync(ct);
        return RedirectToPage(new { id = documento.AlumnoId });
    }
}
