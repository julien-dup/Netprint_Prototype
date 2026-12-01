using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Modification d'une ligne de fabrication par double clic (recette de Dennis du 18/11 après-midi), comme l'option 2 de
// l'écran 10/11 de DEV100 (SPMODL, CODEOP 'M') → DEV105 directement sur l'écran DEV10503 : type, référence et règle en
// lecture ; boîtes de la règle (une boîte donnée par une réponse de la rubrique reste celle de la réponse), libellé
// (non codée), commentaire et prix (matière non codée : prix d'achat ; sous-traitance non codée ou lien sans prix :
// prix fixe / proportionnel / deux valeurs, SPCAPX) modifiables ; mêmes contrôles qu'à l'ajout (788-796, 45, 1291,
// 1266, 1259). Les lignes d'impression ne s'ouvrent pas (leurs boîtes se modifient dans la grille).
// =====================================================================

// Valeurs saisies dans la fenêtre de modification (PrixFixe = prix d'achat pour une matière non codée)
public sealed record ModificationLigne
{
    public decimal Nombre { get; init; }
    public decimal Temps { get; init; }
    public decimal Cadence { get; init; }
    public decimal Quantite { get; init; }
    public decimal Diviseur { get; init; }
    public string Libelle { get; init; } = "";
    public decimal PrixFixe { get; init; }
    public decimal PrixProportionnel { get; init; }
    public decimal QuantiteProportionnelle { get; init; }
    public decimal Valeur1 { get; init; }
    public decimal Quantite1 { get; init; }
    public decimal Valeur2 { get; init; }
    public decimal Quantite2 { get; init; }
    public string Commentaire { get; init; } = "";
}

// Mode de saisie des prix d'une ligne
public enum PrixLigne { TauxOperation, FicheMatiere, AchatMatiere, LienSousTraitance, SaisiSousTraitance }

// Ligne présentée dans la fenêtre de modification
public sealed record LigneAModifier(
    string Type, string Reference, string Designation, RegleCalcul? Regle, decimal[] Boites, bool[] BoitesParReponse,
    string Commentaire, bool LibelleSaisi, string Libelle, PrixLigne Prix, decimal PrixFixe, decimal PrixProportionnel,
    decimal QuantiteProportionnelle, string TextePrix);

public static class ModificationLigneDevis
{
    // Recette du 30/11 (Dennis, décision de Julien du 01/12) : les lignes d'impression aussi (la modification est perdue si
    // l'impression est reconstituée : machine ou couleurs changées)
    public static bool Modifiable(LigneFabrication l) =>
        l.regle is not null && l is LigneFabricationOperation or LigneFabricationMatiere or LigneFabricationSousTraitance;

    public static LigneAModifier AModifier(LigneFabrication l)
    {
        string Ref() { try { return l.GetReference(); } catch (NullReferenceException) { return "?"; } }
        string Des() { try { return l.GetDesignationReference(); } catch (NullReferenceException) { return ""; } }
        decimal[] boites = [l.Nombre, l.TempsUnitaire, l.Cadence, l.Quantite, l.Diviseur];
        bool[] parReponse = [l.ReponseNombre > 0, l.ReponseTemps > 0, l.ReponseCadence > 0, l.ReponseQuantite > 0, l.ReponseDiviseur > 0];
        var commentaire = l.Commentaire ?? "";
        return l switch
        {
            LigneFabricationOperation o => new("O", Ref(), Des(), l.regle, boites, parReponse, commentaire, false, "",
                PrixLigne.TauxOperation, 0, 0, 0,
                o.operationMachine is { } om ? $"machine {om.TauxHoraireMachine:N2}, main-d'œuvre {om.TauxHoraireMO:N2} / h" : ""),
            LigneFabricationMatiere { matiere: null } m => new("M", Ref(), Des(), l.regle, boites, parReponse, commentaire, true,
                m.Libelle ?? "", PrixLigne.AchatMatiere, m.PrixAchat, 0, 0, ""),
            LigneFabricationMatiere m => new("M", Ref(), Des(), l.regle, boites, parReponse, commentaire, false, "",
                PrixLigne.FicheMatiere, m.PrixAchat, 0, 0, $"{m.PrixAchat:N2} × {m.Coefficient:0.###}"),
            LigneFabricationSousTraitance s => new("S", Ref(), Des(), l.regle, boites, parReponse, commentaire,
                s.operationSousTraitance?.Operation == SousTraitanceDevis.NonCodee, (s.operationSousTraitance?.Nom ?? "").Trim(),
                PrixSaisis(s) ? PrixLigne.SaisiSousTraitance : PrixLigne.LienSousTraitance, s.PrixFixe, s.PrixProp, s.QuantiteProp,
                $"fixe {s.PrixFixe:N2}, proportionnel {s.PrixProp:N2} pour {s.QuantiteProp:N0}"),
            _ => throw new ArgumentException("Ligne non modifiable", nameof(l)),
        };
    }

