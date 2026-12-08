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
        // Comme le WinDev : codes stat., qualité et SIREN valent aussi pour les prospects ; compte général et type de commande non
        TiersService.Controler(new CriteresTiers { Texte = "x", Qualite = "3", CodeStat1 = "A", Siren = "1", Types = TypesTiers.Prospects });
        var prospects = Assert.Throws<RegleMetierException>(() =>
            TiersService.Controler(new CriteresTiers { Texte = "x", TypeCommande = "1", Types = TypesTiers.Prospects }));
        Assert.Equal("Le compte général et le type de commande ne s'appliquent qu'aux clients.", prospects.Message);
    }

    [Fact]
    public void Affichage_d_un_chapitre_du_cahier_des_charges()
    {
        Assert.Equal(new AffichageChapitre(true, false), AffichageChapitre.Lire("O", "N"));
        Assert.Equal(new AffichageChapitre(false, false), AffichageChapitre.Lire("N", "O"));
        Assert.Equal(new AffichageChapitre(true, true), AffichageChapitre.Lire("", "O"));
        Assert.Equal(new AffichageChapitre(false, true), AffichageChapitre.Lire("", ""));
    }

    [FactDb2]
    public async Task Cahier_des_charges()
    {
        // Client 411100 194 (Fapagau) : chapitres avec texte sur NP11F de test (base partagée : invariants seulement)
        var d = await Service().LireDetailClientAsync(411100, 194);
        Assert.NotNull(d);
        foreach (var c in d.CahierCharges)
            sortie.WriteLine($"{c.Code} {c.Libelle} · {c.Texte.Count} lignes · devis {c.Devis} dossier {c.Dossier} BL {c.Bl} facture {c.Facture} édition {c.EditionDossier}");
        Assert.Equal(d.CahierCharges.Select(c => c.Code).Distinct().Count(), d.CahierCharges.Count);
        Assert.All(d.CahierCharges, c => Assert.DoesNotContain("", c.Texte.TakeLast(1)));
        Assert.Equal(d.CahierCharges.OrderBy(c => c.Code, StringComparer.Ordinal).Select(c => c.Code), d.CahierCharges.Select(c => c.Code));
    }

    [Fact]
    public void Date_de_passage_en_client() =>
        Assert.Equal(new DateOnly(2005, 3, 15), TiersDb2.DateJJMMAAAA(15032005));

    [FactDb2]
    public async Task Fiche_contacts_et_modifications_d_un_prospect()
    {
        // Prospect 1 « ESSAI PROSPECT », devenu le client 411100 520, supprimé
        var f = await Service().LireProspectAsync(1);
        Assert.NotNull(f);
        sortie.WriteLine($"{f.Numero} {f.Nom} {f.Ville} · représentant {f.Representant} · client {f.Client} le {f.PassageClient} · supprimé {f.Supprime}");
        Assert.Equal("ESSAI PROSPECT", f.Nom);
        Assert.Equal("411100 520", f.Client?.Code);
        Assert.Equal(new DateOnly(2005, 3, 15), f.PassageClient);
        Assert.True(f.Supprime);
        Assert.Null(await Service().LireProspectAsync(99_999));

        // Prospect 73 : contacts PRT051F par RPROSP ; pas d'adresses ni de textes
        var d = await Service().LireDetailProspectAsync(73);
        Assert.NotNull(d);
        sortie.WriteLine($"{d.Contacts.Count} contacts, {d.Modifications.Count} modifications");
        Assert.NotEmpty(d.Contacts);
        Assert.Empty(d.Adresses);
        Assert.Empty(d.TexteFacture);
    }

    [FactDb2]
    public async Task Prospects_cherches_par_code_statistique()
    {
        var r = await Service().RechercherAsync(new CriteresTiers { CodeStat1 = "001", Types = TypesTiers.Tous, Etat = EtatTiers.Tous });
        sortie.WriteLine($"{r.Lignes.Count} tiers dont {r.Lignes.Count(t => t.Prospect)} prospects");
        Assert.Contains(r.Lignes, t => !t.Prospect && t.CompteGeneral == 411100 && t.Numero == 20);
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

    [Fact]
    public void Perimetre_representant()
    {
        Assert.True(PerimetreRepresentant.Accessible(4, impose: null));
        Assert.True(PerimetreRepresentant.Accessible(4, impose: 4));
        Assert.False(PerimetreRepresentant.Accessible(4, impose: 122));
        Assert.False(PerimetreRepresentant.Accessible(0, impose: 0));
    }

    [Fact]
    public void Libelles_du_detail()
    {
        Assert.Equal("Création à partir du prospect 00918", ModificationClient.LibelleType("C", 0, 918));
        Assert.Equal("Changement de représentant (ancien 12)", ModificationClient.LibelleType("R", 12, 0));
        Assert.Equal("Modification", ModificationClient.LibelleType(" ", 0, 0));
        Assert.Equal("Mercredi", JoursLivraison.Jour("3"));
        Assert.Equal("", JoursLivraison.Jour(""));
        Assert.Equal("Départ usine", JoursLivraison.LibelleMode("2"));
        Assert.Equal(["a", "", "b"], TiersDb2.TexteSansFin(["a", "", "b", "", ""]));
    }

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    // Représentant imposé lu par le vrai service des droits sur B000F de NP11F (comme l'ancienne lecture de TiersDb2)
    private static TiersService Service()
    {
        var u = new Utilisateur();
        return new(new TiersDb2(BaseDeTest.Configuration), u, global::NetPrint.Modules.Ventes.Tests.Commandes.DroitsSimules.Base(u));
    }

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

    [FactDb2(Skip = "DONNÉES DB2 (03/12) : jeu d'essai de la base de test changé, test à revoir. Échec : Assert.NotEmpty() Failure: Collection was empty")]
    public async Task Detail_du_client_Dior()
    {
        var d = await Service().LireDetailClientAsync(411100, 20);
        Assert.NotNull(d);
        sortie.WriteLine($"{d.Contacts.Count} contacts, {d.Adresses.Count} adresses, {d.JoursLivraison.Count} jours, " +
            $"texte BL {d.TexteBl.Count} lignes, facture {d.TexteFacture.Count} lignes, {d.Modifications.Count} modifications");
        sortie.WriteLine(string.Join("\n", d.Contacts.Take(6).Select(c => $"{c.Ligne} {c.Civilite} {c.Nom} {c.Fonction} {string.Join(",", c.Roles.Select(r => r.Document + (r.Defaut ? "*" : "")))}")));
        sortie.WriteLine(string.Join("\n", d.Adresses.Take(3).Select(a => $"{a.Numero} {a.Nom} {a.Ville} {a.Transporteur} livr {a.Livraison}/{a.LivraisonParDefaut}")));
        sortie.WriteLine(string.Join("\n", d.JoursLivraison.Select(j => $"{j.Adresse} {j.NomAdresse} {j.Mode} {string.Join("", j.Jours.Select(x => x ? "O" : "."))}")));
        sortie.WriteLine(string.Join("\n", d.Modifications.Take(5).Select(m => $"{m.Date} {m.Libelle} {m.Profil}")));

        // Invariants (la base de test est partagée : les nombres exacts peuvent changer)
        Assert.False(d.Tronque);
        Assert.NotEmpty(d.Contacts);
        Assert.Equal(d.Contacts.OrderBy(c => c.Ligne).Select(c => c.Ligne), d.Contacts.Select(c => c.Ligne));
        Assert.Contains(d.Contacts, c => c.Roles.Any(r => r.Defaut));
        Assert.NotEmpty(d.Adresses);
        Assert.Single(d.Adresses, a => a.LivraisonParDefaut);
        Assert.DoesNotContain(d.Adresses, a => a.FacturationParDefaut && !a.Facturation);
        Assert.Contains(d.JoursLivraison, j => j.Adresse == 0 && j.Mode == "Date de livraison" && j.Jours.SequenceEqual([false, true, false, true, false, false]));
        Assert.NotEmpty(d.TexteFacture);
        Assert.NotEmpty(d.Modifications);
        Assert.Null(await Service().LireDetailClientAsync(999_999, 1));
    }
}
