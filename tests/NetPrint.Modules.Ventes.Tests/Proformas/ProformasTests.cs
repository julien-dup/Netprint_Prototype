using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Proformas;

// Proformas (FEN_Proforma, Fen_SaisieProforma) : règles, puis lecture sur NP11F de test (invariants : base partagée)
[Collection("Proformas d'essai")]   // la saisie crée puis supprime des proformas : pas en même temps que la lecture de la liste
public class ProformasTests(ITestOutputHelper sortie)
{
    [Fact]
    public void Client_ou_prospect_jamais_les_deux()
    {
        var ex = Assert.Throws<RegleMetierException>(() =>
            ProformasService.Controler(new CriteresProformas { CompteGeneral = 411100, CompteClient = 20, Prospect = 3 }));
        Assert.Equal("Veuillez choisir un client ou un prospect.", ex.Message);
        ProformasService.Controler(new CriteresProformas());
    }

    [Fact]
    public void Totaux_net_egal_au_HT_plus_la_TVA()
    {
        var t = TotauxProforma.Calculer(100.01m, 20m);
        Assert.Equal(20.00m, t.Tva);                    // 20,002 arrondi au centime
        Assert.Equal(120.01m, t.NetAPayer);             // HT + TVA affichés (le WinDev donnait 120,02, A10)
        Assert.Equal(20.01m, TotauxProforma.Calculer(100.025m, 20m).Tva);   // 20,005 : au plus proche, loin de zéro
        Assert.Equal(10m, TotauxProforma.Calculer(10m, 0m).NetAPayer);
    }

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    private static ProformasService Service()
    {
        var u = new Utilisateur();
        return new(new ProformasDb2(BaseDeTest.Configuration), new LignesCommandeDb2(BaseDeTest.Configuration),
            new TiersService(new TiersDb2(BaseDeTest.Configuration), u, global::NetPrint.Modules.Ventes.Tests.Commandes.DroitsSimules.Base(u)), u);
    }

    // Saisies des proformas et des produits (tarifs quantités, fiche verrouillée, indices, prix devis) écrites en transaction :
    // tables journalisées (journalisation faite le 08/11 dans NP11JRN/JRN, comme les tables de la saisie de commande ; sinon SQL7008)
    [FactDb2]
    public async Task Tables_des_proformas_et_des_tarifs_produit_journalisees()
    {
        string[] tables = ["PRO200", "PRO200D", "PRO200T", "PRO201", "MOD090E", "MOD090D", "MOD010", "MOD060", "MOD080", "AA00082"];
        await using var cnx = NetPrint.Socle.Donnees.BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT TRIM(OBJECT_NAME) FROM QSYS2.JOURNALED_OBJECTS WHERE OBJECT_LIBRARY = 'NP11F' AND OBJECT_TYPE = '*FILE' " +
                          $"AND OBJECT_NAME IN ({string.Join(", ", tables.Select(t => $"'{t}'"))})";
        var journalisees = new HashSet<string>();
        await using (var rd = await cmd.ExecuteReaderAsync())
            while (await rd.ReadAsync()) journalisees.Add(rd.GetString(0));
        Assert.Empty(tables.Except(journalisees));
    }

    [FactDb2]
    public async Task Liste_et_fiche_d_une_proforma()
    {
        var r = await Service().RechercherAsync(new CriteresProformas());
        sortie.WriteLine(string.Join("\n", r.Lignes.Take(6).Select(p => $"{p.Numero} {p.Date} {p.Tiers} {p.Nom} {p.MontantHt} commandée {p.PasseeEnCommande}")));
        Assert.NotEmpty(r.Lignes);
        Assert.Equal(r.Lignes.OrderByDescending(p => p.Numero).Select(p => p.Numero), r.Lignes.Select(p => p.Numero));

        var p = r.Lignes[0];
        var f = await Service().LireAsync(p.Numero);
        Assert.NotNull(f);
        sortie.WriteLine($"{f.Numero} {f.Tiers} {f.NomTiers} · {f.ModeReglement} · {f.Transporteur} · {string.Join(" / ", f.AdresseFacturation)} · " +
            $"{f.Lignes.Count} lignes · HT {f.Totaux.MontantHt} TVA {f.Totaux.TauxTva} % {f.Totaux.Tva} net {f.Totaux.NetAPayer}");
        Assert.Equal(p.MontantHt, f.Totaux.MontantHt);
        // 1ʳᵉ ligne de l'adresse de facturation : forme juridique et nom
        Assert.Contains(p.Nom, f.AdresseFacturation.FirstOrDefault() ?? "");
        Assert.Null(await Service().LireAsync(999_999));

        var sans = await Service().RechercherAsync(new CriteresProformas { SansPasseesEnCommande = true });
        Assert.DoesNotContain(sans.Lignes, x => x.PasseeEnCommande);
    }
}
