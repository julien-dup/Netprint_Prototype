using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;

namespace NetPrint.Modules.Ventes.Tests.Edi;

// Éditions « À fabriquer » et « Commandes fermes » (lot 8) : quantité totalisée, groupes par n° produit, critères, lecture NP11F
public class EditionsEdiTests
{
    private static LigneEditionEdi E(int produit, long qte, long repondue = 0) =>
        new(TableauBordEdiTests.Ligne() with { Produit = produit, Quantite = qte, QuantiteRepondue = repondue }, "", "", "", "");

    [Fact]
    public void Quantite_a_fabriquer_demandee_moins_repondue_jamais_negative()
    {
        var l = TableauBordEdiTests.Ligne() with { Quantite = 500, QuantiteRepondue = 200 };
        Assert.Equal(300, RegleEditionsEdi.Quantite(TypeEditionEdi.AFabriquer, l));
        Assert.Equal(0, RegleEditionsEdi.Quantite(TypeEditionEdi.AFabriquer, l with { QuantiteRepondue = 600 }));
        Assert.Equal(500, RegleEditionsEdi.Quantite(TypeEditionEdi.CommandesFermes, l));
        Assert.Equal(("Remplacé", "Clôturé", ""), (RegleEditionsEdi.StatutArticle("O"), RegleEditionsEdi.StatutArticle("C"), RegleEditionsEdi.StatutArticle("")));
    }

    [Fact]
    public void Groupes_par_numero_de_produit_avec_total()
    {
        var g = RegleEditionsEdi.Grouper(TypeEditionEdi.AFabriquer, [E(123, 500, 100), E(123, 50), E(456, 10)]);
        Assert.Equal([123, 456], g.Select(x => x.Produit));
        Assert.Equal([450L, 10L], g.Select(x => x.Total));
        Assert.Equal(2, g[0].Lignes.Count);
        Assert.Empty(RegleEditionsEdi.Grouper(TypeEditionEdi.CommandesFermes, []));
    }

    [Fact]
    public void Message_recu_deux_fois_compte_une_fois_a_fabriquer()
    {
        LigneEditionEdi[] deux = [E(123, 15000) with { Ligne = E(123, 15000).Ligne with { Id = 1 } }, E(123, 15000) with { Ligne = E(123, 15000).Ligne with { Id = 2 } }];
        Assert.Single(RegleEditionsEdi.SansDoublons(TypeEditionEdi.AFabriquer, deux));
        Assert.Equal(2, RegleEditionsEdi.SansDoublons(TypeEditionEdi.CommandesFermes, deux).Count);   // chaque version, comme le WinDev
    }

    [Fact]
    public void Periode_et_assistante_obligatoires()
    {
        var j = new DateOnly(2026, 3, 19);
        CriteresEditionEdi C() => new() { Assistante = " cd ", ReceptionDu = j, ReceptionAu = j };
        Assert.Equal("CD", RegleEditionsEdi.Normaliser(C()).Assistante);
        Assert.Throws<RegleMetierException>(() => RegleEditionsEdi.Normaliser(new CriteresEditionEdi { Assistante = "CD", ReceptionAu = j }));
        Assert.Throws<RegleMetierException>(() => RegleEditionsEdi.Normaliser(new CriteresEditionEdi { Assistante = "CD", ReceptionDu = j }));
        var inverse = C(); inverse.ReceptionDu = j.AddDays(1);
        Assert.Throws<RegleMetierException>(() => RegleEditionsEdi.Normaliser(inverse));
        var sansAssistante = C(); sansAssistante.Assistante = "";
        Assert.Throws<RegleMetierException>(() => RegleEditionsEdi.Normaliser(sansAssistante));
        var sansGeneral = C(); sansGeneral.CompteClient = 20;
        Assert.Throws<RegleMetierException>(() => RegleEditionsEdi.Normaliser(sansGeneral));
    }

    // ---------- NP11F ----------

    [FactDb2(Skip = "DONNÉES DB2 (03/12) : jeu d'essai de la base de test changé, test à revoir. Échec : Assert.NotEmpty() Failure: Collection was empty")]
    public async Task Editions_lues_sur_NP11F()
    {
        var donnees = new TableauBordEdiDb2(BaseDeTest.Configuration);
        // Commandes fermes de CD reçues le 19/03/2026 (en anomalie sur NP11F)
        var (fermes, _) = await donnees.EditionAsync(BaseDeTest.Societe, new CriteresEditionEdi
        {
            Type = TypeEditionEdi.CommandesFermes, Assistante = "CD", ReceptionDu = new DateOnly(2026, 3, 19), ReceptionAu = new DateOnly(2026, 3, 19),
        }, null, default);
        Assert.NotEmpty(fermes);
        Assert.All(fermes, e => Assert.True(e.Ligne.Contrat == "" && e.Ligne.Statut is "AT" or "AN" && e.Ligne.Assistante == "CD" && e.Ligne.TypeMessage != "3"));
        Assert.Equal(fermes.Select(e => e.Ligne.Produit).Order(), fermes.Select(e => e.Ligne.Produit));   // triées par n° produit

        // À fabriquer de CD en 2023 (confirmées à fabriquer)
        var (afab, _) = await donnees.EditionAsync(BaseDeTest.Societe, new CriteresEditionEdi
        {
            Type = TypeEditionEdi.AFabriquer, Assistante = "CD", ReceptionDu = new DateOnly(2023, 1, 1), ReceptionAu = new DateOnly(2023, 12, 31),
        }, null, default);
        Assert.NotEmpty(afab);
        Assert.Equal(afab.Select(e => e.Ligne.Produit).Order(), afab.Select(e => e.Ligne.Produit));
        Assert.All(afab, e => Assert.True(e.Ligne.EstAppel && e.Ligne.LignesSoldees == 0
                                          && ((e.Ligne.AFabriquer && e.Ligne.Statut is "NC" or "VA" or "VM" or "CO" or "CM") || e.Ligne.Statut == "NR")));
    }
}
