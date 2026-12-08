using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Modules.Ventes.Tests.Commandes;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Tests.Produits;

// Tarifs quantités d'un produit (FEN_TarifQte, R9, R10) : règles, puis création, modification (conflit entre deux postes), copie et
// suppression sur un produit d'essai de Clarins, avec des dates 2099 (jamais retenues par la cascade de prix des commandes), supprimés à la fin
[Collection("Produit d'essai de Clarins")]   // le test de clôture du même produit ne tourne pas en même temps
public class TarifProduitTests
{
    private static SaisieTarifProduit Saisie(params SaisieTranche[] tranches) =>
        new() { Produit = 1, CompteGeneral = 411100, CompteClient = 376, Application = new DateOnly(2099, 12, 31), Tranches = [.. tranches] };

    private static SaisieTranche Tranche(int min, int max, decimal prix = 10m, string unite = "LM") =>
        new() { Minimum = min, Maximum = max, PrixVente = prix, Unite = unite };

    private static string Erreur(SaisieTarifProduit s) => Assert.Throws<RegleMetierException>(() => ReglesTarifProduit.Controler(s)).Message;

    [Fact]
    public void Tranches_valides_triees_lignes_vides_ignorees()
    {
        var s = Saisie(Tranche(1000, 4999, 9m, " LM "), new SaisieTranche(), Tranche(1, 999));
        s.Commentaire = "  Grille  ";
        var t = ReglesTarifProduit.Controler(s);
        Assert.Equal([1, 1000], t.Select(x => x.Minimum));
        Assert.Equal("LM", t[1].Unite);
        Assert.Equal("Grille", s.Commentaire);
    }

    [Fact]
    public void Controles_R9_R10()
    {
        Assert.Equal("Au moins une ligne doit être saisie.", Erreur(Saisie(new SaisieTranche())));
        Assert.Equal("Ligne 1 : la quantité mini doit être renseignée.", Erreur(Saisie(new SaisieTranche { Maximum = 10 })));
        Assert.Equal("Ligne 1 : la quantité maxi doit être renseignée.", Erreur(Saisie(new SaisieTranche { Minimum = 10 })));
        Assert.Equal("Ligne 1 : la quantité de fin doit être supérieure à la quantité de début.", Erreur(Saisie(Tranche(10, 10))));
        Assert.Equal("Ligne 1 : le prix de vente doit être renseigné.", Erreur(Saisie(Tranche(1, 10, 0m))));
        Assert.Equal("Ligne 1 : l'unité doit être renseignée.", Erreur(Saisie(Tranche(1, 10, 1m, ""))));
        Assert.StartsWith("Ligne 1 : un prix", Erreur(Saisie(Tranche(1, 10, 1.234m))));
        var version = Tranche(1, 10); version.Version = 1;
        Assert.Equal("Ligne 1 : le n° de devis doit être renseigné.", Erreur(Saisie(version)));

        var sansDate = Saisie(Tranche(1, 10)); sansDate.Application = null;
        Assert.Equal("La date doit être renseignée.", Erreur(sansDate));
        var sansClient = Saisie(Tranche(1, 10)); sansClient.CompteClient = null;
        Assert.Equal("Le client doit être renseigné.", Erreur(sansClient));
        // Tarif général du produit : ni compte général ni client
        var general = Saisie(Tranche(1, 10)); (general.CompteGeneral, general.CompteClient) = (null, null);
        ReglesTarifProduit.Controler(general);

        var trop = Saisie([.. Enumerable.Range(0, 29).Select(i => Tranche(i * 10 + 1, i * 10 + 9))]);
        Assert.Equal("Un tarif ne peut compter plus de 28 tranches.", Erreur(trop));
    }

