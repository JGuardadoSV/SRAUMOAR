using Microsoft.AspNetCore.Http;
using SRAUMOAR.Entidades.Alumnos;

namespace SRAUMOAR.Servicios;

public sealed class DocumentosAlumnoService(IWebHostEnvironment environment)
{
    public const long TamanoMaximo = 10 * 1024 * 1024;

    public static readonly IReadOnlyDictionary<string, string> TiposPermitidos = new Dictionary<string, string>
    {
        ["DuiFrente"] = "DUI - Frente",
        ["DuiVuelta"] = "DUI - Vuelta",
        ["PartidaNacimiento"] = "Partida de nacimiento",
        ["TituloBachillerato"] = "Título de bachillerato",
        ["NotasBachillerato"] = "Certificación de notas de bachillerato",
        ["PaesAvanzo"] = "PAES o AVANZO",
        ["Equivalencias"] = "Documentos de equivalencias",
        ["Preuniversitario"] = "Constancia de curso preuniversitario",
        ["Otro"] = "Otro"
    };

    private string RootPath => Path.Combine(environment.ContentRootPath, "storage", "documentos-alumnos");

    public string? Validar(IFormFile? archivo, string? tipo)
    {
        if (archivo is null || archivo.Length == 0) return "Selecciona un archivo.";
        if (archivo.Length > TamanoMaximo) return "El archivo no puede superar los 10 MB.";
        if (tipo is null || !TiposPermitidos.ContainsKey(tipo)) return "El tipo de documento no es válido.";

        var extension = Path.GetExtension(archivo.FileName).ToLowerInvariant();
        if (!new[] { ".pdf", ".jpg", ".jpeg", ".png" }.Contains(extension)) return "Solo se permiten archivos PDF, JPG, JPEG o PNG.";
        if (!new[] { "application/pdf", "image/jpeg", "image/jpg", "image/png" }.Contains(archivo.ContentType.ToLowerInvariant())) return "El formato del archivo no es válido.";
        return null;
    }

    public async Task<DocumentoAlumno> GuardarAsync(int alumnoId, string tipo, IFormFile archivo, CancellationToken ct = default)
    {
        var extension = Path.GetExtension(archivo.FileName).ToLowerInvariant();
        var carpeta = Path.Combine(RootPath, alumnoId.ToString());
        Directory.CreateDirectory(carpeta);
        var nombre = $"{Guid.NewGuid():N}{extension}";
        var ruta = Path.Combine(carpeta, nombre);
        await using (var stream = new FileStream(ruta, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await archivo.CopyToAsync(stream, ct);

        return new DocumentoAlumno
        {
            AlumnoId = alumnoId,
            TipoDocumento = tipo,
            NombreOriginal = Path.GetFileName(archivo.FileName),
            NombreAlmacenado = nombre,
            RutaRelativa = Path.Combine(alumnoId.ToString(), nombre).Replace('\\', '/'),
            ContentType = archivo.ContentType,
            TamanoBytes = archivo.Length,
            FechaCarga = DateTime.Now,
            Estado = "Pendiente"
        };
    }

    public string RutaAbsoluta(DocumentoAlumno documento)
    {
        var root = Path.GetFullPath(RootPath);
        var ruta = Path.GetFullPath(Path.Combine(root, documento.RutaRelativa.Replace('/', Path.DirectorySeparatorChar)));
        if (!ruta.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Ruta de documento no válida.");
        return ruta;
    }

    public void EliminarArchivo(DocumentoAlumno documento)
    {
        var ruta = RutaAbsoluta(documento);
        if (File.Exists(ruta)) File.Delete(ruta);
    }
}