    // Sous-traitance dont les prix se saisissent : non codée, opération inconnue ou lien sans prix (*IN49 / *IN48)
    private static bool PrixSaisis(LigneFabricationSousTraitance s) =>
        s.operationSousTraitance is not { } ope || SousTraitanceDevis.PrixASaisir(ope, ope.Operation);

    // Contrôles de DEV105 sur l'écran 2 ; prix retenus (fixe, proportionnel, quantité ; prix d'achat d'une matière)
    public static (string? Erreur, decimal Fixe, decimal Prop, decimal Qte) Controler(LigneFabrication l, ModificationLigne m)
    {
        var r = l.regle!;
        string? Boite(bool utilisee, bool parReponse, decimal valeur, string nom, int code) =>
            parReponse ? null : SousTraitanceDevis.Boite(utilisee, valeur, nom, code);
        var erreurBoite = Boite(r.UtilisationNombre, l.ReponseNombre > 0, m.Nombre, "Nombre", 788)
            ?? Boite(r.UtilisationTemps, l.ReponseTemps > 0, m.Temps, "Temps", 789)
            ?? Boite(r.UtilisationCadence, l.ReponseCadence > 0, m.Cadence, "Cadence", 792)
            ?? Boite(r.UtilisationQuantite, l.ReponseQuantite > 0, m.Quantite, "Quantité", 793)
            ?? Boite(r.UtilisationDiviseur, l.ReponseDiviseur > 0, m.Diviseur, "Diviseur", 794);
        if (erreurBoite is not null) return (erreurBoite, 0, 0, 0);
        switch (l)
        {
            case LigneFabricationMatiere { matiere: null }:
                if (string.IsNullOrWhiteSpace(m.Libelle)) return ("Libellé obligatoire pour une matière non codée (45)", 0, 0, 0);
                if (m.PrixFixe <= 0) return ("Prix d'achat obligatoire pour une matière non codée (1259)", 0, 0, 0);
                return (null, m.PrixFixe, 0, 0);
            case LigneFabricationSousTraitance s:
                if (s.operationSousTraitance?.Operation == SousTraitanceDevis.NonCodee && string.IsNullOrWhiteSpace(m.Libelle))
                    return ("Libellé obligatoire pour une sous-traitance non codée (45)", 0, 0, 0);
                if (!PrixSaisis(s)) return (null, s.PrixFixe, s.PrixProp, s.QuantiteProp);
                return SousTraitanceDevis.PrixSaisis(m.PrixFixe, m.PrixProportionnel, m.QuantiteProportionnelle,
                    m.Valeur1, m.Quantite1, m.Valeur2, m.Quantite2);
            default:
                return (null, 0, 0, 0);
        }
    }

    // Libellé et prix appliqués à la ligne (après contrôle) ; true s'ils ont changé
    public static bool AppliquerPrix(LigneFabrication l, ModificationLigne m, decimal fixe, decimal prop, decimal qte)
    {
        var libelle = SousTraitanceDevis.Tronquer(m.Libelle, SousTraitanceDevis.LongueurLibelle);
        switch (l)
        {
            case LigneFabricationMatiere { matiere: null } mat:
                if (mat.PrixAchat == fixe && mat.Libelle == libelle) return false;
                mat.PrixAchat = fixe;
                mat.Libelle = libelle;
                return true;
            case LigneFabricationSousTraitance s:
                var change = s.PrixFixe != fixe || s.PrixProp != prop || s.QuantiteProp != qte;
                s.PrixFixe = fixe; s.PrixProp = prop; s.QuantiteProp = qte;
                if (s.operationSousTraitance is { Operation: SousTraitanceDevis.NonCodee } ope && (ope.Nom ?? "").Trim() != libelle)
                {
                    ope.Nom = libelle;   // opération non codée propre à la ligne
                    change = true;
                }
                return change;
            default:
                return false;
        }
    }
}
