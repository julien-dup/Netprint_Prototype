using NetPrint.Noyau.Tiers;
using NetPrint.Socle;

namespace NetPrint.Modules.Ventes.Ecrans.Clients;

// Critères et liste des clients conservés pendant la session (retour de la fiche)
public sealed class EtatListeClients
{
    public CriteresTiers Criteres { get; set; } = new();
    public ResultatRecherche<TiersResume>? Resultat { get; set; }
    public bool PlusDeCriteres { get; set; }
}