    [Fact]
    public void Modification_d_un_ancien_tarif_tranches_lues_non_recontrolees()
    {
        // Ancien tarif du WinDev : la tranche 50-60 est englobée dans 1-100 (A8) et la version est saisie sans devis
        TrancheEnregistree Lue(int min, int max, int version = 0) => new(min, max, 10m, 0m, "LM", 0, version, 0);
        var lues = new[] { Lue(1, 100, 1), Lue(50, 60) };
        var s = Saisie([.. lues.Select(t => new SaisieTranche { Minimum = t.Minimum, Maximum = t.Maximum, PrixVente = t.PrixVente, Unite = t.Unite, Version = t.Version })]);
        s = new SaisieTarifProduit { Produit = 1, Tranches = s.Tranches, Origine = new(new(411100, 376, 20200101), "", "N", lues), Commentaire = "Nouveau" };
        Assert.Equal(2, ReglesTarifProduit.Controler(s).Count);
        // Une tranche changée qui chevauche une tranche lue est refusée ; une tranche lue recopiée aussi
        s.Tranches.Add(Tranche(90, 200));
        Assert.StartsWith("Ligne 3 : la quantité saisie", Erreur(s));
        s.Tranches[2] = new SaisieTranche { Minimum = 50, Maximum = 60, PrixVente = 10m, Unite = "LM" };
        Assert.StartsWith("Ligne 3 : la quantité saisie", Erreur(s));
    }

    [Fact]
    public void Chevauchement_des_tranches_y_compris_une_tranche_qui_en_englobe_une_autre()
    {
        Assert.Equal("Ligne 2 : la quantité saisie est déjà comprise dans une borne de quantités (ligne 1).", Erreur(Saisie(Tranche(1, 100), Tranche(100, 200))));
        Assert.StartsWith("Ligne 2 : la quantité saisie", Erreur(Saisie(Tranche(50, 100), Tranche(1, 60))));
        // A8 : le WinDev laissait passer une tranche qui englobe entièrement une tranche précédente
        Assert.StartsWith("Ligne 2 : la quantité saisie", Erreur(Saisie(Tranche(50, 60), Tranche(1, 100))));
        ReglesTarifProduit.Controler(Saisie(Tranche(1, 99), Tranche(100, 200)));
    }

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    private static ProduitsService Service()
    {
        var u = new Utilisateur();
        return new(new ProduitsDb2(BaseDeTest.Configuration), new TiersService(new TiersDb2(BaseDeTest.Configuration), u, global::NetPrint.Modules.Ventes.Tests.Commandes.DroitsSimules.Base(u)), u, new DroitsSimules(u));
    }

