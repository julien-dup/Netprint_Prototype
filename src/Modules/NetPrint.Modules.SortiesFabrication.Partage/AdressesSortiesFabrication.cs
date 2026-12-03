namespace NetPrint.Modules.SortiesFabrication.Partage;

// Adresses du module, une seule source pour le serveur, le client WebAssembly et la règle d'isolation du poste d'atelier
// (RestrictionAtelier de NetPrint.Web). Les @page des écrans reprennent ces valeurs en dur (un @page ne lit pas une constante).
public static class AdressesSortiesFabrication
{
    // Écran du PC (mode serveur) : DescriptionModule.Url du module
    public const string EcranPc = "/fabrication/sorties";

    // API du module, appelée par les écrans de la tablette (et par le PC quand un écran est partagé)
    public const string Api = "/api/fabrication/sorties";
    public const string Session = Api + "/session";

    // Lien donné au client pour ses tablettes : « /atelier?societe=8 » (redirigé vers la connexion ou la saisie)
    public const string Atelier = "/atelier";

    // Connexion de l'opérateur (page statique de NetPrint.Web) et ses formulaires postés
    public const string ConnexionAtelier = "/atelier/connexion";
    public const string CompteAtelier = "/compte/atelier";

    // Saisie des sorties sur la tablette (WebAssembly)
    public const string EcranAtelier = "/atelier/sorties-fabrication";

    // Seules adresses servies à une session d'atelier (avec les fichiers du client et de la charte : PosteAtelier du Socle)
    public static readonly IReadOnlyList<string> PrefixesAtelier = [Atelier, Api, CompteAtelier];
}
