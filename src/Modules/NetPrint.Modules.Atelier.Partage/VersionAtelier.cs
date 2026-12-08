namespace NetPrint.Modules.Atelier.Partage;

// Une version de tablette SSCC (docs/atelier/conception-tablettes-sscc.md § 2 et § 6.4) : code (valeur du paramètre
// ATELIER / VERSIONS de la société : PPG, GRAPHIDECOR, CFP, STOCKSARTICLES, PET, PALETTE), libellé affiché sur l'écran de
// choix, famille (code de la famille qui porte ses écrans et ses opérations), adresse de son menu, fonctions du menu.
public sealed record VersionAtelier(
    string Code,
    string Libelle,
    string Famille,
    string AdresseMenu,
    IReadOnlyList<FonctionAtelier> Fonctions)
{
    // Boutons du menu pour un opérateur : ceux de ses droits, sauf les masqués
    public IEnumerable<FonctionAtelier> Visibles(IReadOnlyCollection<string> droits) =>
        Fonctions.Where(f => !f.Masquee && droits.Contains(f.Droit));
}
