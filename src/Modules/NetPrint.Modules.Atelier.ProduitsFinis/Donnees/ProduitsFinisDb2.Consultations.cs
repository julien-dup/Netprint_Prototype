using System.Data.Odbc;
using Microsoft.Extensions.Logging;
using NetPrint.Modules.Atelier.ProduitsFinis.Partage;
using NetPrint.Modules.Atelier.ProduitsFinis.Services;

namespace NetPrint.Modules.Atelier.ProduitsFinis.Donnees;

// =====================================================================
// Consultations (lot T2) : lecture de getUnitesEmplacements (ArticlesControllerGRAPPG) ; getEmplacementsArticle est dans le socle depuis SA1, réédition d'étiquette de GRAediteEtiquetteSSCC (DOS158NAV). Requêtes paramétrées, société de la
// session ; unités « en stock » : statut hors 0, 5, 6, 7 partout (le PHP gardait les unités sorties ou retournées dans la
// liste des unités d'une référence).
// =====================================================================

internal sealed partial class ProduitsFinisDb2
{
    private static readonly string StatutsHorsStock = string.Join(", ", ReglesConsultation.StatutsHorsStock.Select(s => $"'{s}'"));

    // Unités en stock (quantité > 0) des emplacements commençant par la saisie, triées par emplacement, article, SSCC ;
    // au plus « maximum » unités, plus une pour savoir si la liste est coupée
    public async Task<List<UniteAtelier>> UnitesEmplacementAsync(OdbcConnection cnx, int societe, string emplacement, int maximum,
        CancellationToken ct)
    {
        var unites = new List<UniteAtelier>();
        await using var rd = await Lire(cnx, $"""
            SELECT {ColonnesUnite}
            FROM {JointuresUnite}
            WHERE a.SOCIETE = ? AND a.QUANTITE_EX > 0 AND a.EMPLACEMENT LIKE CAST(? AS VARCHAR(40)) ESCAPE '\'
                  AND a.STATUT NOT IN ({StatutsHorsStock})
            ORDER BY a.EMPLACEMENT, a.ARTICLE, a.NUMERO_SSCC
            FETCH FIRST {maximum + 1} ROWS ONLY
            """, ct, societe, ReglesConsultation.DebutEmplacement(emplacement));
        while (await rd.ReadAsync(ct)) unites.Add(LireUnite(rd));
        return unites;
    }

    // Réédition de l'étiquette d'une unité : programme DOS158NAV de l'IBM i (bibliothèque des programmes) ; false si l'appel
    // échoue (journalisé)
    public async Task<bool> ReediterEtiquetteAsync(OdbcConnection cnx, int societe, string sscc, string profil, CancellationToken ct)
    {
        var parametre = ReglesConsultation.ParametreReedition(societe, sscc, profil);
        try
        {
            await Executer(cnx, null, "CALL QSYS2.QCMDEXC(?)", ct,
                $"CALL PGM({BibliothequePgm}/DOS158NAV) PARM('{parametre.Replace("'", "''")}')");
            return true;
        }
        catch (OdbcException ex)
        {
            Journal.LogWarning(ex, "Atelier : DOS158NAV non exécuté (société {Societe}, unité {Sscc}, profil {Profil})", societe, sscc, profil);
            return false;
        }
    }
}
