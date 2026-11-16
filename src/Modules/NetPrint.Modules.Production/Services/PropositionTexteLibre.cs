using System.Globalization;
using NetPrint.Noyau.Canevas;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Texte libre proposé à un dossier qui n'en a pas (DOS596 SPCRE, règles R3 / R4 de la fiche ; lot P4f). Fonctions pures : les
// données viennent de PropositionTexteLibreDb2, l'écran PageTexteLibre affiche la proposition sans rien écrire.
//   1. Texte libre du devis D50004 (coût « C », devis / version / hypothèse du dossier) s'il a une ligne non blanche ;
//   2. sinon canevas du chapitre 9 (ARC010F / ARC015F) : type de produit (AA0009.TTYPDT) + catégorie + sous-catégorie, puis
//      sous-catégorie à blanc, catégorie à blanc, type de produit à blanc (CANEVA : pas d'étape « catégorie seule » comme ARC105P).
//      Lignes décodées avec les 114 variables de SPZONE (« $ » longueur fixe, « £ » blancs de fin retirés : ALPHA / BETA) ; lignes
//      de type E mises de côté (10 au plus) puis répétées pour chaque élément à la ligne normale suivante ou en fin de canevas :
//      canevas B (brochure) : éléments consécutifs de même papier regroupés, pages = Σ pages × identiques (BROCHU) ;
//      canevas L (liasse) : une répétition par élément, pages de l'élément (LIASSE). Gras = ARDB ; $DIM ajoute une ligne avec le
//      second libellé du code couleur (OFR020F) à la même colonne (INSIM2, lignes E seulement comme le RPG).
// Écarts volontaires avec le RPG (anomalies de la fiche) :
//   - texte du devis entièrement blanc : ignoré, le canevas est proposé seul (le RPG gardait les lignes blanches, anomalie 6) ;
//   - $ELUS « Le tout » pour l'unité 999999999 (le RPG écrivait « Le Mille », anomalie 1) ;
//   - brochure : toutes les zones d'élément viennent du premier élément du groupe (le RPG lisait celles de l'élément suivant le
//     groupe, anomalie 7) ; coloris AB0031 rapprochés par n° de ligne d'élément (lus en parallèle, anomalie 8) ;
//   - client facturé ($CFJF… $CVLF) : celui du dossier s'il existe, sinon le client (le RPG les écrasait presque toujours par le
//     client, test d'un indicateur réutilisé) ; $DLMC : libellé de la machine de l'élément (le RPG lisait C800 avant les éléments) ;
//   - $FDOS / $FART : commande et article de la première ligne d'AB0020 (fichier déclaré mais jamais lu, anomalie 3) ;
//   - $EDOS « 85175/4 » et $EDEV « 47741/3 » (le RPG écrasait la barre : « 85175 4 », « 4774103 ») ;
//   - lignes E d'un canevas qui n'est ni B ni L ignorées (le RPG les accumulait jusqu'au plantage) ; au-delà de 10, ignorées ;
//   - codes d'élément hors lignes E : valeurs d'un élément vide (le RPG reprenait le dernier élément lu) ;
//   - canevas en français (langue à blanc) ; une valeur « $ » est coupée à sa longueur (le RPG laissait déborder la fin de la
//     zone si rien ne la recouvrait) ; pas de reste de la ligne précédente en fin de ligne (TXT2 jamais effacé).
// Formats (FCEDTANY) : dates JJ/MM/AA (semaine SS/AA), nombres sans séparateur de milliers, virgule décimale, zéro à blanc.
// =====================================================================

// Zone d'une variable (FIELD) et sa longueur (LEN) ; Ajustement : ALPHA (blancs de fin) ou BETA (cadrage à gauche) pour « £ »
internal enum Ajustement { Aucun, Alpha, Beta }

internal sealed record VariableTexte(string Zone, int Longueur, Ajustement Ajustement = Ajustement.Aucun);

internal sealed record AdresseTexte(string FormeJuridique = "", string Nom = "", string Rue1 = "", string Rue2 = "", string CodePostal = "",
    string Ville = "");

