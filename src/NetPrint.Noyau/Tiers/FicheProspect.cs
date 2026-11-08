namespace NetPrint.Noyau.Tiers;

// =====================================================================
// Fiche d'identité d'un prospect (FEN_SaisieProspect, en lecture) : AX00F, libellés des codes (AA00081, B000F, AI00F,
// B200F). Un prospect devenu client garde son compte (DCPTG / DCPTA) et la date du passage (DDATE, JJMMAAAA).
// =====================================================================
public sealed record FicheProspect(
    int Numero, string Nom, string MotDirecteur, string FormeJuridique, string Rue1, string Rue2, string CodePostal, string Ville,
    CodeTiers Pays, CodeTiers Departement, string Telephone, string Telecopie, string Email, string Siren, string Siret,
    string TvaIntracommunautaire, string Ape, CodeTiers ModeReglement, int DelaiReglement, int JourReglement, int Arrete,
    CodeTiers Representant, CodeTiers Fabricant, CodeTiers Stat1, CodeTiers Stat2, CodeTiers Stat3, CodeTiers Nature,
    CodeTiers Transporteur, string Qualite, string Langue, int DecouvertMaison, int DecouvertSfac, bool AssureSfac,
    DateOnly? Creation, DateOnly? Ouverture, DateOnly? Fermeture, int NombreDevis, string Observation, string Concurrence,
    int Effectif, int Budget, CodeTiers? Client, DateOnly? PassageClient, bool Supprime,
    bool ClientAccessible = true);   // le client issu du prospect entre dans le périmètre du représentant de l'utilisateur
