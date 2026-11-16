using NetPrint.Modules.Production.Services;
using NetPrint.Socle;

namespace NetPrint.Modules.Production.Ecrans.Dossiers;

// Critères et liste des dossiers de fabrication conservés pendant la session (retour de la fiche à la liste)
public sealed class EtatListeDossiers
{
    public CriteresDossiers Criteres { get; set; } = new();
    public ResultatRecherche<DossierResume>? Resultat { get; set; }
}
