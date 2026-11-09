using System.Reflection;

namespace NetPrint.Socle.Modules;

// Chaque module se déclare avec une DescriptionModule (dans son AddModuleXxx) :
//   - NetPrint.Web s'en sert pour trouver les écrans du module (Assemblage) et construire le menu et l'accueil ;
//   - Ordre = ordre d'affichage dans son domaine (ordre du flux : devis → commande → livraison → facture) ;
//   - Domaine = bande de l'accueil et groupe du menu (DomainesModule.Ventes, .Logistique, .Facturation ; vide = « Autres ») ;
//   - Icone = clé d'une icône au trait de NetPrint.Web (IconesTrait, ex. « file-text ») ; plus d'emoji (lot unslop, 09/11/2026) ;
public sealed record DescriptionModule(
    string Code,
    string Nom,
    string Url,
    string Icone,
    int Ordre,
    Assembly Assemblage,
    string Description = "",
    string Domaine = "");
