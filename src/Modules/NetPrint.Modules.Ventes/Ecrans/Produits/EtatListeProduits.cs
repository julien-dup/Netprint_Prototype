using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;

namespace NetPrint.Modules.Ventes.Ecrans.Produits;

// Critères et liste des produits conservés pendant la session (retour de la fiche)
public sealed class EtatListeProduits
{
    public CriteresProduits Criteres { get; set; } = new();
    public ResultatRecherche<ProduitResume>? Resultat { get; set; }
    public bool PlusDeCriteres { get; set; }
}