    [FactDb2Ecriture]
    public async Task Creation_modification_conflit_copie_et_suppression()
    {
        var service = Service();
        var r = await service.RechercherAsync(new CriteresProduits { CompteGeneral = BaseDeTest.CompteGeneral, CompteClient = BaseDeTest.CompteClient });
        var numero = r.Lignes.First(p => !p.Cloture).Numero;
        var cle = new CleTarifProduit(BaseDeTest.CompteGeneral, BaseDeTest.CompteClient, 20991231);
        var copie = cle with { Date = 20991230 };
        Assert.Null(await service.PreparerTarifAsync(numero, cle, false));   // clé libre (sinon : reste d'un essai interrompu)
        Assert.Null(await service.PreparerTarifAsync(numero, copie, false));
        try
        {
            var s = (await service.PreparerTarifAsync(numero, null, false))!;
            Assert.Equal(BaseDeTest.CompteClient, s.CompteClient);         // client du produit proposé
            var unite = s.Unites.Select(u => u.Code).FirstOrDefault(u => u == "LM") ?? s.Unites[0].Code;
            s.Application = new DateOnly(2099, 12, 31);
            s.Commentaire = "Essai NetPrint";
            s.Tranches.Clear();
            s.Tranches.AddRange([Tranche(1000, 4999, 9m, unite), Tranche(1, 999, 10.5m, unite)]);
            s.Tranches[0].PrixRevient = 5m;
            await service.EnregistrerTarifAsync(s);

            var lu = (await service.LireAnnexesAsync(numero))!.Tarifs.Single(t => t.Cle == cle);
            Assert.Equal("Essai NetPrint", lu.Commentaire);
            Assert.Equal([(1, 999, 10.5m, 0m), (1000, 4999, 9m, 5m)], lu.Tranches.Select(t => (t.Minimum, t.Maximum, t.PrixVente, t.PrixRevient)));

            var doublon = (await service.PreparerTarifAsync(numero, null, false))!;
            doublon.Application = new DateOnly(2099, 12, 31);
            doublon.Tranches[0] = Tranche(1, 10, 1m, unite);
            Assert.Equal("Ce tarif existe déjà.", (await Assert.ThrowsAsync<RegleMetierException>(() => service.EnregistrerTarifAsync(doublon))).Message);

            // Deux postes ouvrent le tarif ; le second enregistre après le premier : refusé
            var poste1 = (await service.PreparerTarifAsync(numero, cle, false))!;
            var poste2 = (await service.PreparerTarifAsync(numero, cle, false))!;
            Assert.True(poste1.Modification);
            poste1.Tranches[0].PrixVente = 11m;
            poste1.Tranches.Add(Tranche(5000, 9999, 8m, unite));
            poste1.ProrataSurface = true;
            await service.EnregistrerTarifAsync(poste1);
            poste2.Commentaire = "Autre poste";
            Assert.StartsWith("Le tarif a été modifié", (await Assert.ThrowsAsync<RegleMetierException>(() => service.EnregistrerTarifAsync(poste2))).Message);
            lu = (await service.LireAnnexesAsync(numero))!.Tarifs.Single(t => t.Cle == cle);
            Assert.True(lu.ProrataSurface);
            Assert.Equal("Essai NetPrint", lu.Commentaire);
            Assert.Equal([11m, 9m, 8m], lu.Tranches.Select(t => t.PrixVente));

            // Copie : nouveau tarif (date du jour proposée), mêmes tranches
            var c = (await service.PreparerTarifAsync(numero, cle, true))!;
            Assert.False(c.Modification);
            Assert.Equal(DateOnly.FromDateTime(DateTime.Today), c.Application);
            c.Application = new DateOnly(2099, 12, 30);
            await service.EnregistrerTarifAsync(c);
            Assert.Equal(3, (await service.LireAnnexesAsync(numero))!.Tarifs.Single(t => t.Cle == copie).Tranches.Count);

            await service.SupprimerTarifAsync(numero, copie);
            Assert.Equal("Ce tarif n'existe plus.", (await Assert.ThrowsAsync<RegleMetierException>(() => service.SupprimerTarifAsync(numero, copie))).Message);
            Assert.Null(await service.PreparerTarifAsync(numero, copie, false));
        }
        finally
        {
            foreach (var k in new[] { cle, copie })
                try { await service.SupprimerTarifAsync(numero, k); } catch (RegleMetierException) { }
        }
        // Ni en-tête ni tranche restante
        await using var cnx = NetPrint.Socle.Donnees.BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        await using var cmd = cnx.CreateCommand();
        var b = NetPrint.Socle.Donnees.BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        cmd.CommandText = $"SELECT (SELECT COUNT(*) FROM {b}.MOD090E WHERE RSOC = ? AND CMOD = ? AND CDATEA >= 20991230) " +
                          $"+ (SELECT COUNT(*) FROM {b}.MOD090D WHERE RSOC = ? AND CMOD = ? AND CDATEA >= 20991230) FROM SYSIBM.SYSDUMMY1";
        foreach (var v in new[] { BaseDeTest.Societe, numero, BaseDeTest.Societe, numero }) cmd.Parameters.AddWithValue("@p", v);
        Assert.Equal(0, Convert.ToInt32(await cmd.ExecuteScalarAsync()));
    }
}
