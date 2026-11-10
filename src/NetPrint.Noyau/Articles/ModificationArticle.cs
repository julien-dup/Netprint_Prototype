namespace NetPrint.Noyau.Articles;

// =====================================================================
// Modification d'un article (FEN_SaisieArticle, traitement 2) : onglets « Fiche article », textes commercial et technique,
// « Conditionnement », « Qualité », « Appro/Stock », « Navigateur », « Étiquettes », « BAG » ; zones saisies, et valeurs lues
// à l'ouverture (Origine) qui servent de verrou optimiste (R22 : remplace PRTLCK). Ne sont pas modifiables ici : le type, le
// type de facturation, la famille et la sous-famille (R6), le client, le fabricant, « géré en stock », le lien Proofscope ;
// onglets Données de fabrication, Fiche compo, Process, Outillage, Valeurs nutritionnelles, Formule : à venir.
// =====================================================================
public sealed class ModificationArticle
{
    public string Article { get; init; } = "";
    public string Indice { get; init; } = "";
    public string Designation { get; set; } = "";
    public string ReferenceImprimee { get; set; } = "";
    public string ReferenceColorimetrie { get; set; } = "";
    public string Unite { get; set; } = "";
    public decimal PrixVente { get; set; }
    public decimal PrixRevient { get; set; }
    public DateOnly? DatePrixRevient { get; set; }
    // Date lue à l'ouverture (null aussi pour une date invalide en base) : si elle n'est pas changée, la base n'est pas réécrite
    public DateOnly? DatePrixRevientLue { get; init; }
    public string CodeStat1 { get; set; } = "";
    public string CodeStat2 { get; set; } = "";
    public string CodeStat3 { get; set; } = "";
    public string[] Classements { get; set; } = ["", "", "", "", ""];
    public string Norme { get; set; } = "";
    public string Ean { get; set; } = "";
    public string AutreCode { get; set; } = "";              // AAUTCA (onglet « Navigateur »)
    public string CodeDouanier { get; set; } = "";
    public string Marche { get; set; } = "";

    // ---------- Onglet « Fiche article » (revue du 09/11) ----------
    public decimal LargeurFini { get; set; }                 // ALRFF
    public decimal HauteurFini { get; set; }                 // AHAFF
    public decimal TroisiemeCote { get; set; }               // A3COTE
    public decimal LargeurOuvert { get; set; }               // ALRFO2
    public decimal HauteurOuvert { get; set; }               // AHAFO2
    public string UniteFormat { get; set; } = "";            // ACODHT : blanc, M millimètres, P pouces
    public decimal PoidsUnitaire { get; set; }               // APDSEX, en grammes
    public bool EditerSurBl { get; set; }                    // AOPT1
    public bool FractionnableCommande { get; set; }          // AFRACC
    public bool FractionnableLivraison { get; set; }         // AFRACL
    public bool CodeBarreBl { get; set; }                    // ACABBL
    public decimal FicheComposition { get; set; }            // ANFICO
    public decimal Produit { get; set; }                     // AMODEL
    public decimal Process { get; set; }                     // APROC (PRC100)
    public string AncienArticle { get; set; } = "";          // AANCART
    public string AncienIndice { get; set; } = "";           // AANCIND
    public bool AppliquerTarifProduit { get; set; }          // AAPPTP
    public bool ContratEnQuantite { get; set; }              // AOPT8
    public string ExpressionTranches { get; set; } = "";     // AOPT2 : E exemplaire, C conditionnement ; blanc = exemplaire (défaut)
    public bool FabriqueExterieur { get; set; }              // AOPT6
    public string NumeroBox { get; set; } = "";              // ANBOX
    public bool RectoSeul { get; set; }                      // ARECTOS
    public string SousTraitance { get; set; } = "";         // ANATST (AA00081 'NS')
    public decimal MoisDlu { get; set; }                     // ANBDLU
    public decimal CompteAchat { get; set; }                 // ACPACH
    public decimal CompteVente { get; set; }                 // ACPVTE
    public bool FraisDePort { get; set; }                    // AOPT7

