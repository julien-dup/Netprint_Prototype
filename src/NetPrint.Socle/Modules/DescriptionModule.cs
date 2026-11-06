using System.Reflection;

namespace NetPrint.Socle.Modules;

// Chaque module se déclare avec une DescriptionModule (dans son AddModuleXxx) :
//   - NetPrint.Web s'en sert pour trouver les écrans du module (Assemblage) et construire le menu et l'accueil ;
//   - Ordre = ordre d'affichage dans son domaine (ordre du flux : devis → commande → livraison → facture) ;
//   - Domaine = bande de l'accueil et groupe du menu (DomainesModule.Ventes, .Logistique, .Facturation ; vide = « Autres ») ;
public sealed record DescriptionModule(
    string Code,
    string Nom,
    string Url,
    string Icone,
    int Ordre,
    Assembly Assemblage,
    string Description = "",
    string Domaine = "");
