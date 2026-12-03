namespace NetPrint.Socle.Session;

// =====================================================================
// Poste d'atelier (tablette des sorties de fabrication, décision de Julien du 03/12/2026) : une session ouverte par la
// connexion de l'atelier (SessionNetPrint, claim « poste » = « atelier ») n'a accès qu'aux adresses de son module.
// Le refus est fait par le serveur (RestrictionAtelier de NetPrint.Web), jamais par l'écran : masquer un menu ne protège rien.
//   - autorisé : les préfixes du module (écrans /atelier, son API, sa connexion), les fichiers du client WebAssembly
//     (/_framework, /_content) et les fichiers statiques de la charte (.css, .js, images, polices) ;
//   - refusé : tout le reste, en particulier les autres API, les jetons d'écran (/j/…) et le circuit Blazor Server (/_blazor),
//     donc tous les écrans du PC ;
//   - sauf la connexion du bureau (/connexion et son envoi) : un profil qui se connecte au bureau remplace la session de
//     l'atelier par une session normale, avec ses droits habituels (Julien, 03/12 : un profil au bureau, un autre en atelier).
// Les adresses « /api/j/<jeton> » sont déchiffrées avant ce contrôle (AdressesProtegeesWeb) : c'est l'adresse claire qui est jugée.
// =====================================================================
public static class PosteAtelier
{
    public const string Valeur = "atelier";

    private static readonly string[] FichiersStatiques = [".css", ".js", ".mjs", ".png", ".svg", ".ico", ".woff", ".woff2"];

    public static bool Autorise(string chemin, IEnumerable<string> prefixesModule)
    {
        var c = "/" + chemin.Split('?', '#')[0].Trim('/');
        if (prefixesModule.Any(p => Prefixe(c, p))) return true;
        if (c.Equals("/connexion", StringComparison.OrdinalIgnoreCase) || c.Equals("/compte/connexion", StringComparison.OrdinalIgnoreCase))
            return true;
        if (Prefixe(c, "/_framework") || Prefixe(c, "/_content")) return true;
        if (Prefixe(c, "/api") || Prefixe(c, "/_blazor") || Prefixe(c, "/j") || Prefixe(c, "/compte")) return false;
        return FichiersStatiques.Any(e => c.EndsWith(e, StringComparison.OrdinalIgnoreCase));
    }

    private static bool Prefixe(string chemin, string prefixe)
    {
        var p = "/" + prefixe.Trim('/');
        return chemin.Equals(p, StringComparison.OrdinalIgnoreCase) || chemin.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase);
    }
}
