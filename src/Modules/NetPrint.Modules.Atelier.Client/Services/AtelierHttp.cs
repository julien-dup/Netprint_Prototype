using NetPrint.Modules.Atelier.Partage;

namespace NetPrint.Modules.Atelier.Client.Services;

// Session de la tablette (IAtelier, socle) : appel à l'API (même origine, cookie de session joint par le navigateur)
internal sealed class AtelierHttp(HttpClient http) : IAtelier
{
    public async Task<SessionAtelier> SessionAsync(CancellationToken ct = default)
    {
        using var reponse = await http.GetAsync(AdressesAtelier.Session.TrimStart('/'), ct);
        return await ReponsesAtelier.LireAsync<SessionAtelier>(reponse, ct);
    }
}
