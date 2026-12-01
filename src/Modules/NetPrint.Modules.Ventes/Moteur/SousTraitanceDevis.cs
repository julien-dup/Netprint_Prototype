using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Ligne de sous-traitance ajoutée ou supprimée à la main dans le détail de fabrication d'un élément (lot
// « sous-traitance », recette de Dennis du 17/11), d'après DEV100 (option 5 / F6 insérer, option 4 supprimer de
// l'écran 10/11, SPMODL) et DEV105 (SPINI, CTRDDS, contrôles de l'écran DEV10503, SPCAPX).
//
// Ligne insérée (SPMODL, CODEOP 'I') : DSFAB remis à blanc puis rempli par DEV105 : rubrique 0, séquence 0,
// DDAP = 'R' ; à l'enregistrement (SPSOR) : DDORDP 0. Ici : rangée dans la rubrique « libre » (hors rubrique) de
// l'étape d'ordre 0, comme les lignes hors rubrique lues en base.
// Contrôles (DEV105, dans cet ordre) :
//   - référence = fournisseur (3) + opération (3) ; opération 999 = non codée : libellé obligatoire (45) ; sinon
//     lien fournisseur / opération AZ00L1 (785) et opération D000L1 (1214, comprise ici dans le lien : le référentiel
//     ne charge que les liens dont l'opération existe) ; libellé du lien (HLIB) ;
//   - règle de calcul obligatoire et connue (843), réservée aux lignes S ou à tous les types (CCOMS ' ' / 'S', 843) ;
//   - boîtes : utilisée par la règle et nulle → 788 (nombre), 789 (temps), 792 (cadence), 793 (quantité),
//     794 (diviseur) ; non utilisée et non nulle → 796 ;
//   - prix, si non codée (*IN49) ou si le lien n'a pas de prix (*IN48) : tout à zéro → 1291 ; prix proportionnel sans
//     quantité (ou l'inverse) → 1266 ; idem pour les deux valeurs / quantités ; deux valeurs → SPCAPX (prix fixe +
//     proportionnel), puis aucun prix → 1259. Lien avec prix : prix du lien (HPRFIX, HPRPRO, HQTEPR), protégés.
// Écarts : fournisseur d'une non codée contrôlé dans B500F (DEV105 ne le contrôle pas) ; libellé d'une opération codée
// = celui du lien (non modifiable).
// Précalculs des boîtes (SPPREC, avant l'écran DEV10503) : proposés à l'ouverture de la saisie.
// Suppression (CODEOP 'S') : toute ligne S de l'élément ; ligne d'une rubrique comprise, comme l'option 4.
// =====================================================================

// Saisie d'une ligne de sous-traitance (fenêtre de l'onglet Fabrication)
public sealed record SaisieSousTraitance
{
    public int Fournisseur { get; init; }
    public int Operation { get; init; }
    public string Libelle { get; init; } = "";        // DDLBRF, non codée seulement
    public string Regle { get; init; } = "";          // DDREGL
    public decimal Nombre { get; init; }              // DDNBR
    public decimal Temps { get; init; }               // DDTPS
    public decimal Cadence { get; init; }             // DDCADH
    public decimal Quantite { get; init; }            // DDQTED
    public decimal Diviseur { get; init; }            // DDDIV
    public decimal PrixFixe { get; init; }            // DDPXFP
    public decimal PrixProportionnel { get; init; }   // DDPXF
    public decimal QuantiteProportionnelle { get; init; }   // DDQP
    public decimal Valeur1 { get; init; }             // F2VA1P : valeur pour la quantité 1
    public decimal Quantite1 { get; init; }           // F2QT1P
    public decimal Valeur2 { get; init; }             // F2VA2P
    public decimal Quantite2 { get; init; }           // F2QT2P
    public string Commentaire { get; init; } = "";    // DDCOMF
}

public static class SousTraitanceDevis
{
    public const int NonCodee = 999;
    public const int LongueurLibelle = 30;        // DDLBRF
    public const int LongueurCommentaire = 10;    // DDCOMF

    // Règles de calcul possibles pour une ligne S (CCOMS à blanc ou 'S')
    public static IReadOnlyList<RegleCalcul> Regles(ReferentielDevis r) =>
        r.ReglesCalcul.Where(x => (x.TypeLigne ?? "").Trim() is "" or "S").OrderBy(x => x.Id, StringComparer.Ordinal).ToList();

    // Lien fournisseur / opération (AZ00F) ; null si absent
    public static OperationSousTraitance? Lien(ReferentielDevis r, int fournisseur, int operation) =>
        r.OperationsSousTraitance.FirstOrDefault(x => x.fournisseur?.Id == fournisseur && x.Operation == operation);

    // *IN48 : lien sans prix (prix à saisir)
    public static bool LienSansPrix(OperationSousTraitance o) => o.PrixFixe == 0 && o.PrixProp == 0;

    // Prix à saisir (et contrôlés) : non codée ou lien sans prix
    public static bool PrixASaisir(OperationSousTraitance? lien, int operation) =>
        operation == NonCodee || lien is null || LienSansPrix(lien);

