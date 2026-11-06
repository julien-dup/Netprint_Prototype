namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Adresses de livraison d'un devis (lot S3b-1c), port de DEV100 :
//   - SPCHAL : chargement des livraisons selon le type d'adresse (F adresse par défaut, R routeur, L carnet d'adresses,
//     C combiné, sinon adresse de facturation ; prospect : son adresse si un seul lieu) ;
//   - chargement du devis (lecture de D50001) : une livraison enregistrée sans adresse est complétée depuis le carnet
//     (n° d'adresse) ou depuis l'adresse de facturation du client ;
//   - SPSOR : à l'enregistrement, l'adresse d'une livraison identique à celle du carnet n'est pas écrite (seul son n°
//     est gardé) ; identique à l'adresse de facturation, ni l'adresse ni le département ne sont écrits.
// =====================================================================

// Adresse : carnet A500F (Ligne = ALNLIG), facturation AA0003, routeur PRT090F, prospect AX00F
public sealed record AdresseLivraison(int Ligne, string FormeJuridique, string RaisonSociale, string Rue1, string Rue2,
    string CodePostal, string Ville, int Bareme, string Departement, string Observation1 = "", string Observation2 = "",
    string Observation3 = "")
{
    public static readonly AdresseLivraison Vide = new(0, "", "", "", "", "", "", 0, "");

    // Comparaison de SPSOR : raison sociale, rues, code postal, ville
    public bool MemeAdresse(LivraisonDevis l) =>
        RaisonSociale.Trim() == l.RaisonSociale.Trim() && Rue1.Trim() == l.Rue1.Trim() && Rue2.Trim() == l.Rue2.Trim()
        && CodePostal.Trim() == l.CodePostal.Trim() && Ville.Trim() == l.Ville.Trim();
}

// Adresses du client (ou du prospect) du devis. AdresseDefaut : AA0003.CDNAL ; Routeur : AA0003.CNROUT.
public sealed record AdressesClient(bool Prospect, AdresseLivraison Facturation, int AdresseDefaut, int Routeur,
    AdresseLivraison? AdresseRouteur, IReadOnlyList<AdresseLivraison> Carnet)
{
    public static readonly AdressesClient Vide = new(false, AdresseLivraison.Vide, 0, 0, null, []);

    public AdresseLivraison? DuCarnet(int ligne) => Carnet.FirstOrDefault(a => a.Ligne == ligne);
}

public static class AdressesLivraison
{
    // SPCHAL : livraisons proposées pour le type d'adresse (les quantités 0 sont à saisir)
    public static List<LivraisonDevis> Charger(AdressesClient a, string typeAdresse, int lieux, decimal quantite, int transporteurDevis)
    {
        var lignes = new List<LivraisonDevis>();
        void Ajouter(AdresseLivraison ad, decimal qte, bool duCarnet) => lignes.Add(Livraison(ad, qte, duCarnet, transporteurDevis));
        var type = typeAdresse.Trim();

        if (a.Prospect)
        {
            if (lieux == 1) Ajouter(a.Facturation, quantite, false);
            return lignes;
        }
        if (lieux >= 1 && type == "L")
            foreach (var ad in a.Carnet) Ajouter(ad, 0, true);
        else if (type == "R" && a.Routeur > 0)
        {
            if (a.AdresseRouteur is { } r) Ajouter(r, quantite, false);
        }
        else if (type == "F" && a.AdresseDefaut > 0)
        {
            if (a.DuCarnet(a.AdresseDefaut) is { } d) Ajouter(d, quantite, true);
        }
        else if (lieux >= 1 && type == "C")
        {
            Ajouter(a.Facturation, 0, false);
            if (a.Routeur > 0 && a.AdresseRouteur is { } r) Ajouter(r, 0, false);
            foreach (var ad in a.Carnet) Ajouter(ad, 0, true);
        }
        else Ajouter(a.Facturation, quantite, false);
        return lignes;
    }

    private static LivraisonDevis Livraison(AdresseLivraison ad, decimal quantite, bool duCarnet, int transporteur) => new()
    {
        Priorite = duCarnet ? ad.Ligne % 1000 : 0,   // DEPRIO (3 chiffres) recouvre la fin de ALNLIG (4 chiffres)
        Quantite = quantite, Transporteur = transporteur,
        FormeJuridique = ad.FormeJuridique, RaisonSociale = ad.RaisonSociale, Rue1 = ad.Rue1, Rue2 = ad.Rue2,
        CodePostal = ad.CodePostal, Ville = ad.Ville, Bareme = ad.Bareme, Departement = ad.Departement,
        Observation1 = ad.Observation1, Observation2 = ad.Observation2, Observation3 = ad.Observation3,
    };

    // Lecture du devis : livraison enregistrée sans adresse (n° d'adresse du carnet, ou adresse de facturation)
    public static void Completer(LivraisonDevis l, AdressesClient a)
    {
        bool sansAdresse = l.RaisonSociale.Trim() == "" && l.Ville.Trim() == "" && l.CodePostal.Trim() == "";
        if (l.Priorite > 0 && sansAdresse)
        {
            if (a.DuCarnet(l.Priorite) is { } ad)
            {
                l.Priorite = ad.Ligne % 1000;
                l.FormeJuridique = ad.FormeJuridique; l.RaisonSociale = ad.RaisonSociale; l.Rue1 = ad.Rue1; l.Rue2 = ad.Rue2;
                l.CodePostal = ad.CodePostal; l.Ville = ad.Ville; l.Bareme = ad.Bareme; l.Departement = ad.Departement;
                l.Observation1 = ad.Observation1; l.Observation2 = ad.Observation2; l.Observation3 = ad.Observation3;
            }
            else l.Priorite = 0;
        }
        else if (!a.Prospect && l.Priorite == 0 && sansAdresse && l.Departement.Trim() == "")
        {
            var f = a.Facturation;
            l.FormeJuridique = f.FormeJuridique; l.RaisonSociale = f.RaisonSociale; l.Rue1 = f.Rue1; l.Rue2 = f.Rue2;
            l.CodePostal = f.CodePostal; l.Ville = f.Ville; l.Bareme = f.Bareme; l.Departement = f.Departement;
        }
    }

    // SPSOR : zones d'adresse (et département) à ne pas écrire
    public static (bool SansAdresse, bool SansDepartement) Reduire(LivraisonDevis l, AdressesClient a)
    {
        if (l.Priorite > 0) return (a.DuCarnet(l.Priorite) is { } ad && ad.MemeAdresse(l), false);
        var facturation = !a.Prospect && a.Facturation.MemeAdresse(l);
        return (facturation, facturation);
    }
}