// Dossier (AB001) et ses tables liées, libellés déjà résolus
internal sealed record DossierTexte
{
    public int Numero { get; init; }
    public string Cle { get; init; } = "";
    public string TypeProduit { get; init; } = "";         // AA0009.TTYPDT de la catégorie
    public string Categorie { get; init; } = "";
    public string SousCategorie { get; init; } = "";
    public int CompteClient { get; init; }                 // RCLI
    public int CompteClientFacture { get; init; }          // CCLIF
    public AdresseTexte Client { get; init; } = new();
    public AdresseTexte? ClientFacture { get; init; }      // AA0003 de CGENF / CCLIF, null s'il n'existe pas
    public string LibellePays { get; init; } = "";         // table PY du pays du client
    public string Telephone { get; init; } = "";           // client, remplacé par celui du contact s'il est renseigné
    public string Fax { get; init; } = "";
    public string LibelleModeReglement { get; init; } = "";  // table RG du mode du client (CMODE)
    public int JoursEcheance { get; init; }                // CNBJOU
    public int JourLe { get; init; }                       // CJOULE
    public int Arrete { get; init; }                       // CARRET
    public string CodeCivilite { get; init; } = "";        // PRT051F.CNCIV du contact
    public string? LibelleCivilite { get; init; }          // table CI, null si absente
    public string Interlocuteur { get; init; } = "";       // CCNINT
    public DateOnly? DateDossier { get; init; }
    public DateOnly? DateCommandeClient { get; init; }
    public DateOnly? DateBat { get; init; }
    public DateOnly? DateLivraison { get; init; }
    public int SemaineLivraison { get; init; }             // CCDTSS
    public int AnneeSemaineLivraison { get; init; }        // CCDTSA
    public string InitialesFabricant { get; init; } = "";  // CCINAT
    public string NomFabricant { get; init; } = "";        // AI00F par initiales
    public string Profil { get; init; } = "";              // CCPROF
    public string NomProfil { get; init; } = "";
    public string Designation1 { get; init; } = "";
    public string Designation2 { get; init; } = "";
    public string Departement { get; init; } = "";         // EXP020.F4DEPT de la première adresse de livraison
    public decimal LargeurFormat { get; init; }            // CCLRFF
    public decimal HauteurFormat { get; init; }            // CCHAFF
    public string UniteHauteur { get; init; } = "";        // CCODHT : M = mm, sinon pouces
    public int Ncah { get; init; }                         // CCNCAH
    public int Ncar { get; init; }                         // CCNCAR
    public int ExemplairesLiasse { get; init; }            // CCNEXL
    public int CaroleGauche { get; init; }                 // CCCAGL
    public int CaroleDroite { get; init; }                 // CCCADL
    public string CaroleGaucheDetachable { get; init; } = "";  // CCCAGD
    public string CaroleDroiteDetachable { get; init; } = "";  // CCCADD
    public int Emballage { get; init; }                    // CCEMBP
    public int Representant { get; init; }                 // CCREP
    public string NomRepresentant { get; init; } = "";     // B000F.INOM
    public string NomExterneRepresentant { get; init; } = "";
    public string EmailRepresentant { get; init; } = "";
    public string TelephoneRepresentant { get; init; } = "";
    public string LibelleCategorie { get; init; } = "";
    public string LibelleSousCategorie1 { get; init; } = "";
    public string LibelleSousCategorie2 { get; init; } = "";
    public string ReferenceImprime { get; init; } = "";    // CCRFIM
    public string ReferenceCommande { get; init; } = "";   // CCREFC
    public int Modele { get; init; }                       // CCMODL
    public string Indice { get; init; } = "";              // CCINDC
    public int Devis { get; init; }
    public int Version { get; init; }
    public string Enlevement { get; init; } = "";          // CCECAL : E = enlèvement client
    public string Port { get; init; } = "";                // CCPORT : F, D, A
    public int NombreLivraisons { get; init; }             // CCNBLV
    public int NombreFractions { get; init; }              // CCNBFR
    public string TypeFacturation { get; init; } = "";     // CCFACT : 1 par livraison, 2 totalité
    public string Unite { get; init; } = "";               // CCUNIT
    public string LibelleUnite { get; init; } = "";        // table UV
    public long DiviseurUnite { get; init; }               // TNUM de l'unité
    public string MonnaieSociete { get; init; } = "";      // AA0007.SMON
    public string MonnaieCommande { get; init; } = "";     // CCMON
    public decimal PrixSociete { get; init; }              // CCPXVE
    public decimal PrixDevise { get; init; }               // CCPAVE
    public decimal PrixMilleSociete { get; init; }         // CCPXQS
    public decimal PrixMilleDevise { get; init; }          // CCPAQS
    public int Quantite { get; init; }                     // CCQTEC
    public IReadOnlyList<string> TexteTechnique { get; init; } = [];   // AB0011.CCTXT1-6
    public int CommandeArticle { get; init; }              // AB0020.LADOSC (première ligne)
    public string CleCommandeArticle { get; init; } = "";  // AB0020.LACLDC
    public string ArticleAFabriquer { get; init; } = "";   // AB0020.LAART
    // Zones lues pour l'ARC du dossier (ARC100, lot P8a) ; sans effet sur le texte libre (DOS596 ne les connaît pas)
    public int CompteGeneral { get; init; }                // RGEN
    public string TypeDossier { get; init; } = "";         // CCTYPC : 1 fabrication simple, 2 OF
    public bool Solde { get; init; }                       // CCTAGS non blanc
    public string Langue { get; init; } = "";              // AA0003.CDOP10 du client (canevas dans sa langue, puis en français)
    public string EmailClient { get; init; } = "";         // AA0003.CEMAIL
    public string EmailInterlocuteur { get; init; } = "";  // PRT051F.CNEMAI du contact du dossier
    public string ReferenceFournisseurClient { get; init; } = "";   // AA0003.CREFFO ($CRFF)
    public bool Cartons { get; init; }                     // CCOPT5 = O : vente en cartons de CCEMBP
    public decimal LargeurAPlat { get; init; }             // CCLRFA (format ouvert du dossier)
    public decimal HauteurAPlat { get; init; }             // CCHAFA
    public decimal TroisiemeCote { get; init; }            // CC3CFF
    public string Norme { get; init; } = "";               // CCNORM
    public string Enseigne { get; init; } = "";            // CCENSE
    public int AdresseArc { get; init; }                   // CCNAEA : adresse d'envoi de l'ARC (A500F.ALNLIG)
    public int DossierPrecedent { get; init; }             // CCDOSP
    public string ClePrecedente { get; init; } = "";       // CCCLEP
}

