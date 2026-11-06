using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Noyau;

// Tiers unique (ConsultationClients) : contrôles de la recherche, lecture sur NP11F de test
public class TiersTests(ITestOutputHelper sortie)
{
    [Fact]
    public void Au_moins_un_critere()
    {
        var ex = Assert.Throws<RegleMetierException>(() =>
            TiersService.Controler(new CriteresTiers { CompteGeneral = 411100, Types = TypesTiers.Tous, Etat = EtatTiers.Clotures }));
        Assert.Equal("Vous devez renseigner au moins un critère.", ex.Message);
        TiersService.Controler(new CriteresTiers { Texte = "dior" });
        TiersService.Controler(new CriteresTiers { CodePostal = "45" });
        var prospects = Assert.Throws<RegleMetierException>(() =>
            TiersService.Controler(new CriteresTiers { Texte = "x", Qualite = "3", Types = TypesTiers.Prospects }));
        Assert.StartsWith("Le compte général, les codes statistiques", prospects.Message);
    }

    [Fact]
    public void Jokers_saisis_echappes() => Assert.Equal(@"100\%\_A", TiersDb2.Echapper("100%_A"));

    [Fact]
    public void Libelles_des_codes()
    {
        Assert.Equal("Blocage des livraisons", LibellesTiers.Qualite("5"));
        Assert.Equal("Commande ferme", LibellesTiers.TypeCommande("1"));
        Assert.Equal("Par dossier, triée par article", LibellesTiers.FacturationAuto("7"));
        Assert.Equal("Hebdomadaire", LibellesTiers.Frequence("H"));
    }

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    private static TiersService Service() => new(new TiersDb2(BaseDeTest.Configuration), new Utilisateur());

    [FactDb2]
    public async Task Recherche_par_mots_clients_et_prospects()
    {
        var r = await Service().RechercherAsync(new CriteresTiers { Texte = "parfums dior", Types = TypesTiers.Tous, Etat = EtatTiers.Tous });
        sortie.WriteLine(string.Join("\n", r.Lignes.Take(10).Select(t => $"{(t.Prospect ? "P" : "C")} {t.CompteGeneral} {t.Numero} {t.Nom} {t.Ville} {t.NomRepresentant}")));
        Assert.Contains(r.Lignes, t => !t.Prospect && t.CompteGeneral == 411100 && t.Numero == 20);
        Assert.All(r.Lignes, t => Assert.Contains("DIOR", t.Nom + t.MotDirecteur + t.Ville, StringComparison.OrdinalIgnoreCase));
    }

    [FactDb2]
    public async Task Fiche_du_client_Dior()
    {
        var f = await Service().LireClientAsync(411100, 20);
        Assert.NotNull(f);
        sortie.WriteLine($"{f.Nom} · {f.Rue1} {f.CodePostal} {f.Ville} · pays {f.Pays} · règlement {f.ModeReglement} {f.DelaiReglement} j · " +
            $"représentant {f.Representant} · stat {f.Stat1} / {f.Stat2} / {f.Stat3} · qualité « {LibellesTiers.Qualite(f.Qualite)} » · " +
            $"dernière commande {f.DerniereCommande} {f.DernierDossier} · clôturé {f.Cloture}");
        Assert.Equal("PARFUMS CHRISTIAN DIOR", f.Nom);
        Assert.False(f.Cloture);
        Assert.Null(await Service().LireClientAsync(999_999, 1));
    }
}
