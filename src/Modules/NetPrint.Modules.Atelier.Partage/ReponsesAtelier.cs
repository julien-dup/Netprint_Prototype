using System.Net;
using System.Net.Http.Json;

namespace NetPrint.Modules.Atelier.Partage;

// Réponses de l'API de la tablette traduites pour les écrans (toutes les versions) : 401 = pas ou plus de session (retour à
// la connexion de l'atelier) ; 403 = droit refusé ; 400 = refus métier (RefusApi : message et SSCC en cause).
public static class ReponsesAtelier
{
    public static async Task<T> LireAsync<T>(HttpResponseMessage reponse, CancellationToken ct)
    {
        switch (reponse.StatusCode)
        {
            case HttpStatusCode.Unauthorized:
                throw new SessionAtelierExpireeException();
            case HttpStatusCode.Forbidden:
                var texte = await reponse.Content.ReadAsStringAsync(ct);
                throw new AccesAtelierRefuseException(string.IsNullOrWhiteSpace(texte) ? "Accès refusé." : texte);
            case HttpStatusCode.BadRequest:
                RefusApi? refus = null;
                try { refus = await reponse.Content.ReadFromJsonAsync<RefusApi>(ct); }
                catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException) { }
                throw new RefusAtelierException(refus?.Message is { Length: > 0 } m ? m : "Demande refusée par le serveur.", refus?.Sscc ?? "");
        }
        reponse.EnsureSuccessStatusCode();
        return await reponse.Content.ReadFromJsonAsync<T>(ct)
               ?? throw new InvalidOperationException("Réponse vide de l'API de l'atelier.");
    }
}