// Code couleur d'impression (AB0031) : libellé de la table CO et observation
internal sealed record ColorisTexte(string Code, string Libelle, string Observation);

// Élément du dossier (AB003 + coloris AB0031) et ses libellés (SPLIB)
internal sealed record ElementTexte
{
    public static readonly ElementTexte Vide = new();

    public int Ligne { get; init; }
    public string Designation { get; init; } = "";         // F3DESI
    public string Sens { get; init; } = "";                // F3SENS
    public string Sorte { get; init; } = "";
    public string SousSorte { get; init; } = "";
    public string Fourniture { get; init; } = "";          // F3FOUB
    public string BlancCouleur { get; init; } = "";        // F3BCK : B = blanc
    public int Grammage { get; init; }
    public string CouleurPapier { get; init; } = "";       // F3COUL
    public int CouleursRecto { get; init; }                // F3CRO
    public int CouleursVerso { get; init; }                // F3CVO
    public int LargeurPapier { get; init; }                // F3LRFP
    public int HauteurPapier { get; init; }                // F3HAFP
    public decimal LargeurOuvert { get; init; }            // F3LRFO
    public decimal HauteurOuvert { get; init; }            // F3HAFO
    public decimal LargeurAPlat { get; init; }             // F3LRFA (ARC100 : format ouvert du dossier s'il est à 0)
    public decimal HauteurAPlat { get; init; }             // F3HAFA
    public string Machine { get; init; } = "";             // F3SECP
    public string LibelleMachine { get; init; } = "";      // C800F.RSLB6
    public int Poses { get; init; }
    public int Identiques { get; init; }                   // F3IDEM
    public int Pages { get; init; }
    public string CodeCouleurRecto { get; init; } = "";    // F3CCR
    public string CodeCouleurVerso { get; init; } = "";    // F3CCV
    public string Depassant { get; init; } = "";           // F3DOUG : D = dépassant, sinon grecquage
    public string LibelleSorte { get; init; } = "";        // table SP
    public string LibelleSousSorte { get; init; } = "";    // AE0004.TLIB1
    public string LibelleSousSorteReduit { get; init; } = "";  // AE0004.TLIB12
    public string LibelleCouleurPapier { get; init; } = "";    // table KL (TLIBR)
    public string LibelleSens { get; init; } = "";         // table TO
    public string LibelleCodeCouleurRecto { get; init; } = "";  // table CQ
    public string LibelleCodeCouleurVerso { get; init; } = "";
    public string TexteCouleur1 { get; init; } = "";       // OFR020F.OLCLB1 (type de produit, puis « * »)
    public string TexteCouleur2 { get; init; } = "";       // OFR020F.OLCLB2
    public IReadOnlyList<ColorisTexte> ColorisRecto { get; init; } = [];
    public IReadOnlyList<ColorisTexte> ColorisVerso { get; init; } = [];
    public string LibreRecto1 { get; init; } = "";         // F3LBR1 (libellés libres des coloris)
    public string LibreRecto2 { get; init; } = "";
    public string LibreVerso1 { get; init; } = "";
    public string LibreVerso2 { get; init; } = "";
}

// En-tête de canevas ARC010F (Type : ARTYPE, B brochure / L liasse) ; chapitre et langue (ARLANG) pour l'ARC du dossier
internal sealed record EnteteCanevas(string TypeProduit, string Categorie, string SousCategorie, string Type, string Chapitre = "9",
    string Langue = "");

// Mentions de norme pour l'ARC (ARC100 $ENOR) : Renseignee = le dossier a une norme (CCNORM) ; Mentions = NOARC1-4 de NOR010F
// (vide si la norme n'y est pas). Sans norme, la ligne du canevas qui porte $ENOR est supprimée ; avec norme, $ENOR = NOARC1 et
// les mentions 2 à la dernière renseignée sont ajoutées sur les lignes suivantes, à la colonne de la variable (INSIM3).
internal sealed record NormeTexte(bool Renseignee, IReadOnlyList<string> Mentions);

// Données lues pour la proposition : texte du devis (D50004) ; dossier, éléments et canevas du chapitre 9 (lus seulement si
// le texte du devis est blanc)
internal sealed record DonneesProposition(IReadOnlyList<LigneTexte> TexteDevis, DossierTexte Dossier, IReadOnlyList<ElementTexte> Elements,
    IReadOnlyList<EnteteCanevas> Entetes, IReadOnlyList<LigneCanevas> LignesCanevas);

internal static class PropositionTexteLibre
{
    public const string Chapitre = "9";
    public const int MaximumLignesElement = 10;   // OELT OCCURS(10)
    public const long TnumLeTout = 999999999;

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly string[] Mois =
        ["Janvier", "Février", "Mars", "Avril", "Mai", "Juin", "Juillet", "Août", "Septembre", "Octobre", "Novembre", "Décembre"];

