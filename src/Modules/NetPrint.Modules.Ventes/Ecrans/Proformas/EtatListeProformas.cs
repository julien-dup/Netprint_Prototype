using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;

namespace NetPrint.Modules.Ventes.Ecrans.Proformas;

// Critères et liste des proformas conservés pendant la session (retour de la fiche)
public sealed class EtatListeProformas
{
    public CriteresProformas Criteres { get; set; } = new();
    public ResultatRecherche<ProformaResume>? Resultat { get; set; }
}
