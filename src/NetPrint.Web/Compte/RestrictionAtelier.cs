using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Socle.Session;

namespace NetPrint.Web.Compte;

// =====================================================================
// Isolation de la tablette d'atelier, côté serveur (décision de Julien du 03/12/2026) :
//   - « /atelier » (le lien donné au client, ex. /atelier?societe=8) : vers la saisie si un opérateur est connecté sur la
//     tablette, sinon vers sa page de connexion (la société suit) ;
//   - session d'atelier (claim « poste » = « atelier ») : seules les adresses du module sont servies (PosteAtelier.Autorise) ;
//     une autre API ou un envoi de formulaire : 403 ; un autre écran : retour à la saisie. Le circuit Blazor Server
//     (/_blazor) est refusé : aucun écran du PC ne peut tourner pour cette session.
// Program.cs : après UseAdressesProtegees (l'adresse « /api/j/<jeton> » y est déjà déchiffrée), avant UseAuthorization.
// =====================================================================
public static class RestrictionAtelier
{
    public static WebApplication UseRestrictionAtelier(this WebApplication app)
    {
        app.Use(async (http, suite) =>
        {
            var chemin = http.Request.Path.Value ?? "/";
            var atelier = http.User.EstPosteAtelier();

            if (HttpMethods.IsGet(http.Request.Method)
                && chemin.TrimEnd('/').Equals(AdressesAtelier.Atelier, StringComparison.OrdinalIgnoreCase))
            {
                var cible = atelier
                    ? AdressesAtelier.Menu
                    : AdressesAtelier.ConnexionAtelier + http.Request.QueryString.Value;
                http.Response.Redirect(http.Request.PathBase + cible);
                return;
            }

            if (!atelier || PosteAtelier.Autorise(chemin, AdressesAtelier.PrefixesAtelier))
            {
                await suite(http);
                return;
            }

            if (chemin.StartsWith("/api", StringComparison.OrdinalIgnoreCase) || !HttpMethods.IsGet(http.Request.Method))
            {
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                http.Response.ContentType = "text/plain; charset=utf-8";
                await http.Response.WriteAsync("Poste d'atelier : seules les fonctions de la tablette sont accessibles.");
                return;
            }
            http.Response.Redirect(http.Request.PathBase + AdressesAtelier.Menu);
        });
        return app;
    }
}