    // R3 : texte du devis s'il a une ligne non blanche, sinon canevas du chapitre 9 décodé ; lignes normalisées (74 caractères,
    // lignes vides de la fin retirées) comme une saisie
    public static PropositionTexte Proposer(DonneesProposition d, DateOnly aujourdhui)
    {
        if (TexteDevisUtilisable(d.TexteDevis))
            return new PropositionTexte(OrigineProposition.Devis, TexteLibreDossierService.Normaliser(d.TexteDevis));
        if (Canevas(d.Entetes, d.Dossier.TypeProduit, d.Dossier.Categorie, d.Dossier.SousCategorie) is not { } entete)
            return new PropositionTexte(OrigineProposition.Aucune, []);
        var lignes = d.LignesCanevas.Where(l => l.Chapitre == Chapitre && l.Langue == "" && l.TypeProduit == entete.TypeProduit
                                                && l.Categorie == entete.Categorie && l.SousCategorie == entete.SousCategorie).ToList();
        var texte = TexteLibreDossierService.Normaliser(Decoder(lignes, entete.Type, d.Dossier, d.Elements, aujourdhui));
        return texte.Count == 0 ? new PropositionTexte(OrigineProposition.Aucune, []) : new PropositionTexte(OrigineProposition.Canevas, texte);
    }

    // R3.1 : texte du devis retenu s'il a une ligne non blanche
    public static bool TexteDevisUtilisable(IReadOnlyList<LigneTexte> lignes) => lignes.Any(l => l.Texte.Trim() != "");

    // CANEVA : (type, catégorie, sous-catégorie), (type, catégorie, —), (type, —, —), (—, —, —)
    public static EnteteCanevas? Canevas(IReadOnlyList<EnteteCanevas> entetes, string typeProduit, string categorie, string sousCategorie)
    {
        (string, string, string)[] cles = [(typeProduit, categorie, sousCategorie), (typeProduit, categorie, ""), (typeProduit, "", ""), ("", "", "")];
        foreach (var (t, c, s) in cles)
            if (entetes.FirstOrDefault(e => e.TypeProduit == t && e.Categorie == c && e.SousCategorie == s) is { } trouve) return trouve;
        return null;
    }

    // R3.2-3.4 : lignes du canevas décodées, lignes E répétées pour chaque élément (brochure ou liasse)
    public static List<LigneTexte> Decoder(IReadOnlyList<LigneCanevas> canevas, string typeCanevas, DossierTexte dossier,
        IReadOnlyList<ElementTexte> elements, DateOnly aujourdhui) =>
        Decoder(canevas, typeCanevas, Variables(dossier, aujourdhui), elements, null);

    // Forme générale (ARC du dossier, lot P8a) : variables communes fournies (hors lignes E, elles l'emportent sur celles d'un
    // élément vide ; dans les lignes E, l'élément l'emporte) ; norme : $ENOR de l'ARC (null : variable inconnue, comme DOS596)
    internal static List<LigneTexte> Decoder(IReadOnlyList<LigneCanevas> canevas, string typeCanevas, Dictionary<string, VariableTexte> communes,
        IReadOnlyList<ElementTexte> elements, NormeTexte? norme)
    {
        var horsElement = Fusion(VariablesElement(ElementTexte.Vide, 0), communes);
        var resultat = new List<LigneTexte>();
        var enAttente = new List<LigneCanevas>();

        void Repeter()
        {
            if (enAttente.Count == 0) return;
            IEnumerable<(ElementTexte Element, int Pages)> repetitions = typeCanevas switch
            {
                "B" => Brochure(elements),
                "L" => elements.Select(e => (e, e.Pages)),
                _ => [],
            };
            foreach (var (element, pages) in repetitions)
            {
                var variables = Fusion(communes, VariablesElement(element, pages));
                foreach (var l in enAttente) resultat.AddRange(DecoderLigne(l.Texte, l.Gras, variables, element.TexteCouleur2, norme));
            }
            enAttente.Clear();
        }

        foreach (var l in canevas.OrderBy(l => l.Numero))
        {
            if (l.TypeLigne == "")
            {
                Repeter();
                resultat.AddRange(DecoderLigne(l.Texte, l.Gras, horsElement, null, norme));
            }
            else if (l.TypeLigne == "E" && enAttente.Count < MaximumLignesElement) enAttente.Add(l);
        }
        Repeter();
        return resultat;
    }

