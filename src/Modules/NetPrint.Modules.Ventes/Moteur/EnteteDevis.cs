using System.Globalization;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// En-tête du devis (lot S3b-2) : écran 1 de DEV100 (DEV10001) et ses contrôles, valeurs par défaut d'une copie
// (SPCHCO puis traitement de l'écran 0), taux de commission du pied (W5TCO de FPIED).
// Catégorie, sous-catégorie et chemin de façonnage sont saisis sur l'écran 0, protégé en modification (*IN93) :
// ils ne sont pas modifiables ici.
// =====================================================================

// Représentant actif (B000L1 : ITAG à blanc) : taux de commission ITXCOM, coefficient ICOEF
public sealed record RepresentantDevis(int Id, string Nom, decimal TauxCommission, decimal Coefficient);

// Référentiel de l'en-tête : représentants actifs, fabricants (AI00L2 : ACFAB = 'O', par initiales), normes (NOR010F)
public sealed record ReferentielEntete(IReadOnlyDictionary<int, RepresentantDevis> Representants,
    IReadOnlyDictionary<string, string> Fabricants, IReadOnlyDictionary<string, string> Normes)
{
    // Lot S5c : enseignes (PRT320F) si la société est gérée par enseigne (AA0007.SOP03 = O, *IN49) ; null sinon
    public IReadOnlyDictionary<string, string>? Enseignes { get; init; }

    public static readonly ReferentielEntete Vide = new(new Dictionary<int, RepresentantDevis>(),
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
}

// Interlocuteur du client ou du prospect (PRT051L3 : CNTAG différent de '*', par n° d'ordre) ; OffreParDefaut = CNOFFRED
public sealed record ContactClient(int Ligne, string Nom, bool OffreParDefaut);

// Valeurs de la fiche client (AA0003 : CREPRE, CTXCO, CINAT, CDOPT4) ou prospect (AX00F : DREPR, DINAT)
public sealed record DefautsEnteteClient(bool Prospect, int Representant, decimal TauxCommission, string Fabricant, string QuantiteJuste)
{
    public static readonly DefautsEnteteClient Vide = new(false, 0, 0, "", "");
}

// Étude d'imposition (ETU010E) : null = inconnue
// Recette du 13/11 : étude du client proposée par la recherche du n° d'étude (ETU010E)
public sealed record EtudeTrouvee(int Numero, DateTime? Creation, string Designation, int Dossier, bool Soldee)
{
    public bool Utilisable => new EtudeDevis(Dossier, Soldee ? "O" : "").Utilisable;   // contrôle 2500
}

public sealed record EtudeDevis(int Dossier, string Soldee)
{
    public bool Utilisable => Dossier == 0 && Soldee.Trim() != "O";
}

// Zones de l'écran 1 (D5000F)
public sealed record EtatEntete(
    string Designation1, string Designation2, int DateDemande, string QuantiteJuste, int Etude,
    string Contact, string Norme, string RefImprime, int AdresseOffre, int Representant, decimal TauxCommission,
    string Fabricant, decimal LargeurFini, decimal HauteurFini, decimal Cote3, string CodeHauteur,
    decimal LargeurOuvert, decimal HauteurOuvert, int Cahiers, int Carbones, int LiassesParCarnet,
    string TypePli, decimal NbPli, int CarollGauche, string CarollGaucheOn, int CarollDroite, string CarollDroiteOn,
    int Gache, string SensEnroulement, string Enseigne = "",
    // Recette du 19/11 (Dennis) : zones du façonnage (tableau des rubriques de l'élément 32 dans DEV100) : cahiers à assembler
    // (DENRCA, libellé TPLBCA du type de produit, « cadence chaîne » chez GRAPHIDECOR ; critère CA, précalculs NCA / NCC) et
    // emballage par (DEEMBP : base « unités de conditionnement » CCCOND, critère UC)
    int CahiersAssembler = 0, int EmballagePar = 0)
{
    private static string S(string? v) => (v ?? "").Trim();

    public static EtatEntete De(Devis d) => new(
        S(d.Designation), S(d.Designation2), DateEnNombre(d.DateDemande), S(d.Option1).ToUpperInvariant(), d.etude,
        S(d.ContactNom), S(d.norme?.code).ToUpperInvariant(), S(d.refImprime), d.AdresseOffre, d.representant?.Id ?? 0, d.TauxCommRep,
        S(d.InitialeAgentTech).ToUpperInvariant(), d.formatFini?.Largeur ?? 0, d.formatFini?.Hauteur ?? 0, d.formatFini?.Cote3 ?? 0,
        S(d.CodeHauteur).ToUpperInvariant(), d.formatOuvert?.Largeur ?? 0, d.formatOuvert?.Hauteur ?? 0,
        d.NombreCahiers, d.NombreCarbones, d.LiasseParCarnet, S(d.TypePli).ToUpperInvariant(), d.NbPli,
        d.CarollGauche, S(d.CarollGaucheDT).ToUpperInvariant(), d.CarollDroite, S(d.CarollDroiteDT).ToUpperInvariant(),
        d.GacheVariable, S(d.sensEnroulement), S(d.Option4).ToUpperInvariant(), d.NbCahierAssembler, d.EmballagePar);

    public void Appliquer(Devis d)
    {
        d.Designation = Designation1; d.Designation2 = Designation2;
        d.DateDemande = NombreEnDate(DateDemande) ?? DateTime.MinValue;
        d.Option1 = QuantiteJuste; d.quantiteJuste = QuantiteJuste == "O";
        d.etude = Etude;
        d.ContactNom = Contact; d.contact = new Contact(Contact);
        d.norme ??= new Norme();
        d.norme.code = Norme; d.norme.nom = Norme;
        d.refImprime = RefImprime; d.AdresseOffre = AdresseOffre;
        if (d.representant is null || d.representant.Id != Representant) d.representant = new Representant(Representant, "");
        d.TauxCommRep = TauxCommission;
        d.InitialeAgentTech = Fabricant;
        d.formatFini ??= new FormatFini(0, 0);
        d.formatFini.Largeur = LargeurFini; d.formatFini.Hauteur = HauteurFini; d.formatFini.Cote3 = Cote3;
        d.CodeHauteur = CodeHauteur;
        d.formatOuvert ??= new FormatFini(0, 0);
        d.formatOuvert.Largeur = LargeurOuvert; d.formatOuvert.Hauteur = HauteurOuvert;
        d.NombreCahiers = Cahiers; d.NombreCarbones = Carbones; d.LiasseParCarnet = LiassesParCarnet;
        d.TypePli = TypePli; d.NbPli = NbPli;
        d.CarollGauche = CarollGauche; d.CarollGaucheDT = CarollGaucheOn; d.CarollDroite = CarollDroite; d.CarollDroiteDT = CarollDroiteOn;
        d.GacheVariable = Gache; d.sensEnroulement = SensEnroulement;
        d.Option4 = Enseigne;
        d.NbCahierAssembler = CahiersAssembler; d.EmballagePar = EmballagePar;
    }

    // Nombre de zones différentes (compteur de modifications de la page)
    public int Differences(EtatEntete o) =>
        typeof(EtatEntete).GetProperties().Count(p => !Equals(p.GetValue(this), p.GetValue(o)));

    // Zones de l'en-tête lues par les précalculs (E1LRFF, E1HAFF, E13CFF : format ; NFC, NLC, NCA) : leur modification fait
    // recalculer les précalculs de tous les éléments
    public bool PrecalculsAModifier(EtatEntete o) =>
        LargeurFini != o.LargeurFini || HauteurFini != o.HauteurFini || Cote3 != o.Cote3
        || Cahiers != o.Cahiers || Carbones != o.Carbones || LiassesParCarnet != o.LiassesParCarnet
        || CahiersAssembler != o.CahiersAssembler;

    public static int DateEnNombre(DateTime d) => d.Year is > 1 and <= 9999 ? d.Year * 10000 + d.Month * 100 + d.Day : 0;

    public static DateTime? NombreEnDate(int n) =>
        n > 0 && DateTime.TryParseExact(n.ToString("00000000"), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}

public static class EnteteDevis
{
    // W5TCO de FPIED (méthodes A et F) : ICOEF / 100 tronqué à 4 décimales, × DETXRP arrondi à 4 décimales ; F5TCO = W5TCO × 100
    // (DETCO, 4,2)
    public static decimal TauxCommissionPied(decimal coefficient, decimal tauxRepresentant)
    {
        var w5tco = CalculDev100.T(coefficient / 100m, 4);
        w5tco = CalculDev100.H(w5tco * tauxRepresentant, 4);
        return CalculDev100.T(w5tco * 100m, 2);
    }

    // Copie (SPCHCO puis écran 0 de DEV100) : représentant et commission, fabricant, interlocuteur, adresse d'offre et
    // quantité juste repris de la fiche client ou prospect. fabricantProfil : initiales du profil (AI00F) si SOP13 = 2 ou 3.
    // Lot S5i : autreTiers (copie vers un autre client / prospect) : interlocuteur du devis source effacé (FCHCO) ;
    // devisType : fabricant = initiales du profil (FCHCO, AI00F)
    public static EtatEntete DefautsCopie(EtatEntete e, DefautsEnteteClient c, IReadOnlyList<ContactClient> contacts,
        ReferentielEntete r, string methode, string sop13, string? fabricantProfil, int? representantImpose = null,
        bool autreTiers = false, bool devisType = false)
    {
        var representant = c.Representant;
        var taux = c.Prospect ? 0 : c.TauxCommission;
        // Méthode A ou F et commission nulle : taux du représentant (ITXCOM)
        if (methode is "A" or "F" && taux == 0 && r.Representants.TryGetValue(representant, out var rep)) taux = rep.TauxCommission;
        // Lot S5c : profil limité à son représentant (B000F.ILIMIT = O) : il remplace celui de la fiche, avec son taux (ITXCOM)
        if (representantImpose is { } ri && ri != representant)
        {
            representant = ri;
            taux = r.Representants.TryGetValue(ri, out var imp) ? imp.TauxCommission : 0;
        }
        var fabricant = devisType || sop13 is "2" or "3" ? (fabricantProfil ?? "").Trim() : c.Fabricant.Trim();
        // Interlocuteur : celui du devis source (même client), remplacé par le premier contact « envoi d'offre par défaut »
        var contact = autreTiers || devisType ? "" : e.Contact;
        if (contacts.FirstOrDefault(x => x.OffreParDefaut) is { } defaut) contact = defaut.Nom;
        return e with
        {
            Representant = representant, TauxCommission = taux, Fabricant = fabricant.ToUpperInvariant(), Contact = contact,
            AdresseOffre = 0, QuantiteJuste = c.Prospect ? e.QuantiteJuste : c.QuantiteJuste.Trim().ToUpperInvariant(),
        };
    }

    // Contrôles de l'écran 1 de DEV100, dans son ordre (n° d'anomalie entre parenthèses)
    // etude : état de l'étude saisie (null = inconnue) ; elements : nombre d'éléments saisis (CTR)
    public static List<string> Controler(EtatEntete e, int quantite, TypeProduit? tp, bool devisType, ReferentielEntete r,
        AdressesClient adresses, EtudeDevis? etude, int elements, string typeProduit, bool forcerElements,
        int? representantImpose = null, bool avecFaconnage = false)
    {
        var erreurs = new List<string>();
        if (quantite <= 0) erreurs.Add("Quantité devisée obligatoire (528)");
        if (e.Designation1 == "") erreurs.Add("Désignation obligatoire (1005)");
        if (e.QuantiteJuste is not ("O" or "N")) erreurs.Add("Quantité juste : O ou N (60)");
        if (e.Etude != 0 && etude is not { Utilisable: true })
            erreurs.Add(etude is null ? $"Étude {e.Etude} inconnue (2500)" : $"Étude {e.Etude} déjà passée en dossier ou soldée (2500)");
        if (e.DateDemande != 0 && EtatEntete.NombreEnDate(e.DateDemande) is null) erreurs.Add("Date de demande invalide (2)");
        if (e.Norme != "" && !r.Normes.ContainsKey(e.Norme)) erreurs.Add($"Norme {e.Norme} inconnue (2405)");
        if (!devisType)
        {
            if (e.Representant == 0 && e.TauxCommission != 0) erreurs.Add("Représentant obligatoire avec un taux de commission (535)");
            else if (!r.Representants.ContainsKey(e.Representant)) erreurs.Add($"Représentant {e.Representant} inconnu ou inactif (1085)");
            // Lot S5c : profil limité à son représentant
            if (representantImpose is { } ri && e.Representant != ri) erreurs.Add($"Votre profil ne peut faire des devis que pour le représentant {ri}");
        }
        if (!r.Fabricants.ContainsKey(e.Fabricant)) erreurs.Add(e.Fabricant == "" ? "Fabricant obligatoire (520)" : $"Fabricant {e.Fabricant} inconnu (520)");
        if (e.LargeurFini == 0) erreurs.Add("Largeur du format fini obligatoire (525)");
        if (e.HauteurFini == 0) erreurs.Add("Hauteur du format fini obligatoire (526)");
        if (tp?.AfficheCodeHauteur == true && e.CodeHauteur is not ("P" or "M")) erreurs.Add("Hauteur en millimètres (M) ou en pouces (P) (527)");
        if (e.LargeurOuvert > 0 && e.HauteurOuvert == 0 || e.HauteurOuvert > 0 && e.LargeurOuvert == 0)
            erreurs.Add("Format ouvert : largeur et hauteur obligatoires (570)");
        else if (e.LargeurOuvert > 0 && e.HauteurOuvert > 0
                 && (e.LargeurOuvert < e.LargeurFini && e.LargeurOuvert < e.HauteurFini
                     || e.HauteurOuvert < e.LargeurFini && e.HauteurOuvert < e.HauteurFini
                     || e.LargeurFini * e.HauteurFini != 0 && e.HauteurOuvert * e.LargeurOuvert / (e.LargeurFini * e.HauteurFini) < 1))
            erreurs.Add("Format ouvert plus petit que le format fini (571)");
        if (tp?.AfficheGacheVariable == true && e.Gache == 0) erreurs.Add("Gâche au tirage obligatoire (52)");
        if (tp?.AfficheNombreCahier == true && e.Cahiers == 0) erreurs.Add($"{Libelle(tp.libelleElements, "Nombre d'éléments")} obligatoire (541)");
        if (tp?.AfficheExemplairePli == true)
        {
            if (e.TypePli is not ("E" or "P")) erreurs.Add("Exemplaire (E) ou pli (P) (530)");
            if (e.NbPli == 0) erreurs.Add("Nombre d'exemplaires au pli obligatoire (531)");
        }
        if (tp?.AfficheLiassesCarnet == true && e.LiassesParCarnet == 0) erreurs.Add($"{Libelle(tp.libelleLiasses, "Nombre de liasses par carnet")} obligatoire (1559)");
        if (tp?.AfficheCaroll == true)
        {
            if (e.CarollGaucheOn is not ("" or "O" or "N")) erreurs.Add("Bande CAROLL gauche : O ou N (543)");
            if (e.CarollDroiteOn is not ("" or "O" or "N")) erreurs.Add("Bande CAROLL droite : O ou N (546)");
        }
        if (e.SensEnroulement != "" && (e.SensEnroulement.Length != 1 || e.SensEnroulement[0] is < '1' or > '8'))
            erreurs.Add("Sens d'enroulement : 1 à 8 (071)");
        if (e.AdresseOffre != 0 && adresses.DuCarnet(e.AdresseOffre) is null) erreurs.Add($"Adresse d'offre n° {e.AdresseOffre} inconnue (0007)");
        // Lot S5c : enseigne (écran 2, *IN49) contrôlée dans PRT320F si elle est renseignée
        if (r.Enseignes is { } ens && e.Enseigne != "" && !ens.ContainsKey(e.Enseigne)) erreurs.Add($"Enseigne {e.Enseigne} inexistante (1450)");
        // Recette du 19/11 : façonnage (*IN38) avec la zone des cahiers à assembler affichée (pas *IN88) : obligatoire
        // (DEV100 l. 7514-7520, anomalie 54 à la validation du tableau des rubriques du façonnage)
        if (avecFaconnage && tp?.AfficheCahiersAssembler != false && e.CahiersAssembler == 0)
            erreurs.Add($"Façonnage : {LibelleCahiersAssembler(tp)} obligatoire (54)");

        // Contrôle de groupe de l'écran 4 : nombre d'éléments saisis = cahiers + carbones (× liasses par carnet) ; F19 le force
        if (!forcerElements && tp?.SansControleElements != true)
        {
            var attendus = e.Cahiers + e.Carbones;
            if (e.LiassesParCarnet > 1) attendus *= e.LiassesParCarnet;
            if (elements > attendus && typeProduit.Trim() != "3")
                erreurs.Add($"{elements} éléments saisis pour {attendus} indiqué(s) dans l'en-tête : supprimez un élément ou forcez le contrôle (1680)");
            else if (elements < attendus)
                erreurs.Add($"{elements} éléments saisis pour {attendus} indiqué(s) dans l'en-tête : ajoutez un élément ou forcez le contrôle (1681)");
        }
        return erreurs;
    }

    public static string LibelleCahiersAssembler(TypeProduit? tp) => Libelle(tp?.libelleCahiersAssembler, "Cahiers à assembler");

    private static string Libelle(string? libelle, string defaut) => string.IsNullOrWhiteSpace(libelle) ? defaut : libelle.Trim();
}