    // ---------- Onglet « Conditionnement » ----------
    public decimal EmballagePar { get; set; }                // AEMBP
    public string UniteConditionnement { get; set; } = "";   // ATYEMB
    public decimal MatiereUc { get; set; }                   // AMATUC (C000F)
    public decimal MatiereUc2 { get; set; }                  // AMATUC2
    public decimal PoidsUc { get; set; }                     // APDSU, en kg
    public decimal UcParCarton { get; set; }                 // ANCAR
    public decimal Rangees { get; set; }                     // ACSRANG
    public decimal Hauteurs { get; set; }                    // ACSHAUT
    public decimal MatiereBarquette { get; set; }            // AMATBA
    public string[] ObservationsConditionnement { get; set; } = ["", "", ""];   // AUCOBS, AUCOBS2, AUCOBS3
    public decimal RangeesParalleles { get; set; }           // ACSPARA
    public decimal Cloisons { get; set; }                    // ACSCLOI
    public string ObservationCloisons { get; set; } = "";    // ACLOIOBS
    public decimal Intercalaires { get; set; }               // ACSINTE
    public string ObservationIntercalaires { get; set; } = ""; // AINTEOBS
    public string Calage { get; set; } = "";                 // ACALAGE
    public decimal MatierePalette { get; set; }              // AMATPA
    public decimal UcParPalette { get; set; }                // ANPAL
    public decimal Couches { get; set; }                     // APCOUCHE
    public decimal CaissesParCouche { get; set; }            // APCSPCOU
    public string PlanPalettisation { get; set; } = "";      // APPLAN : blanc, A à H
    public string[] ObservationsPalette { get; set; } = ["", "", ""];   // APALOBS, APALOBS2, APALOBS3
    public decimal HauteurMaxi { get; set; }                 // AHAMAXP, en m
    public decimal PoidsMaxi { get; set; }                   // APDMAXP, en kg
    public bool ConditionnementSelonProduit { get; set; }    // ACONDP
    public bool QuantitesEnUc { get; set; }                  // AOPT3 : quantités en UC sur les documents clients
    public string[] RemarquesConditionnement { get; set; } = ["", ""];  // AREMCON1, AREMCON2

    // ---------- Onglet « Qualité » ----------
    public bool EnvoiSystematiquePv { get; set; }            // AEVSP
    public string FicheSpecClient { get; set; } = "";        // ANFSPC : n° de la fiche de spécification client
    public DateOnly? FicheSpecClientRecue { get; set; }      // AEFSPC (AAAAMMJJ)
    public DateOnly? FicheSpecClientValidee { get; set; }    // ARFSPC
    public DateOnly? FicheSpecInterneEnvoyee { get; set; }   // AEFSPI
    public DateOnly? FicheSpecInterneValidee { get; set; }   // ARFSPI
    public string ObservationSpecInterne { get; set; } = ""; // AOFSPI
    public bool DelegationPrelevement { get; set; }          // AOPT5

    // ---------- Onglet « Appro/Stock » ----------
    public decimal StockAlerte { get; set; }                 // AQTREA
    public decimal Reappro { get; set; }                     // AAPPRO
    public decimal MiniLivraison { get; set; }               // AMINIL
    public string Emplacement { get; set; } = "";            // ACEMPL (STO050)
    public bool ControleDisponibleNegatif { get; set; }      // AOPT4
    public string GestionUnite { get; set; } = "";           // AGESTU : blanc aucune, 1 SSCC - BL auto, 2 palette - BL manuel
    public bool IgnorerGrilles { get; set; }                 // AIGGRI
    public bool IgnorerPagesWeb { get; set; }                // AFOPT1
    // SPF012 (type 5, ligne de l'article pour son client, sans code stat ni produit) : une ligne seulement si l'un des deux est renseigné
    public decimal MoisPrevision { get; set; }               // LPNMOI
    public decimal MiniFabrication { get; set; }             // LPMFAB, en exemplaires
    // Ligne SPF012 lue à l'ouverture (null : aucune), verrou optimiste de la prévision
    public (decimal Mois, decimal Mini)? PrevisionLue { get; init; }

    // ---------- Onglet « Navigateur » ----------
    public string InitialesApprovisionneur { get; set; } = "";   // AINIAP
    public string OngletNavigateur { get; set; } = "";       // ARFONG
    public string ReferenceClassement { get; set; } = "";    // ARFCLA
    public string LibelleClassement { get; set; } = "";      // ALBCLA

