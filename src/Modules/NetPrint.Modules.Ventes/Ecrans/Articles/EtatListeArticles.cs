using NetPrint.Noyau.Articles;
using NetPrint.Socle;

namespace NetPrint.Modules.Ventes.Ecrans.Articles;

// Critères et liste des articles conservés pendant la session (retour de la fiche)
public sealed class EtatListeArticles
{
    public CriteresRechercheArticles Criteres { get; set; } = new();
    public ResultatRecherche<ArticleResume>? Resultat { get; set; }
    public bool PlusDeCriteres { get; set; }
}
