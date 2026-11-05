using System.Data.Odbc;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Moteur;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Port des livraisons (lot S3b-1) : sur les devis récents « à livrer » en port franco calculés par DEV100, le port est
// recalculé comme si le poids avait changé (SMODIF), puis comparé, livraison par livraison, au port enregistré (DEMTP1).
// Mesure, comme le golden master : n'échoue que si le calcul plante (un barème modifié depuis le devis donne un écart
// légitime). Rapport dans golden-master-Port.txt (bin/). Lecture seule.
public class CalculPortDb2Tests(ITestOutputHelper sortie)
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private readonly StringBuilder _rapport = new();

    private void Ecrire(string ligne)
    {
        sortie.WriteLine(ligne);
        _rapport.AppendLine(ligne);
    }

    private static List<CleDevis> DevisFranco(int nombre)
    {
        var cles = new List<CleDevis>();
        using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        cnx.Open();
        using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"""
            SELECT a.RDEV, a.RVERS, a.RHYPO, a.RCOUT FROM NP11F.D5000F a
            WHERE a.RSOC = ? AND a.RCOUT = 'C' AND a.DECLAL = 'A' AND a.DEPORT = 'F' AND a.DEPRA <> 0
              AND EXISTS (SELECT 1 FROM NP11F.D50001 l WHERE l.RSOC = a.RSOC AND l.RCOUT = a.RCOUT AND l.RDEV = a.RDEV
                          AND l.RVERS = a.RVERS AND l.RHYPO = a.RHYPO AND l.DEQTEL <> 0 AND l.DEMTP1 <> 0)
              AND NOT EXISTS (SELECT 1 FROM NP11F.D60001 z WHERE z.RSOC = a.RSOC AND z.RCOUT = a.RCOUT AND z.RDEV = a.RDEV
                          AND z.RVERS = a.RVERS AND z.RHYPO = a.RHYPO AND z.RELMT NOT IN (31, 32) AND z.DDNTRM = 0)
            ORDER BY a.DEDATA DESC, a.DEDATM DESC, a.DEDATJ DESC, a.RDEV DESC
            FETCH FIRST {nombre} ROWS ONLY
            """;
        cmd.Parameters.Add(new OdbcParameter { Value = BaseDeTest.Societe });
        using var rd = cmd.ExecuteReader();
        while (rd.Read())
            cles.Add(new CleDevis(Convert.ToInt32(rd.GetValue(0)), Convert.ToInt32(rd.GetValue(1)), Convert.ToInt32(rd.GetValue(2)),
                Convert.ToString(rd.GetValue(3))!.Trim()));
        return cles;
    }

    [FactDb2]
    public void Port_recalcule_compare_au_port_enregistre_par_DEV100()
    {
        var referentiel = new ReferentielDevisDb2(BaseDeTest.Configuration).Charger(BaseDeTest.Societe);
        var chargement = new ChargementDevisDb2(BaseDeTest.Configuration);
        var p = referentiel.Port;
        Ecrire($"=== Port des livraisons : {p.Baremes.Count} barèmes, {p.FraisTransporteurs.Count} transporteurs actifs, " +
               $"payant pour {(p.PayantPour ? "oui" : "non")}, méthode de poids « {p.MethodePoids} », tranches {string.Join(" ", p.Tranches)} ===");
        int livraisons = 0, justes = 0;
        foreach (var cle in DevisFranco(20))
        {
            var charge = chargement.Charger(BaseDeTest.Societe, cle, referentiel);
            Assert.NotNull(charge);
            var d = charge.Devis;
            var calcul = CalculDevis.Executer(d, referentiel, charge.PerteBobine, charge.Enregistre.Port, charge.Enregistre.Taux, _ => (0, 0));
            var r5 = calcul.Papiers.Values.Sum(x => x.PoidsSansGache);
            var r6 = calcul.Papiers.Keys.Sum(e => CalculDev100.T(calcul.Quantites[e].Ptfo, 3));
            var port = CalculPort.Calculer(new EntreesPort(d.enlevementAlivrer ?? "", d.typePort ?? "", d.transporteur?.Id ?? 0,
                d.FractionLivraisons, d.Quantite, charge.Enregistre.PoidsPapier, CalculDev100.T(r5, 3), CalculDev100.T(r6, 3),
                charge.LignesLivraison, LivraisonsModifiees: true), p);

            Ecrire("");
            Ecrire($"--- Devis {cle.Libelle} : quantité {d.Quantite}, fractions {d.FractionLivraisons}, transporteur du devis {d.transporteur?.Id}, " +
                   $"poids DEPOIP {charge.Enregistre.PoidsPapier.ToString("N2", Fr)} / recalculé {port.Poids.ToString("N3", Fr)} ; " +
                   $"port enregistré {charge.Enregistre.Port.ToString("N2", Fr)} / recalculé {port.Port.ToString("N2", Fr)}");
            foreach (var (avant, apres) in charge.LignesLivraison.Zip(port.Livraisons))
            {
                if (avant.QuantiteLivree == 0) continue;
                livraisons++;
                var juste = avant.MontantPort == apres.MontantPort;
                if (juste) justes++;
                Ecrire($"   {(juste ? "OK   " : "ÉCART")} prio {avant.Priorite} qté {avant.QuantiteLivree} dépt {avant.Departement} barème {avant.Bareme} : " +
                       $"transporteur {avant.Transporteur} / {apres.Transporteur}, poids {avant.PoidsALivrer} / {apres.PoidsALivrer}, " +
                       $"payant pour {avant.PoidsPayantPour} / {apres.PoidsPayantPour}, unité {avant.UnitePrix} / {apres.UnitePrix}, " +
                       $"port {avant.MontantPort.ToString("N2", Fr)} / {apres.MontantPort.ToString("N2", Fr)}, " +
                       $"mille + {avant.MontantPortMillePlus.ToString("N2", Fr)} / {apres.MontantPortMillePlus.ToString("N2", Fr)}");
            }
            foreach (var a in port.Anomalies) Ecrire($"   anomalie : {a}");
        }
        Ecrire("");
        Ecrire($"=== {justes} livraison(s) identique(s) à DEV100 sur {livraisons} ===");
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "golden-master-Port.txt"), _rapport.ToString(), Encoding.UTF8);
    }
}
