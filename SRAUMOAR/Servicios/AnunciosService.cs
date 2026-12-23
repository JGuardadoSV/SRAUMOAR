using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using SRAUMOAR.Entidades.Generales;
using SRAUMOAR.Modelos;

namespace SRAUMOAR.Servicios;

public class AnunciosService
{
    private const string SessionKey = "SRAUMOAR.AnunciosMostrados";
    private readonly Contexto _context;

    public AnunciosService(Contexto context) => _context = context;

    public async Task<IList<Anuncio>> ObtenerPendientesAsync(ISession session, string destinatario)
        => (await ObtenerParaPortalAsync(session, destinatario)).Pendientes;

    public async Task<(IList<Anuncio> Vigentes, IList<Anuncio> Pendientes)> ObtenerParaPortalAsync(
        ISession session, string destinatario)
    {
        var vistos = LeerIds(session);
        var ahora = DateTime.Now;
        var anuncios = await _context.Anuncios.AsNoTracking()
            .Where(x => x.Activo && x.FechaInicio <= ahora && x.FechaFin >= ahora
                && (x.Destinatario == destinatario || x.Destinatario == "Ambos"))
            .OrderBy(x => x.FechaInicio)
            .ToListAsync();

        var pendientes = anuncios.Where(x => !vistos.Contains(x.AnuncioId)).ToList();
        if (pendientes.Count > 0)
        {
            vistos.UnionWith(pendientes.Select(x => x.AnuncioId));
            session.SetString(SessionKey, JsonSerializer.Serialize(vistos));
        }
        return (anuncios, pendientes);
    }

    public static void LimpiarSesion(ISession session) => session.Remove(SessionKey);

    private static HashSet<int> LeerIds(ISession session)
    {
        var valor = session.GetString(SessionKey);
        if (string.IsNullOrWhiteSpace(valor)) return [];
        try { return JsonSerializer.Deserialize<HashSet<int>>(valor) ?? []; }
        catch (JsonException) { return []; }
    }
}
