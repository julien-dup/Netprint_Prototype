using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Societes;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle.Session;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Proformas;

// Impression des proformas (ETAT_Proforma2, R15) : libellés, conditions de règlement, puis PDF d'une proforma de NP11F de test
[Collection("Proformas d'essai")]
public class EditionProformaTests(ITestOutputHelper sortie)
{
    [Fact]
    public void Libelles_traduits_sinon_francais()
    {
        var anglais = LibellesProforma.Pour(["Y/Reference", "Date", "", "Date", "PROFORMA", "Reference", "Quantity"]);
        Assert.Equal("Quantity", anglais.Quantite);
        Assert.Equal("Réf. CEE", anglais.RefCee);          // traduction vide : français
        Assert.Equal("TTC", anglais.Ttc);                   // traduction absente : français
    }

    [Fact]
    public void Conditions_de_reglement()
    {
        var L = LibellesProforma.Francais;
        FicheProforma Fiche(int delai, int le, int arrete = 0) => new(1, CleTiers.Client(411100, 376), "", null, "", null, CodeTiers.Vide, delai, le,
            arrete, 0, CodeTiers.Vide, "", "", "", [], "", "", 0, "", false, [], [], TotauxProforma.Calculer(0, 0));
        // Même libellé que l'ARC
        Assert.Equal("Virement 45 jours le 31", EditionProformasService.Reglement(Fiche(45, 31), "Virement", L));
        Assert.Equal("Traite 60 jours fin de mois le 10", EditionProformasService.Reglement(Fiche(60, 10, 30), "Traite", L));
        Assert.Equal("Chèque à la commande", EditionProformasService.Reglement(Fiche(0, 0), "Chèque", L));
        Assert.Equal("Règlement à la commande", EditionProformasService.Reglement(Fiche(0, 0), "Règlement à la commande", L));
        Assert.Equal("Franco", EditionProformasService.TypePort("F"));
        Assert.Equal("DAP", EditionProformasService.TypePort("DAP"));
        // Fiche et saisie à l'écran : code et libellé
        Assert.Equal("F · Franco", EditionProformasService.LibelleTypePort("F"));
        Assert.Equal("C&F · Coût & fret", EditionProformasService.LibelleTypePort("C&F"));
        Assert.Equal("DAP", EditionProformasService.LibelleTypePort("DAP"));
        Assert.Equal("", EditionProformasService.LibelleTypePort(""));
        Assert.Equal("F · Franco", EditionProformasService.LibelleTypePort("f"));   // enregistré en majuscules
    }

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    // Identité de la société fictive (l'en-tête société n'est pas l'objet du test)
    private sealed class Societe : ISocietes
    {
        public Task<string?> LireNomAsync(int societe, CancellationToken ct = default) => Task.FromResult<string?>("TEST");
        public Task<IReadOnlyList<(int Societe, string Nom)>> ListerAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<(int Societe, string Nom)>>([]);
        public Task<IdentiteSociete?> LireIdentiteAsync(int societe, string enseigne = "", string typeLogo = "", CancellationToken ct = default) =>
            Task.FromResult<IdentiteSociete?>(new(societe, "TEST PRINTOR PACKAGING", "SAS", "1 rue d'essai", "", "95000", "CERGY", "", "", "", "", "", "", "", null));
    }

    [FactDb2]
    public async Task Pdf_d_une_proforma()
    {
        var u = new Utilisateur();
        var donnees = new ProformasDb2(BaseDeTest.Configuration);
        var proformas = new ProformasService(donnees, new LignesCommandeDb2(BaseDeTest.Configuration), new TiersService(new TiersDb2(BaseDeTest.Configuration), u, global::NetPrint.Modules.Ventes.Tests.Commandes.DroitsSimules.Base(u)), u);
        var numero = (await proformas.RechercherAsync(new CriteresProformas())).Lignes[0].Numero;
        var edition = new EditionProformasService(proformas, donnees, new Societe(), u);
        var pdf = (await edition.EditerAsync(numero))!;
        Assert.Equal($"Proforma {numero}.pdf", pdf.Nom);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf.Contenu, 0, 4));
        var fichier = Path.Combine(Path.GetTempPath(), pdf.Nom);
        await File.WriteAllBytesAsync(fichier, pdf.Contenu);
        sortie.WriteLine(fichier);
        Assert.Null(await edition.EditerAsync(999_999));
    }
}
