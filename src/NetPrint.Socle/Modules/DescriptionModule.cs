using System.Reflection;
using NetPrint.Socle.Droits;

namespace NetPrint.Socle.Modules;

// Chaque module se déclare avec une DescriptionModule (dans son AddModuleXxx) :
//   - NetPrint.Web s'en sert pour trouver les écrans du module (Assemblage) et construire le menu et l'accueil ;
//   - Ordre = ordre d'affichage dans son domaine (ordre du flux : devis → commande → livraison → facture) ;
//   - Domaine = bande de l'accueil et groupe du menu (DomainesModule.Ventes, .Logistique, .Facturation ; vide = « Autres ») ;
//   - Programme = programme(s) PRT000P1 du module, séparés par des virgules (ex. « DEV100,PCCONSDEVI » : le programme
//     5250 et l'application WinDev remplacée) : option Total à « ** » pour le profil sur l'un d'eux = module masqué
//     (menu, accueil, recherche) et refusé (écrans et API) (règle 7, 27/11) ; vide = pas de contrôle (exception
//     justifiée dans tests/NetPrint.Architecture.Tests/ReglesAdresses.cs) ;
//   - DroitAcces, Droits = module converti au service unique de droits : code du droit d'accès et droits déclarés ;
//     Programme reste alors vide ;
//   - Icone = clé d'une icône au trait de NetPrint.Web (IconesTrait, ex. « file-text ») ; plus d'emoji (lot unslop, 09/11/2026) ;
public sealed record DescriptionModule(
    string Code,
    string Nom,
    string Url,
    string Icone,
    int Ordre,
    Assembly Assemblage,
    string Description = "",
    string Domaine = "",
    string Programme = "",
    string DroitAcces = "",
    IReadOnlyList<Droit>? Droits = null)
{
    // Droits déclarés par le module (service unique de droits) ; vide pour un module non converti
    public IReadOnlyList<Droit> DroitsDeclares => Droits ?? [];

    public IReadOnlyList<string> Programmes =>
        Programme.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // Module d'une adresse claire (« /ventes/devis/14119/… ») : celui dont l'URL préfixe l'adresse (la plus longue),
    // sinon le premier du même premier segment (« /ventes/offres/envoi » → Devis) ; null hors module
    public static DescriptionModule? DeLAdresse(IEnumerable<DescriptionModule> modules, string adresse)
    {
        var chemin = "/" + adresse.Split('?', '#')[0].Trim('/');
        static bool Prefixe(string chemin, string url) =>
            chemin.Equals(url, StringComparison.OrdinalIgnoreCase) || chemin.StartsWith(url + "/", StringComparison.OrdinalIgnoreCase);
        var liste = modules.ToList();
        return liste.Where(m => Prefixe(chemin, "/" + m.Url.Trim('/'))).MaxBy(m => m.Url.Length)
            ?? liste.FirstOrDefault(m => Prefixe(chemin, "/" + m.Url.Trim('/').Split('/')[0]));
    }
}
