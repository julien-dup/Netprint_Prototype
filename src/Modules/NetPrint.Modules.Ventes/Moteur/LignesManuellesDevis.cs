using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Lignes d'opération et de matière ajoutées à la main dans le détail de fabrication (recette de Dennis du 18/11 :
// comme l'écran « Ajouter » de NETPRINT A, type de ligne O / M / S), d'après DEV105 (SPINI, CTRDDO, CTRDDM, écran
// DEV10503). La sous-traitance est dans SousTraitanceDevis (même rangement : rubrique libre de l'étape d'ordre 0).
//
// Opération (CTRDDO) : référence = section (3) + opération (3) ; section C800L1 (1213), opération D000L1 (1214), lien
// section / opération D100L1 (784) ; règle obligatoire et connue, CCOMS à blanc ou 'O' (843) ; temps unitaire = SOTPST
// et cadence = SOCAST du lien si la règle les utilise et qu'ils sont à 0 ; taux horaires du lien (non saisis : « Tx
// horaire » protégé) ; libellé = RSLB6 de la section + OLIB.
// Matière (CTRDDM) : référence = code matière ; 999999 = non codée : libellé obligatoire (45) et prix d'achat obligatoire
// (*IN49 : 1259) ; sinon matière C000L1 (783), libellé GNOM, prix et coefficient de la fiche (non saisis) ; règle
// obligatoire et connue, CCOMS à blanc ou 'M' (843).
// Boîtes (les trois types) : utilisée et nulle → 788, 789, 792, 793, 794 ; non utilisée et non nulle → 796.
// Précalculs (SPPREC) : proposés après les valeurs du lien (ils ne remplacent qu'une boîte à 0).
// Écarts : matière supprimée (GTAG = '*') refusée (783) ; séquence 0 comme une ligne insérée de DEV100.
// =====================================================================

public sealed record SaisieOperation
{
    public string Section { get; init; } = "";
    public int Operation { get; init; }
    public string Regle { get; init; } = "";
    public decimal Nombre { get; init; }
    public decimal Temps { get; init; }
    public decimal Cadence { get; init; }
    public decimal Quantite { get; init; }
    public decimal Diviseur { get; init; }
    public string Commentaire { get; init; } = "";
}

public sealed record SaisieMatiere
{
    public int Matiere { get; init; }                 // 999999 = non codée
    public string Libelle { get; init; } = "";        // DDLBRF, non codée seulement
    public string Regle { get; init; } = "";
    public decimal Nombre { get; init; }
    public decimal Temps { get; init; }
    public decimal Cadence { get; init; }
    public decimal Quantite { get; init; }
    public decimal Diviseur { get; init; }
    public decimal PrixAchat { get; init; }           // DDPXFP, non codée seulement
    public string Commentaire { get; init; } = "";
}

public static class LignesManuellesDevis
{
    public const int MatiereNonCodee = 999999;

    // Règles de calcul possibles pour un type de ligne (CCOMS à blanc ou égal au type)
    public static IReadOnlyList<RegleCalcul> Regles(ReferentielDevis r, string type) =>
        r.ReglesCalcul.Where(x => (x.TypeLigne ?? "").Trim() == "" || (x.TypeLigne ?? "").Trim() == type)
            .OrderBy(x => x.Id, StringComparer.Ordinal).ToList();

    // Opération d'une section (lien D100) ; null si absente
    public static OperationMachine? Operation(ReferentielDevis r, string section, int operation) =>
        r.OperationsMachines.FirstOrDefault(x => (x.section?.Id ?? "").Trim() == section.Trim() && x.Operation == operation);

    // Valeurs proposées des boîtes N, T, C, Q, D : temps et cadence standard du lien (opération), puis précalculs des
    // boîtes restées à 0 ; boîtes non utilisées par la règle à 0
    public static decimal[] ValeursProposees(ElementDevis e, RegleCalcul regle, OperationMachine? operation, decimal perteBobine)
    {
        var p = SousTraitanceDevis.Precalculer(e, regle, perteBobine);
        if (operation is not null)
        {
            if (regle.UtilisationTemps && operation.TempsStandard != 0) p[1] = operation.TempsStandard;
            if (regle.UtilisationCadence && operation.CadenceStandard != 0) p[2] = operation.CadenceStandard;
        }
        bool[] utilisees = [regle.UtilisationNombre, regle.UtilisationTemps, regle.UtilisationCadence, regle.UtilisationQuantite, regle.UtilisationDiviseur];
        for (var i = 0; i < 5; i++) if (!utilisees[i]) p[i] = 0;
        return p;
    }

