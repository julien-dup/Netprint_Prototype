using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Chargement complet d'un devis dans le modèle du moteur (lot S1c), en lecture seule sur la base de test.
// Les devis sont choisis par SQL parmi les plus récents de la société d'essai ayant des éléments et des lignes.
public class ChargementDevisDb2Tests(ITestOutputHelper sortie)
{
    // calculesParDev100 : seulement les devis calculés par DEV100 : pied renseigné (DEPRA) et tours mille plus renseignés
    // sur chaque élément (DDNTRM, toujours ≥ 1 dans DEV100). Les devis enregistrés par le port WinDev ont DDNTRM et
    // DDNML à 0 (parfois DEPRA aussi) et des résultats arrondis à 2 décimales.
    internal static List<CleDevis> DevisRecents(int nombre, bool calculesParDev100 = false, int societe = BaseDeTest.Societe)
    {
        var cles = new List<CleDevis>();
        using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        cnx.Open();
        using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"""
            SELECT a.RDEV, a.RVERS, a.RHYPO, a.RCOUT FROM NP11F.D5000F a
            WHERE a.RSOC = ? AND a.RCOUT = 'C' {(calculesParDev100 ? "AND a.DEPRA <> 0 AND NOT EXISTS (SELECT 1 FROM NP11F.D60001 z WHERE z.RSOC = a.RSOC AND z.RCOUT = a.RCOUT AND z.RDEV = a.RDEV AND z.RVERS = a.RVERS AND z.RHYPO = a.RHYPO AND z.RELMT NOT IN (31, 32) AND z.DDNTRM = 0)" : "")}
              AND EXISTS (SELECT 1 FROM NP11F.D60001 e WHERE e.RSOC = a.RSOC AND e.RCOUT = a.RCOUT AND e.RDEV = a.RDEV
                          AND e.RVERS = a.RVERS AND e.RHYPO = a.RHYPO AND e.RELMT NOT IN (31, 32))
              AND EXISTS (SELECT 1 FROM NP11F.D60002 l WHERE l.RSOC = a.RSOC AND l.RCOUT = a.RCOUT AND l.RDEV = a.RDEV
                          AND l.RVERS = a.RVERS AND l.RHYPO = a.RHYPO)
            ORDER BY a.DEDATA DESC, a.DEDATM DESC, a.DEDATJ DESC, a.RDEV DESC
            FETCH FIRST {nombre} ROWS ONLY
            """;
        cmd.Parameters.Add(new OdbcParameter { Value = societe });
        using var rd = cmd.ExecuteReader();
        while (rd.Read())
            cles.Add(new CleDevis(Convert.ToInt32(rd.GetValue(0)), Convert.ToInt32(rd.GetValue(1)), Convert.ToInt32(rd.GetValue(2)),
                Convert.ToString(rd.GetValue(3))!.Trim()));
        return cles;
    }

    [FactDb2]
    public void Les_devis_recents_de_la_societe_de_test_se_chargent_avec_leurs_lignes()
    {
        var referentiel = new ReferentielDevisDb2(BaseDeTest.Configuration).Charger(BaseDeTest.Societe);
        var chargement = new ChargementDevisDb2(BaseDeTest.Configuration);
        var cles = DevisRecents(10);
        Assert.NotEmpty(cles);

        foreach (var cle in cles)
        {
            var charge = chargement.Charger(BaseDeTest.Societe, cle, referentiel);
            Assert.NotNull(charge);
            var devis = charge.Devis;
            var lignesModele = devis.Elements.Append(devis.Prepresse).Append(devis.Faconnage)
                .Sum(e => e.LignesImpression.Count + e.EtapesProcess.Sum(x => x.RubriquesChoisies.Sum(r => r.LignesFabrication.Count)));

            sortie.WriteLine($"Devis {cle.Numero}/{cle.Version}/{cle.Hypothese} « {devis.Designation.Trim()} » : " +
                $"{devis.Elements.Count} élément(s), {lignesModele} ligne(s) chargée(s) sur {charge.Enregistre.Lignes.Count} en base, " +
                $"PR {charge.Enregistre.PrixRevient} €, PV remis {charge.Enregistre.PvRemis}");
            foreach (var a in charge.Anomalies) sortie.WriteLine($"   anomalie : {a}");

            Assert.Equal(cle.Numero, devis.Id);
            Assert.False(devis.IsNew);
            Assert.NotEmpty(devis.Elements);
            Assert.Equal(devis.Elements.Count, charge.Enregistre.Elements.Count);
            Assert.NotEmpty(charge.Enregistre.Lignes);
            Assert.True(lignesModele > 0, "aucune ligne de fabrication dans le modèle");
            // Chaque ligne du modèle garde son n° de ligne D60002 pour la comparaison du lot S2
            var numeros = devis.Elements.Append(devis.Prepresse).Append(devis.Faconnage)
                .SelectMany(e => e.LignesImpression.Concat(e.EtapesProcess.SelectMany(x => x.RubriquesChoisies.SelectMany(r => r.LignesFabrication))))
                .Select(l => l.NumeroLigne).ToList();
            Assert.All(numeros, n => Assert.True(n > 0));
        }
    }

    [FactDb2]
    public void Un_devis_inexistant_renvoie_null()
    {
        var referentiel = new ReferentielDevisDb2(BaseDeTest.Configuration).Charger(BaseDeTest.Societe);
        var charge = new ChargementDevisDb2(BaseDeTest.Configuration).Charger(BaseDeTest.Societe, new CleDevis(0, 0, 0, "C"), referentiel);
        Assert.Null(charge);
    }
}
