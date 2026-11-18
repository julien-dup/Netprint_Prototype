namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Ligne de livraison d'un devis (D50001, sous-fichier DEV10003 de DEV100), modifiable dans l'onglet Livraison (lot S3b-1b).
// Rrn : n° d'enregistrement relatif dans D50001 (0 = ligne ajoutée par la saisie), la clé RSOC … RHYPO + DEPRIO n'étant
// pas unique. Les zones du port (unité, montants, poids) sont celles du dernier calcul (SPCLAD / SPCPOR).
// =====================================================================
public sealed class LivraisonDevis
{
    public long Rrn { get; set; }
    public int Priorite { get; set; }                   // DEPRIO : n° d'adresse du client (0 = adresse saisie)
    public decimal Quantite { get; set; }               // DEQTEL
    public string Departement { get; set; } = "";       // DEDEP
    public int Bareme { get; set; }                     // DEBART : 1, 2 ou 3
    public int Transporteur { get; set; }               // DETRSA
    public string FormeJuridique { get; set; } = "";    // DEFJ
    public string RaisonSociale { get; set; } = "";     // DERS
    public string Rue1 { get; set; } = "";              // DERUE1
    public string Rue2 { get; set; } = "";              // DERUE2
    public string CodePostal { get; set; } = "";        // DEPOST
    public string Ville { get; set; } = "";             // DEVILL
    public string Observation1 { get; set; } = "";      // DECOMM
    public string Observation2 { get; set; } = "";      // DECOM2
    public string Observation3 { get; set; } = "";      // DECOM3
    public string UnitePrix { get; set; } = "";         // DEUNPX
    public decimal MontantPort { get; set; }            // DEMTP1
    public decimal MontantPortMillePlus { get; set; }   // DEMTPM
    public decimal PoidsALivrer { get; set; }           // DEPDSL
    public decimal PoidsPayantPour { get; set; }        // DEPDPP
    public decimal? PortForce { get; set; }             // montant du port saisi (F13 de DEV100) ; null = barème ; non relu

    public LivraisonDevis Copie() => (LivraisonDevis)MemberwiseClone();

    // Données lues par le calcul du port
    public LivraisonPort Port() => new(Rrn, Priorite, Bareme, Departement, Transporteur, Quantite, PoidsALivrer, UnitePrix,
        MontantPort, MontantPortMillePlus, PoidsPayantPour, PortForce);

    // Zones dont le changement fait recalculer le port (SPCLAD : comparaison avec S3QTEL, S3BART, S3DPT, S3TRS)
    public bool CriteresPortDifferents(LivraisonDevis autre) =>
        Quantite != autre.Quantite || Bareme != autre.Bareme || Departement.Trim() != autre.Departement.Trim() || Transporteur != autre.Transporteur;

    // Ligne vide (SPCTL3 : ignorée par les contrôles)
    public bool Vide => RaisonSociale.Trim() == "" && Rue1.Trim() == "" && Ville.Trim() == "" && Departement.Trim() == "" && Bareme == 0;
}