    // Contrôles de DEV105 (CTRDDO) puis création de la ligne d'opération ; Erreur renseignée si refusée
    public static (LigneFabricationOperation? Ligne, string? Erreur) CreerOperation(ElementDevis e, ReferentielDevis r, SaisieOperation s)
    {
        var section = (s.Section ?? "").Trim().ToUpperInvariant();
        if (section == "" || r.OperationsMachines.All(x => (x.section?.Id ?? "").Trim() != section))
            return (null, $"Section {section} inexistante (1213)");
        if (r.OperationsMachines.All(x => x.Operation != s.Operation)) return (null, $"Opération {s.Operation} inexistante (1214)");
        var ope = Operation(r, section, s.Operation);
        if (ope is null) return (null, $"Opération {s.Operation} non rattachée à la section {section} (784)");
        if (Regle(r, s.Regle, "O") is not { } regle) return (null, ErreurRegle(r, s.Regle));
        var (nombre, temps, cadence) = (s.Nombre, s.Temps, s.Cadence);
        // CTRDDO : temps et cadence standard du lien si la règle les utilise et qu'ils ne sont pas saisis
        if (regle.UtilisationTemps && temps == 0) temps = ope.TempsStandard;
        if (regle.UtilisationCadence && cadence == 0) cadence = ope.CadenceStandard;
        if (Boites(regle, nombre, temps, cadence, s.Quantite, s.Diviseur) is { } erreurBoite) return (null, erreurBoite);
        return (new LigneFabricationOperation(e)
        {
            operationMachine = ope, regle = regle,
            Nombre = nombre, TempsUnitaire = temps, Cadence = cadence, Quantite = s.Quantite, Diviseur = s.Diviseur,
            Commentaire = SousTraitanceDevis.Tronquer(s.Commentaire, SousTraitanceDevis.LongueurCommentaire),
            Sequence = 0,
        }, null);
    }

    // Contrôles de DEV105 (CTRDDM) puis création de la ligne de matière ; Erreur renseignée si refusée
    public static (LigneFabricationMatiere? Ligne, string? Erreur) CreerMatiere(ElementDevis e, ReferentielDevis r, SaisieMatiere s)
    {
        Matiere? matiere = null;
        if (s.Matiere == MatiereNonCodee)
        {
            if (string.IsNullOrWhiteSpace(s.Libelle)) return (null, "Libellé obligatoire pour une matière non codée (45)");
        }
        else if ((matiere = r.MatiereSaisissable(s.Matiere)) is null) return (null, $"Matière {s.Matiere} inexistante (783)");
        if (Regle(r, s.Regle, "M") is not { } regle) return (null, ErreurRegle(r, s.Regle));
        if (Boites(regle, s.Nombre, s.Temps, s.Cadence, s.Quantite, s.Diviseur) is { } erreurBoite) return (null, erreurBoite);
        if (matiere is null && s.PrixAchat <= 0) return (null, "Prix d'achat obligatoire pour une matière non codée (1259)");
        return (new LigneFabricationMatiere(e)
        {
            matiere = matiere, regle = regle,
            Libelle = matiere is null ? SousTraitanceDevis.Tronquer(s.Libelle, SousTraitanceDevis.LongueurLibelle) : "",
            PrixAchat = matiere?.PrixAchat ?? s.PrixAchat, Coefficient = matiere?.Coefficient ?? 1,
            Nombre = s.Nombre, TempsUnitaire = s.Temps, Cadence = s.Cadence, Quantite = s.Quantite, Diviseur = s.Diviseur,
            Commentaire = SousTraitanceDevis.Tronquer(s.Commentaire, SousTraitanceDevis.LongueurCommentaire),
            Sequence = 0,
        }, null);
    }

    // Règle connue et permise pour le type (CCOMS à blanc ou égal au type) ; null sinon
    private static RegleCalcul? Regle(ReferentielDevis r, string? code, string type)
    {
        var c = (code ?? "").Trim();
        var regle = c == "" ? null : r.GetRegle(c);
        return regle is not null && (regle.TypeLigne ?? "").Trim() is var t && (t == "" || t == type) ? regle : null;
    }

    private static string ErreurRegle(ReferentielDevis r, string? code)
    {
        var c = (code ?? "").Trim();
        if (c == "") return "Règle de calcul obligatoire (843)";
        return r.GetRegle(c) is { } regle ? $"Règle de calcul {c} réservée aux lignes {(regle.TypeLigne ?? "").Trim()} (843)" : $"Règle de calcul {c} inexistante (843)";
    }

    private static string? Boites(RegleCalcul r, decimal nombre, decimal temps, decimal cadence, decimal quantite, decimal diviseur) =>
        SousTraitanceDevis.Boite(r.UtilisationNombre, nombre, "Nombre", 788)
        ?? SousTraitanceDevis.Boite(r.UtilisationTemps, temps, "Temps", 789)
        ?? SousTraitanceDevis.Boite(r.UtilisationCadence, cadence, "Cadence", 792)
        ?? SousTraitanceDevis.Boite(r.UtilisationQuantite, quantite, "Quantité", 793)
        ?? SousTraitanceDevis.Boite(r.UtilisationDiviseur, diviseur, "Diviseur", 794);
}