    // Une ligne du canevas (SPINI2) ; $DIM avec un second libellé : ligne ajoutée à la même colonne (INSIM2, lignes E)
    // Norme (ARC100) : ligne portant $ENOR supprimée si le dossier n'a pas de norme (ind. 39), sinon mentions 2 à 4 ajoutées (INSIM3)
    internal static IEnumerable<LigneTexte> DecoderLigne(string texte, bool gras, IReadOnlyDictionary<string, VariableTexte> variables,
        string? secondLibelleCouleur, NormeTexte? norme = null)
    {
        if (norme is { Renseignee: false } && (texte.Contains("$ENOR", StringComparison.Ordinal) || texte.Contains("£ENOR", StringComparison.Ordinal)))
            yield break;
        int? colonneDim = null, colonneNorme = null;
        var ligne = CanevasTexte.Decoder(texte, (code, livre) => variables.TryGetValue(code, out var v) ? Valeur(v, livre) : null,
            (code, colonne) =>
            {
                if (code == "DIM") colonneDim = colonne;
                else if (code == "ENOR") colonneNorme = colonne;
            });
        yield return new LigneTexte(ligne, gras);
        if (colonneDim is { } c && !string.IsNullOrWhiteSpace(secondLibelleCouleur) && c < CanevasTexte.Largeur)
            yield return new LigneTexte(Colonne(c, secondLibelleCouleur), gras);
        if (colonneNorme is { } cn && norme is { Renseignee: true } n && cn < CanevasTexte.Largeur)
        {
            // Mentions 2 à la dernière renseignée (une mention blanche intermédiaire donne une ligne vide, comme le RPG)
            var derniere = 0;
            for (var i = 1; i < Math.Min(4, n.Mentions.Count); i++)
                if (n.Mentions[i].Trim() != "") derniere = i;
            for (var i = 1; i <= derniere; i++) yield return new LigneTexte(Colonne(cn, n.Mentions[i]), gras);
        }

        static string Colonne(int colonne, string valeur)
        {
            var t = valeur.Trim() == "" ? "" : new string(' ', colonne) + valeur.TrimEnd();
            return t.Length > CanevasTexte.Largeur ? t[..CanevasTexte.Largeur] : t;
        }
    }

    // BROCHU : éléments consécutifs de même papier (sens, sorte, sous-sorte, fourniture, blanc / couleur, grammage, couleur,
    // couleurs recto et verso) ; pages du groupe = Σ pages × identiques
    public static List<(ElementTexte Element, int Pages)> Brochure(IReadOnlyList<ElementTexte> elements)
    {
        var groupes = new List<(ElementTexte Element, int Pages)>();
        foreach (var e in elements)
        {
            if (groupes.Count > 0 && MemePapier(groupes[^1].Element, e))
                groupes[^1] = (groupes[^1].Element, groupes[^1].Pages + e.Pages * e.Identiques);
            else groupes.Add((e, e.Pages * e.Identiques));
        }
        return groupes;
    }

    private static bool MemePapier(ElementTexte a, ElementTexte b) =>
        (a.Sens, a.Sorte, a.SousSorte, a.Fourniture, a.BlancCouleur, a.Grammage, a.CouleurPapier, a.CouleursRecto, a.CouleursVerso)
        == (b.Sens, b.Sorte, b.SousSorte, b.Fourniture, b.BlancCouleur, b.Grammage, b.CouleurPapier, b.CouleursRecto, b.CouleursVerso);

    private static Dictionary<string, VariableTexte> Fusion(Dictionary<string, VariableTexte> a, Dictionary<string, VariableTexte> b)
    {
        var r = new Dictionary<string, VariableTexte>(a);
        foreach (var (k, v) in b) r[k] = v;
        return r;
    }

    // ------------------------------------------------------------------
    // Valeur écrite : « $ » zone sur sa longueur ; « £ » ALPHA (blancs de fin retirés, une zone blanche donne un blanc) ou BETA
    // (blancs de tête retirés, une zone blanche donne un blanc)
    // ------------------------------------------------------------------
    public static string Valeur(VariableTexte v, bool livre)
    {
        var zone = v.Zone.Length >= v.Longueur ? v.Zone[..v.Longueur] : v.Zone.PadRight(v.Longueur);
        if (!livre) return zone;
        return v.Ajustement switch
        {
            Ajustement.Alpha => zone.TrimEnd() is { Length: > 0 } t ? t : " ",             // coupée à sa longueur comme « $ »
            Ajustement.Beta => zone.Trim() is { Length: > 0 } t ? t : " ",
            _ => zone,
        };
    }

    // Code d'édition Z : entier sans signe, zéro à blanc, cadré à droite sur prec caractères
    internal static string EditionZ(decimal n, int prec) =>
        n == 0 ? new string(' ', prec) : Math.Truncate(Math.Abs(n)).ToString("0", CultureInfo.InvariantCulture).PadLeft(prec);

    // Code d'édition 4 : sans signe ni séparateur de milliers, virgule, zéro à blanc, sur prec + 1 caractères
    internal static string Edition4(decimal n, int prec, int decimales) =>
        n == 0 ? new string(' ', prec + 1) : Math.Abs(n).ToString("0." + new string('0', decimales), Fr).PadLeft(prec + 1);

    internal static string Date(DateOnly? d) => d?.ToString("dd/MM/yy", CultureInfo.InvariantCulture) ?? new string(' ', 8);

    private static string Coupe(string s, int taille) => s.Length > taille ? s[..taille] : s;

    // GDT2 : « 05 Novembre 2026 » (jour sur deux chiffres)
    internal static string DateEnLettres(DateOnly d) => $"{d.Day:00} {Mois[d.Month - 1]} {d.Year}";

