using System.Data.Odbc;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// En-tête d'un dossier verrouillé dans la transaction d'enregistrement d'un chapitre (éléments, texte libre, données de
// fabrication…) : accès (type 1 ou 2, représentant imposé), refus si soldé ; date de saisie et client pour l'historique DOS040.
// =====================================================================
internal static class VerrouDossierDb2
{
    public sealed record DossierVerrouille(int Date, int CompteGeneral, int CompteClient);

    // quoi : la fin du message de refus d'un dossier soldé (« ses éléments ne peuvent plus être modifiés »…)
    public static async Task<DossierVerrouille> VerrouillerAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string cle,
        int? representant, string quoi, CancellationToken ct)
    {
        object?[] acces = representant is null ? [societe, numero, cle] : [societe, numero, cle, representant];
        await using var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT a.CCTAGS, a.CCDATA * 10000 + a.CCDATM * 100 + a.CCDATJ, a.RGEN, a.RCLI FROM {b}.AB001 a
            WHERE {ChapitresDossierDb2.FiltreAcces("a", representant)} WITH RS USE AND KEEP EXCLUSIVE LOCKS
            """, ct, acces);
        if (!await rd.ReadAsync(ct)) throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus ou ne vous est pas accessible.");
        if (rd.Texte(0) != "") throw new RegleMetierException($"Le dossier est soldé : {quoi}.");
        return new DossierVerrouille(rd.Entier(1), rd.Entier(2), rd.Entier(3));
    }
}