    // Opération non codée (999) d'un fournisseur, avec son libellé (ligne saisie ou lue en base)
    public static OperationSousTraitance OperationNonCodee(ReferentielDevis r, int fournisseur, string libelle) => new()
    {
        fournisseur = r.FournisseursSousTraitance.FirstOrDefault(x => x.Id == fournisseur)
                      ?? new Fournisseur { Id = fournisseur, MotDirecteur = "", RaisonSociale = "" },
        Operation = NonCodee,
        Nom = (libelle ?? "").Trim(),
        TypeFrais = "",
        Commentaire = "",
        AvecGacheVariable = false,
    };

    // Référence DDREF « fffooo » d'une opération non codée
    public static bool EstNonCodee(string? reference) => reference is { Length: >= 6 } && reference.Substring(3, 3) == "999";

    // Précalculs des boîtes N, T, C, Q, D de la règle (0 sans précalcul ou précalcul inconnu)
    public static decimal[] Precalculer(ElementDevis e, RegleCalcul r, decimal perteBobine)
    {
        decimal P(string? code) => string.IsNullOrWhiteSpace(code) ? 0 : Precalculs.Calculer(code.Trim(), e, null, perteBobine) ?? 0;
        return [P(r.PrecalculNombre), P(r.PrecalculTemps), P(r.PrecalculCadence), P(r.PrecalculQuantite), P(r.PrecalculDiviseur)];
    }

    // SPCAPX : prix d'une sous-traitance non codée à partir de deux valeurs pour deux quantités (prix courants gardés
    // si aucune valeur ou si le prix fixe calculé est négatif)
    public static (decimal PrixFixe, decimal PrixProportionnel, decimal QuantiteProportionnelle) PrixDeuxQuantites(
        decimal valeur1, decimal quantite1, decimal valeur2, decimal quantite2, decimal prixFixe, decimal prixProp, decimal quantiteProp)
    {
        if (valeur1 <= 0)
            return valeur2 > 0 ? (0, valeur2, quantite2) : (prixFixe, prixProp, quantiteProp);
        if (valeur2 <= 0) return (0, valeur1, quantite1);
        var z206 = CalculDev100.T(quantite1 / quantite2, 6);       // Z206 20,6
        z206 = CalculDev100.T(z206 * valeur2, 6);
        var fixe = CalculDev100.T(valeur1 - z206, 2);              // F2PXFP 7,2
        return fixe >= 0 ? (fixe, valeur2, quantite2) : (0, prixProp, quantiteProp);
    }

    // Contrôles de DEV105 puis création de la ligne (non rattachée) ; Erreur renseignée si refusée
    public static (LigneFabricationSousTraitance? Ligne, string? Erreur) Creer(ElementDevis e, ReferentielDevis r, SaisieSousTraitance s)
    {
        OperationSousTraitance ope;
        OperationSousTraitance? lien = null;
        if (s.Fournisseur <= 0) return (null, "Fournisseur obligatoire");
        if (s.Operation == NonCodee)
        {
            if (r.FournisseursSousTraitance.All(x => x.Id != s.Fournisseur)) return (null, $"Fournisseur {s.Fournisseur} inexistant");
            if (string.IsNullOrWhiteSpace(s.Libelle)) return (null, "Libellé obligatoire pour une sous-traitance non codée (45)");
            ope = OperationNonCodee(r, s.Fournisseur, Tronquer(s.Libelle, LongueurLibelle));
        }
        else
        {
            lien = Lien(r, s.Fournisseur, s.Operation);
            if (lien is null) return (null, $"Opération {s.Operation} inexistante pour le fournisseur {s.Fournisseur} (785)");
            ope = lien;
        }

        var code = (s.Regle ?? "").Trim();
        if (code == "") return (null, "Règle de calcul obligatoire (843)");
        var regle = r.GetRegle(code);
        if (regle is null) return (null, $"Règle de calcul {code} inexistante (843)");
        if ((regle.TypeLigne ?? "").Trim() is not ("" or "S")) return (null, $"Règle de calcul {code} réservée aux lignes {regle.TypeLigne!.Trim()} (843)");

        if (Boite(regle.UtilisationNombre, s.Nombre, "Nombre", 788) is { } eN) return (null, eN);
        if (Boite(regle.UtilisationTemps, s.Temps, "Temps", 789) is { } eT) return (null, eT);
        if (Boite(regle.UtilisationCadence, s.Cadence, "Cadence", 792) is { } eC) return (null, eC);
        if (Boite(regle.UtilisationQuantite, s.Quantite, "Quantité", 793) is { } eQ) return (null, eQ);
        if (Boite(regle.UtilisationDiviseur, s.Diviseur, "Diviseur", 794) is { } eD) return (null, eD);

        // Lien avec prix : prix du lien, non modifiables (DEV10503 : F2PXFP protégé sans *IN48 ni *IN49)
        decimal pxfp = s.PrixFixe, pxf = s.PrixProportionnel, qp = s.QuantiteProportionnelle;
        if (!PrixASaisir(lien, s.Operation)) (pxfp, pxf, qp) = (lien!.PrixFixe, lien.PrixProp, lien.QuantiteProp);
        else
        {
            var prix = PrixSaisis(pxfp, pxf, qp, s.Valeur1, s.Quantite1, s.Valeur2, s.Quantite2);
            if (prix.Erreur is { } erreurPrix) return (null, erreurPrix);
            (pxfp, pxf, qp) = (prix.Fixe, prix.Prop, prix.Qte);
        }

        var ligne = new LigneFabricationSousTraitance(e)
        {
            operationSousTraitance = ope,
            regle = regle,
            Nombre = s.Nombre, TempsUnitaire = s.Temps, Cadence = s.Cadence, Quantite = s.Quantite, Diviseur = s.Diviseur,
            PrixFixe = pxfp, PrixProp = pxf, QuantiteProp = qp,
            Commentaire = Tronquer(s.Commentaire, LongueurCommentaire),
            Sequence = 0,
        };
        return (ligne, null);
    }

