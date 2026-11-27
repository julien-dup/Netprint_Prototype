using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Contrôle du calcul d'un devis (lots S2a, S2d) : chargement du devis enregistré par DEV100, recalcul à blanc par le
// moteur et comparaison ligne par ligne. Lecture seule.
// La société vient de la session et la restriction représentant s'applique comme pour les autres fenêtres de la fiche.
// =====================================================================
internal sealed record ControleCalcul(EnteteComplement Entete, RapportControle Rapport);

internal sealed class ControleCalculDevis(
    ChargementDevisDb2 chargement, ReferentielsDevis referentiels,
    ComplementsDevisDb2 complements, ConsultationDevisDb2 consultation, IUtilisateurCourant utilisateur, DroitsDevis droits)
{
    // Écran « Contrôle du calcul » : null si le devis n'existe pas ou n'est pas accessible à l'utilisateur
    public async Task<ControleCalcul?> ControlerAsync(CleDevis cle, ModeRecalcul mode, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!(await droits.LireAsync(u.Profil, ct)).Acces) return null;   // DEV100 : Total interdit (27/11)
        var e = await complements.LireEnteteAsync(u.Societe, cle, ct);
        if (e is null) return null;
        var impose = await consultation.RepresentantImposeAsync(u.Societe, u.Profil, ct);
        if (impose is not null && e.Representant != impose) return null;

        var rapport = await ControlerAsync(u.Societe, cle, mode, ct);
        if (rapport is null) return null;
        var estClient = e.Rcli != 0;
        var entete = new EnteteComplement(cle, estClient,
            estClient ? $"{e.Rgen} {e.Rcli}" : e.Rprosp.ToString(),
            estClient ? e.Cnom : e.Drs,
            e.Dedes1, e.Dedes2);
        return new ControleCalcul(entete, rapport);
    }

    // null si le devis n'existe pas
    public async Task<RapportControle?> ControlerAsync(int societe, CleDevis cle, ModeRecalcul mode, CancellationToken ct = default)
    {
        var referentiel = await referentiels.ObtenirAsync(societe, ct);
        var charge = await Task.Run(() => chargement.Charger(societe, cle, referentiel), ct);
        return charge is null ? null : RecalculABlanc.Executer(charge, referentiel, mode);
    }
}
