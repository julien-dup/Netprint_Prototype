using NetPrint.Modules.Ventes.Donnees;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Chargement du référentiel de calcul des devis (lot S1b) sur la base de test : tous les caches doivent se charger
// sans erreur pour la société d'essai. Ignoré sans connexion DB2 sur le poste.
public class ReferentielDevisDb2Tests
{
    [FactDb2]
    public void Le_referentiel_de_la_societe_de_test_se_charge_sans_erreur()
    {
        var r = new ReferentielDevisDb2(BaseDeTest.Configuration).Charger(BaseDeTest.Societe);

        Assert.DoesNotContain(r.Anomalies, a => a.StartsWith("Erreur de chargement"));
        Assert.False(string.IsNullOrWhiteSpace(r.NomSociete));
        Assert.NotEmpty(r.UnitesVente);
        Assert.NotEmpty(r.TypesProduit);
        Assert.NotEmpty(r.ReglesCalcul);
        Assert.NotEmpty(r.MachinesImpression);
        Assert.NotEmpty(r.OperationsMachines);
        Assert.NotEmpty(r.Rubriques);
        Assert.NotEmpty(r.RubriquesImpression);
        Assert.NotEmpty(r.SousSortes);
    }

    [FactDb2]
    public void Les_modeles_de_lignes_des_rubriques_ont_leur_regle_de_calcul()
    {
        var r = new ReferentielDevisDb2(BaseDeTest.Configuration).Charger(BaseDeTest.Societe);

        var lignes = r.Rubriques.SelectMany(x => x.LiensMachine).SelectMany(l => l.LignesDetail).ToList();
        Assert.NotEmpty(lignes);
        Assert.All(lignes, l => Assert.NotNull(l.regle));
    }
}