    // Prix saisis (non codée ou lien sans prix) : contrôles 1291, 1266 puis SPCAPX et 1259 ; prix retenus
    internal static (string? Erreur, decimal Fixe, decimal Prop, decimal Qte) PrixSaisis(decimal pxfp, decimal pxf, decimal qp,
        decimal v1, decimal q1, decimal v2, decimal q2)
    {
        if (pxfp == 0 && pxf == 0 && v1 == 0 && v2 == 0) return ("Prix obligatoire : prix fixe, prix proportionnel ou valeurs pour deux quantités (1291)", 0, 0, 0);
        if ((pxf != 0) != (qp != 0)) return ("Prix proportionnel et quantité du prix à donner ensemble (1266)", 0, 0, 0);
        if ((v1 != 0) != (q1 != 0)) return ("Valeur 1 et quantité 1 à donner ensemble (1266)", 0, 0, 0);
        if ((v2 != 0) != (q2 != 0)) return ("Valeur 2 et quantité 2 à donner ensemble (1266)", 0, 0, 0);
        if (v1 > 0 || v2 > 0)
        {
            (pxfp, pxf, qp) = PrixDeuxQuantites(v1, q1, v2, q2, pxfp, pxf, qp);
            if (pxfp <= 0 && pxf <= 0) return ("Prix calculé nul ou négatif (1259)", 0, 0, 0);
        }
        return (null, pxfp, pxf, qp);
    }

    internal static string? Boite(bool utilisee, decimal valeur, string nom, int codeObligatoire) =>
        utilisee && valeur == 0 ? $"{nom} obligatoire pour cette règle de calcul ({codeObligatoire})"
        : !utilisee && valeur != 0 ? $"{nom} non utilisé par cette règle de calcul : laisser à zéro (796)"
        : null;

    internal static string Tronquer(string? v, int n)
    {
        var t = (v ?? "").Trim();
        return t.Length > n ? t[..n] : t;
    }

    // Ligne rangée dans la rubrique libre (hors rubrique) de l'élément ; étape d'ordre 0 créée si besoin
    // (toute ligne ajoutée à la main : opération, matière ou sous-traitance)
    public static void Ajouter(ElementDevis e, LigneFabrication ligne)
    {
        var libre = e.EtapesProcess.SelectMany(x => x.RubriquesChoisies).FirstOrDefault(x => x.rubrique is null);
        if (libre is null)
        {
            var etape = e.EtapesProcess.FirstOrDefault(x => x.Ordre == 0);
            if (etape is null)
            {
                etape = new EtapeProcess(e) { Ordre = 0, Etape = "9999" };
                e.EtapesProcess.Insert(0, etape);
            }
            libre = new RubriqueChoisie(etape) { AValoriser = true };
            etape.RubriquesChoisies.Add(libre);
        }
        libre.LignesFabrication.Add(ligne);
    }

    // Ligne retirée de l'élément (rubrique libre vide et étape vide retirées) ; false si la ligne n'y est pas
    public static bool Supprimer(ElementDevis e, LigneFabrication ligne)
    {
        // Recette du 30/11 : ligne d'impression supprimée à la main (recréée si l'impression est reconstituée)
        if (e.LignesImpression.Remove(ligne)) return true;
        foreach (var etape in e.EtapesProcess.ToList())
            foreach (var rubc in etape.RubriquesChoisies.ToList())
            {
                if (!rubc.LignesFabrication.Remove(ligne)) continue;
                if (rubc.rubrique is null && rubc.LignesFabrication.Count == 0) etape.RubriquesChoisies.Remove(rubc);
                if (etape.RubriquesChoisies.Count == 0) e.EtapesProcess.Remove(etape);
                return true;
            }
        return false;
    }

    // Lignes de sous-traitance de l'élément
    public static IEnumerable<LigneFabricationSousTraitance> Lignes(ElementDevis e) =>
        MoteurDevis.Lignes(e).OfType<LigneFabricationSousTraitance>();
}