    // CALCUL : prix société si la commande est dans la monnaie de la société (euro ou franc), sinon prix devise ; prix × quantité /
    // diviseur de l'unité, sauf unité sans diviseur ou « Le tout » (prix tel quel) ; arrondi au centime inférieur (EVAL sans (H))
    public static decimal PrixPourLaQuantite(DossierTexte d)
    {
        var prix = PrixSociete(d) ? d.PrixSociete : d.PrixDevise;
        if (d.DiviseurUnite is 0 or TnumLeTout) return prix;
        return Math.Truncate(prix * d.Quantite / d.DiviseurUnite * 100) / 100;
    }

    internal static bool PrixSociete(DossierTexte d) =>
        d.MonnaieSociete == "E" && d.MonnaieCommande == "E" || d.MonnaieSociete == "F" && d.MonnaieCommande == "F";

    // ------------------------------------------------------------------
    // Variables du dossier (SPZONE, 83 codes)
    // ------------------------------------------------------------------
    public static Dictionary<string, VariableTexte> Variables(DossierTexte d, DateOnly aujourdhui)
    {
        VariableTexte A(string zone, int longueur) => new(Coupe(zone, 50), longueur, Ajustement.Alpha);
        VariableTexte B(string zone, int longueur) => new(zone, longueur, Ajustement.Beta);
        VariableTexte N(string zone, int longueur) => new(zone, longueur);
        // Zones client prises sans blancs (%TRIM) : longueur = longueur réelle
        VariableTexte T(string zone, bool alpha = true) => new(zone.Trim(), zone.Trim().Length, alpha ? Ajustement.Alpha : Ajustement.Aucun);

        var facture = d.ClientFacture ?? d.Client;
        var reglement = d.LibelleModeReglement.Trim() + (d.JoursEcheance != 0 ? $" à {d.JoursEcheance} jours" : " à réception");
        if (d.JourLe != 0) reglement = reglement.Trim() + (d.JourLe != 31 ? $" le {d.JourLe}" : " fin de mois");
        reglement = Coupe(reglement.Trim(), 50);
        var nombreLivraisons = d.NombreLivraisons * d.NombreFractions % 10000;   // NBLIV (4, 0)
        var detachableG = d.CaroleGaucheDetachable == "O" ? "Détachable" : "Non Détachable";
        var detachableD = d.CaroleDroiteDetachable == "O" ? "Détachable" : "Non Détachable";
        var prixSociete = PrixSociete(d);
        var texteTechnique = Enumerable.Range(0, 6).Select(i => i < d.TexteTechnique.Count ? d.TexteTechnique[i] : "").ToArray();

        var v = new Dictionary<string, VariableTexte>
        {
            // Généraux
            ["GDT1"] = N(Date(aujourdhui), 8),
            ["GDT2"] = A(DateEnLettres(aujourdhui), 17),
            // Client donneur d'ordre
            ["CFJ"] = A(Coupe(d.Client.FormeJuridique, 4), 4),
            ["CRS"] = T(d.Client.Nom), ["CRU1"] = T(d.Client.Rue1), ["CRU2"] = T(d.Client.Rue2), ["CCP"] = T(d.Client.CodePostal, alpha: false),
            ["CVIL"] = T(d.Client.Ville),
            ["CPAY"] = A(Coupe(d.LibellePays, 25), 25),
            ["CTEL"] = A(Coupe(d.Telephone, 20), 20), ["CFAX"] = A(Coupe(d.Fax, 20), 20),
            ["CLMR"] = A(Coupe(d.LibelleModeReglement, 25), 25),
            ["CECH"] = B(EditionZ(d.JoursEcheance, 3), 3),
            ["CLE"] = N(EditionZ(d.JourLe, 2), 2),
            ["CARR"] = d.Arrete < 30 ? N(EditionZ(d.Arrete, 2), 2) : N("Fin de mois", 11),
            ["LREG"] = A(reglement, reglement.Length),
            ["ECL"] = N(d.CompteClient.ToString("0000000", CultureInfo.InvariantCulture), 7),
            ["CCIV"] = d.CodeCivilite == "" ? N("", 0) : A(Coupe(d.LibelleCivilite ?? "", 25), 25),
            ["EINT"] = A(Coupe(d.Interlocuteur, 39), 39),
            // Client facturé
            ["ECLF"] = N(d.CompteClientFacture.ToString("0000000", CultureInfo.InvariantCulture), 7),
            ["CFJF"] = A(Coupe(facture.FormeJuridique, 4), 4),
            ["CRSF"] = A(Coupe(facture.Nom, 34), 34), ["CR1F"] = A(Coupe(facture.Rue1, 38), 38), ["CR2F"] = A(Coupe(facture.Rue2, 38), 38),
            ["CCPF"] = N(Coupe(facture.CodePostal, 10), 10), ["CVLF"] = A(Coupe(facture.Ville, 38), 38),
            // Dossier
            ["EDD"] = N(Date(d.DateDossier), 8), ["EDCC"] = N(Date(d.DateCommandeClient), 8), ["EBAD"] = N(Date(d.DateBat), 8),
            ["EIA"] = A(Coupe(d.InitialesFabricant, 3), 3), ["ELIA"] = A(d.NomFabricant, 50),
            ["EPRF"] = A(Coupe(d.Profil, 10), 10), ["ELPR"] = A(d.NomProfil, 50),
            ["EDS1"] = A(Coupe(d.Designation1, 40), 40), ["EDS2"] = A(Coupe(d.Designation2, 40), 40),
            ["EDPA"] = A(Coupe(d.Departement, 2), 2),
            ["ELF"] = B(Edition4(d.LargeurFormat, 6, 2), 7),
            ["EHF"] = d.UniteHauteur == "M" ? B(Edition4(d.HauteurFormat, 6, 2), 7) : B(HauteurPouces(d.HauteurFormat), 5),
            ["ELCH"] = A(d.UniteHauteur == "M" ? "mm" : "\" ", 2),
            ["ENCH"] = B(EditionZ(d.Ncah, 2), 2), ["ENCR"] = B(EditionZ(d.Ncar, 2), 2),
            ["ELPC"] = B(EditionZ(d.ExemplairesLiasse, 4), 4),
            ["ECGL"] = B(EditionZ(d.CaroleGauche, 2), 2), ["ECDL"] = B(EditionZ(d.CaroleDroite, 2), 2),
            ["ELCG"] = N(detachableG, detachableG.Length),
            ["ELCD"] = N(detachableD, detachableD.Length),
            ["EEMB"] = B(EditionZ(d.Emballage, 8), 8),
            ["ERFI"] = A(Coupe(d.ReferenceImprime, 15), 15), ["ERFC"] = A(Coupe(d.ReferenceCommande, 15), 15),
            ["EMDP"] = N(EditionZ(d.Modele, 6), 6),
            ["EIND"] = N(Coupe(d.Indice, 1), 1),
            ["EDOS"] = Libre($"{d.Numero:00000}/{d.Cle}"),
            ["EDEV"] = Libre($"{d.Devis:00000}/{d.Version}"),
            ["ETYL"] = A(d.Enlevement == "E" ? "Enlèvement Client" : "A Livrer", 17),
            ["ETYP"] = A(d.Port switch { "F" => "Franco", "D" => "Dû", "A" => "Avancé", _ => "" }, 6),
            ["ENLL"] = B(EditionZ(d.NombreLivraisons, 2), 2),
            ["EDLL"] = d.DateLivraison is { } dl ? A(Date(dl), 8)
                : A(d.SemaineLivraison == 0 && d.AnneeSemaineLivraison == 0 ? "" : $"{d.SemaineLivraison:00}/{d.AnneeSemaineLivraison % 100:00}", 5),
            ["ENBL"] = B(EditionZ(nombreLivraisons, 4), 4),
            ["ENF"] = d.TypeFacturation switch
            {
                "2" => N("1 Facture", 9),
                "1" => nombreLivraisons > 1 ? N(EditionZ(nombreLivraisons, 4) + " Factures", 13) : N("1 Facture", 9),
                _ => N("", 0),
            },
            ["EQTE"] = B(EditionZ(d.Quantite, 8), 8),
            // Représentant, catégories
            ["ECRP"] = N(d.Representant.ToString("000", CultureInfo.InvariantCulture), 3),
            ["ELRP"] = A(Coupe(d.NomRepresentant, 25), 25),
            ["ETRP"] = N(Coupe(d.TelephoneRepresentant, 20), 20),
            ["EMLR"] = A(Coupe(d.EmailRepresentant, 50), 50),
            ["ELXR"] = A(Coupe(d.NomExterneRepresentant, 25), 25),
            ["ELCA"] = A(Coupe(d.LibelleCategorie, 25), 25),
            ["ESC1"] = A(Coupe(d.LibelleSousCategorie1, 25), 25), ["ESC2"] = A(Coupe(d.LibelleSousCategorie2, 25), 25),
            // Prix et unités
            ["ECUV"] = N(Coupe(d.Unite, 2), 2),
            ["ELUV"] = A(Coupe(d.LibelleUnite, 10), 10),
            ["ELUS"] = A(d.DiviseurUnite == TnumLeTout ? "Le tout" : Coupe(d.LibelleUnite, 10), 10),
            ["ELMO"] = A(d.MonnaieCommande == "E" ? "EUR" : "FRF", 3),
            ["EPXQ"] = B(Edition4(PrixPourLaQuantite(d), 10, 2), 11),
            ["EPXU"] = B(Edition4(prixSociete ? d.PrixSociete : d.PrixDevise, 9, 2), 10),
            ["EPXM"] = B(Edition4(prixSociete ? d.PrixMilleSociete : d.PrixMilleDevise, 9, 2), 10),
            // Article à fabriquer (AB0020)
            ["FDOS"] = d.CommandeArticle == 0 ? N("", 7) : Libre($"{d.CommandeArticle:00000}/{d.CleCommandeArticle}"),
            ["FART"] = N(Coupe(d.ArticleAFabriquer, 15), 15),
        };
        for (var i = 0; i < 6; i++) v[$"ETT{i + 1}"] = A(Coupe(texteTechnique[i], 40), 40);
        return v;
    }

