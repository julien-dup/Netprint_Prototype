namespace NetPrint.Socle.Modules;

// Bandeau « Modules ouverts » à gauche de chaque écran (lot Portail-a, 06/11/2026) : modules ouverts pendant la session
// (circuit Blazor : vidé à la déconnexion ou à la fermeture de l'onglet, rien en base), dans l'ordre d'ouverture,
// avec la dernière adresse vue dans chacun : un clic y revient (critères et liste conservés par les états de session des modules).
// Au-delà de Maximum, le module utilisé le moins récemment est retiré.
public sealed class ModulesOuverts
{
    public const int Maximum = 10;

    private readonly List<ModuleOuvert> liste = [];
    private long compteur;

    public IReadOnlyList<ModuleOuvert> Liste => liste;

    // Bandeau replié (icônes seules)
    public bool Replie { get; set; }

    // Adresse relative à la base du site (ex. « ventes/devis », « logistique/bl/1234 »)
    public void Ouvrir(DescriptionModule module, string adresse)
    {
        compteur++;
        var i = liste.FindIndex(o => o.Module.Code == module.Code);
        if (i >= 0)
        {
            liste[i] = liste[i] with { Adresse = adresse, Utilisation = compteur };
            return;
        }
        if (liste.Count >= Maximum) liste.Remove(liste.MinBy(o => o.Utilisation)!);
        liste.Add(new ModuleOuvert(module, adresse, compteur));
    }

    public void Fermer(string code) => liste.RemoveAll(o => o.Module.Code == code);
}

public sealed record ModuleOuvert(DescriptionModule Module, string Adresse, long Utilisation);
