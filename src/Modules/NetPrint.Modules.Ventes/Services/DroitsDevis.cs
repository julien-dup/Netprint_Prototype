using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Noyau.Utilisateurs;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Droits PRT000P1 du programme DEV100 (devis) pour le profil connecté (recette du 27/11, profil DENNIS) : dans le 5250,
// le menu les contrôle avant d'appeler DEV100 (PRTAUTO) ; ici, chaque service des devis. « ** » = interdit :
//   - Total (AOPT01) : tout le module (liste, fiche, saisie, éditions, documents, menu) ;
//   - Création (AOPT02) : nouveau devis, copie, nouvelle version, hypothèse, renouvellement ;
//   - Modification (AOPT03) : saisie d'un devis existant ;
//   - Visualisation (AOPT05) : fiche du devis ;
//   - Édition (AOPT07) : récapitulatif et offre de prix.
// =====================================================================
internal sealed class DroitsDevis(IDroitsProgrammes droits)
{
    public const string Programme = "DEV100";

    public async Task<DroitsEcranDevis> LireAsync(string profil, CancellationToken ct = default)
    {
        var o = await droits.LireAsync(Programme, profil, ct);
        return new DroitsEcranDevis(!o.Total, !o.Total && !o.Creation, !o.Total && !o.Modification,
            !o.Total && !o.Visualisation, !o.Total && !o.Edition);
    }

    public static string Message(string action) => $"Votre profil n'a pas le droit {action} (programme DEV100, PRT000P1).";
}