    // Valeur prise telle quelle (longueur = longueur réelle)
    private static VariableTexte Libre(string zone) => new(zone, zone.Length);

    // EHF en pouces : partie entière sur 3 caractères, « " », dernier chiffre des centièmes (HAUT1 / POUCE / HAUT2)
    internal static string HauteurPouces(decimal hauteur)
    {
        var h = Math.Abs(hauteur);
        return EditionZ(Math.Truncate(h), 3) + "\"" + ((int)(h * 100) % 10).ToString(CultureInfo.InvariantCulture);
    }

    // ------------------------------------------------------------------
    // Variables d'un élément (lignes E, 31 codes) ; pages : du groupe (brochure) ou de l'élément (liasse)
    // ------------------------------------------------------------------
    public static Dictionary<string, VariableTexte> VariablesElement(ElementTexte e, int pages)
    {
        VariableTexte A(string zone, int longueur) => new(Coupe(zone, 50), longueur, Ajustement.Alpha);
        VariableTexte B(string zone, int longueur) => new(zone, longueur, Ajustement.Beta);
        VariableTexte N(string zone, int longueur) => new(zone, longueur);
        var (recto, recto2, verso) = Coloris(e);
        var couleurPapier = e.BlancCouleur == "B" ? "Blanc" : e.CouleurPapier != "" ? Coupe(e.LibelleCouleurPapier, 9) : "";

        return new Dictionary<string, VariableTexte>
        {
            ["DDS"] = A(Coupe(e.Designation, 25), 25),
            ["DSP"] = N(Coupe(e.Sorte, 6), 6),
            ["DLSP"] = A(Coupe(e.LibelleSorte, 25), 25),
            ["DSSP"] = N(Coupe(e.SousSorte, 3), 3),
            ["DCSS"] = A(Coupe(e.LibelleSousSorteReduit, 12), 12),
            ["DLCS"] = A(Coupe(e.LibelleSousSorte, 25), 24),
            ["DFB"] = N(Coupe(e.Fourniture, 1), 1),
            ["DBCK"] = N(Coupe(e.BlancCouleur, 1), 1),
            ["DGR"] = B(EditionZ(e.Grammage, 4), 4),
            ["DCL"] = N(Coupe(e.CouleurPapier, 3), 3),
            ["DLCL"] = A(couleurPapier, 9),
            ["DLP"] = B(EditionZ(e.LargeurPapier, 4), 4),
            ["DHP"] = B(EditionZ(e.HauteurPapier, 4), 4),
            ["DLO"] = B(Edition4(e.LargeurOuvert, 6, 2), 7),
            ["DHO"] = B(Edition4(e.HauteurOuvert, 6, 2), 7),
            ["DCRO"] = N(EditionZ(e.CouleursRecto, 2), 2),
            ["DCVO"] = N(EditionZ(e.CouleursVerso, 2), 2),
            ["DMAC"] = N(Coupe(e.Machine, 3), 3),
            ["DLMC"] = A(Coupe(e.LibelleMachine, 6), 6),
            ["DPOS"] = B(EditionZ(e.Poses, 3), 3),
            ["DIDE"] = B(EditionZ(e.Identiques, 3), 3),
            ["DPAG"] = B(EditionZ(pages, 7), 7),
            ["DDCT"] = N(Coupe(e.Sens, 2), 2),
            ["DDLT"] = A(Coupe(e.LibelleSens, 20), 20),
            ["DCCR"] = A(Coupe(e.LibelleCodeCouleurRecto, 25), 25),
            ["DCCV"] = A(Coupe(e.LibelleCodeCouleurVerso, 25), 25),
            ["DIM"] = A(Coupe(e.TexteCouleur1, 50), 50),
            ["DOUG"] = A(ReferenceEquals(e, ElementTexte.Vide) ? "" : e.Depassant == "D" ? "Dépassant" : "Grécquage", 9),
            ["DLCR"] = A(recto, 40),
            ["DLR2"] = A(recto2, 40),
            ["DLCV"] = A(verso, 40),
        };
    }

    // SPCOLO : libellés libres de l'élément, ou liste « libellé CO + observation ; » des 8 couleurs (40 caractères au plus)
    public static (string Recto, string Recto2, string Verso) Coloris(ElementTexte e)
    {
        if (e.LibreRecto1.Trim() != "")
            return (Coupe(e.LibreRecto1, 40), Coupe(e.LibreRecto2, 40), Coupe(string.Join(" ", new[] { e.LibreVerso1.TrimEnd(), e.LibreVerso2.Trim() }.Where(x => x != "")), 40).TrimEnd());
        return (Liste(e.ColorisRecto), "", Liste(e.ColorisVerso));

        static string Liste(IReadOnlyList<ColorisTexte> coloris)
        {
            var lig = new System.Text.StringBuilder();
            foreach (var c in coloris.Take(8).Where(c => c.Code.Trim() != "" || c.Observation.Trim() != ""))
            {
                var libelle = Coupe(c.Libelle.TrimEnd(), 25);
                var observation = Coupe(c.Observation.TrimEnd(), 10);
                lig.Append(libelle);
                if (observation != "") lig.Append(' ').Append(observation);
                lig.Append(';');
            }
            return Coupe(lig.ToString(), 40);
        }
    }
}