    // ---------- Onglet « Étiquettes » ----------
    public string ModeleEtiquette { get; set; } = "";        // AMODLE (ETI010)
    // Champs du modèle (ETI010 du client, sinon du modèle commun) : un champ sans libellé n'est pas saisi
    public IReadOnlyList<ChampEtiquette> ChampsEtiquette { get; set; } = [];
    // Valeur de chaque champ : celle de l'article (SPF015), sinon la valeur par défaut du modèle
    public string[] ValeursEtiquette { get; set; } = ["", "", "", "", ""];
    // Ligne SPF015 lue à l'ouverture (null : aucune), verrou optimiste des valeurs
    public IReadOnlyList<string>? ValeursEtiquetteLues { get; init; }

    // ---------- Onglet « BAG » ----------
    public string[] ObservationsBag { get; set; } = ["", ""];   // AOBSBAG1, AOBSBAG2
    public string LienProofscope { get; init; } = "";        // APROOFS : renseigné par l'intégration Proofscope, pas saisi

    // Client de l'article (AGEN, ACLI) : clé de la ligne SPF012 et des modèles d'étiquette propres au client
    public int CompteGeneral { get; init; }
    public int CompteClient { get; init; }

    // Article sur un pré-BL non terminé (EXP510 / EXP509.HENBL <> 'O') : « emballage par » et « UC par palette » non
    // modifiables, comme le WinDev
    public bool EmballageBloque { get; init; }
    // Une ligne par ligne de description (19 au plus, 40 caractères chacune)
    public string DescriptionCommerciale { get; set; } = "";
    public string DescriptionTechnique { get; set; } = "";

    // Valeurs en base à l'ouverture : la mise à jour n'aboutit que si elles n'ont pas changé entre-temps
    public IReadOnlyDictionary<string, object?> Origine { get; init; } = new Dictionary<string, object?>();

    public static readonly int LignesDescription = 19;
    public static readonly int LargeurDescription = 40;

    public static IReadOnlyList<string> Lignes(string texte) => texte.Replace("\r", "").Split('\n');

    // Valeur affichée de chaque champ d'étiquette : celle de l'article si elle est renseignée, sinon celle du modèle ; vide pour
    // un champ sans libellé (non saisi, comme le WinDev)
    public static string[] ValeursAffichees(IReadOnlyList<ChampEtiquette> champs, IReadOnlyList<string>? valeursArticle) =>
        [.. Enumerable.Range(0, 5).Select(i => i >= champs.Count || champs[i].Libelle == "" ? ""
            : valeursArticle is { } v && i < v.Count && v[i] != "" ? v[i] : champs[i].Defaut)];

    // Valeurs à garder dans SPF015 (FEN_SaisieArticle) : celles qui diffèrent du modèle, les autres à blanc ; null si toutes
    // sont à blanc (pas de ligne)
    public static IReadOnlyList<string>? ValeursPropres(IReadOnlyList<ChampEtiquette> champs, IReadOnlyList<string>? valeurs)
    {
        if (valeurs is null) return null;
        var propres = Enumerable.Range(0, 5).Select(i =>
            i >= champs.Count || champs[i].Libelle == "" || i >= valeurs.Count || valeurs[i].Trim() == champs[i].Defaut ? "" : valeurs[i].Trim()).ToList();
        return propres.All(v => v == "") ? null : propres;
    }
}

// Champ d'un modèle d'étiquette (ETI010 EMCHA1-5, EMVDC1-5)
public sealed record ChampEtiquette(string Libelle, string Defaut);

// Droits PRT000P1 du programme SPF010 (R3) : le profil prime sur son groupe ; « ** » interdit ; sans paramétrage, tout est permis
public sealed record DroitsArticle(bool Creation, bool Modification, bool Cloture)
{
    public static readonly DroitsArticle Tous = new(true, true, true);

    // AOPT01 total, AOPT02 création, AOPT03 modification, AOPT04 suppression (ici : clôture)
    public static DroitsArticle Lire(IReadOnlyList<string>? options)
    {
        if (options is null) return Tous;
        bool Permis(int i) => options[0] != "**" && (options.Count <= i || options[i] != "**");
        return new(Permis(1), Permis(2), Permis(3));
    }
}
