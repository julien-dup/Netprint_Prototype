using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;
using NetPrint.Modules.Ventes.Tests.Commandes;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Proformas;

// Passage en commande d'une proforma (R13) par la saisie de commande : règles, puis de bout en bout sur NP11F de test (proforma et
// commande d'essai supprimées à la fin)
[Collection("Proformas d'essai")]
public class PassageEnCommandeTests(ITestOutputHelper sortie)
{
    [Fact]
    public void En_tete_complete_par_la_proforma()
    {
        var e = new EnteteSaisie { ModeReglement = "40", Echeance = 30, Le = 0, CodeVente = "1" };
        var p = new ProformasDb2.ProformaACommander(CleTiers.Client(411100, 376), "REF 12", new DateOnly(2026, 11, 2), "56", 45, 10, "2", [], false, []);
        PassageEnCommandeProformaService.Completer(e, p, 115, new DateOnly(2026, 12, 1));
        Assert.Equal("Proforma N° 115", e.Designation1);
        Assert.Equal(new DateOnly(2026, 12, 1), e.DateLivraison);
        Assert.Equal(("REF 12", "56", 45, 10, "2"), (e.ReferenceCommandeClient, e.ModeReglement, e.Echeance, e.Le, e.CodeVente));
        // Échéance hors de la table des échéances de la commande : celle du client est gardée
        var autre = new EnteteSaisie { ModeReglement = "40", Echeance = 30, Le = 0 };
        PassageEnCommandeProformaService.Completer(autre, p with { DelaiReglement = 31 }, 115, new DateOnly(2026, 12, 1));
        Assert.Equal(("40", 30, 0), (autre.ModeReglement, autre.Echeance, autre.Le));
    }

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    private static readonly ConsultationCommandesDb2 Consultation = new(BaseDeTest.Configuration);
    private static readonly LignesCommandeDb2 Lignes = new(BaseDeTest.Configuration);

    private static NetPrint.Modules.Production.Services.InitialisationProductionService Production() => new(
        new NetPrint.Modules.Production.Donnees.DemandesOfDb2(BaseDeTest.Configuration),
        new NetPrint.Modules.Production.Donnees.ReferencesProductionDb2(BaseDeTest.Configuration), new Utilisateur(),
        Microsoft.Extensions.Logging.Abstractions.NullLogger<NetPrint.Modules.Production.Services.InitialisationProductionService>.Instance);

    private static (ProformasService Proformas, PassageEnCommandeProformaService Passage, SaisieLignesService Lignes) Services()
    {
        var u = new Utilisateur();
        var tiers = new TiersService(new TiersDb2(BaseDeTest.Configuration), u);
        var donnees = new ProformasDb2(BaseDeTest.Configuration);
        var lignes = new SaisieLignesService(Lignes, DroitsSimules.Base(u), u, Production());
        var commandes = new SaisieCommandesService(new SaisieCommandesDb2(BaseDeTest.Configuration), DroitsSimules.Base(u), u);
        return (new ProformasService(donnees, Lignes, tiers, u), new PassageEnCommandeProformaService(donnees, tiers, u, commandes, lignes), lignes);
    }

    // Article commandable du client d'essai (même choix que les tests des lignes de commande)
    private static async Task<(string Article, string Indice)> ArticleAsync(OdbcConnection cnx)
    {
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = """
            SELECT a.AARTIC, a.AINDIC FROM NP11F.SPF010 a
            WHERE a.RSOC = ? AND a.ATYPEA = '2' AND a.ATYFAC = '1' AND a.AGEN = ? AND a.ACLI = ? AND a.AREMPL NOT IN ('C', 'O')
              AND a.AOPT4 <> 'O' AND a.AUNITE <> ' ' AND a.AARTIC NOT LIKE '999%' AND a.AARTIC NOT IN ('111484', '111485')
              AND NOT EXISTS (SELECT 1 FROM NP11F.SPFNOM n WHERE n.RSOC = a.RSOC AND n.AARTIC = a.AARTIC AND n.AINDIC = a.AINDIC)
              AND EXISTS (SELECT 1 FROM NP11F.AA00083 u WHERE u.RSOC = a.RSOC AND u.RTABLE = 'UV' AND u.RARG = a.AUNITE)
            FETCH FIRST 1 ROW ONLY
            """;
        cmd.Parameters.AddWithValue("a", BaseDeTest.Societe);
        cmd.Parameters.AddWithValue("b", BaseDeTest.CompteGeneral);
        cmd.Parameters.AddWithValue("c", BaseDeTest.CompteClient);
        await using var rd = await cmd.ExecuteReaderAsync();
        Assert.True(await rd.ReadAsync());
        return (rd.GetString(0).Trim(), rd.GetString(1).Trim());
    }

    private static DateOnly JourOuvre(DateOnly d) =>
        d.DayOfWeek switch { DayOfWeek.Saturday => d.AddDays(2), DayOfWeek.Sunday => d.AddDays(1), _ => d };

    [FactDb2Ecriture]
    public async Task Passage_en_commande_de_bout_en_bout()
    {
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        var (article, indice) = await ArticleAsync(cnx);
        var (proformas, passage, lignes) = Services();
        int? numero = null, prospect = null;
        CleCommande? cle = null;
        try
        {
            var s = (await proformas.PreparerCreationAsync(CleTiers.Client(BaseDeTest.CompteGeneral, BaseDeTest.CompteClient)))!;
            var l = await proformas.CompleterLigneAsync(s, new LigneSaisieProforma { Article = article, Indice = indice, Quantite = 2500 });
            if (l.PrixUnitaire is null or 0) l.PrixUnitaire = 49m;
            l.Texte = "Texte de la proforma";
            s.Lignes.Add(l);
            s.ReferenceCommande = "PF ESSAI";
            numero = await proformas.EnregistrerAsync(s);

            var preparation = await passage.PreparerAsync(numero.Value);
            Assert.Equal(CleTiers.Client(BaseDeTest.CompteGeneral, BaseDeTest.CompteClient), preparation.Client);
            var demande = new DemandeCommandeProforma
            {
                Numero = numero.Value, Enseigne = preparation.GereEnseignes ? preparation.Enseignes[0].Code : "", Interlocuteur = "TEST SAAS", Fabricant = "LEN",
                DateLivraison = JourOuvre(DateOnly.FromDateTime(DateTime.Today.AddDays(20))),
                // Stock, calendrier… : avertissements acceptés d'avance (le test ne porte pas sur eux)
                AvertissementsAcceptes = [.. typeof(AvertissementsLigne).GetFields().Select(f => $"1:{(string)f.GetValue(null)!}")],
            };
            try { cle = await passage.PasserEnCommandeAsync(demande); }
            catch (SaisieInvalideException ex) { sortie.WriteLine(string.Join("\n", ex.Erreurs.Select(e => $"{e.Zone} : {e.Message}"))); throw; }
            sortie.WriteLine($"Proforma {numero} → commande {cle.Libelle}");

            var ligne = (await lignes.LireAsync(cle, 1))!;
            Assert.Equal((article, l.Quantite, l.PrixUnitaire, l.Designation), (ligne.Article, ligne.Quantite, ligne.PrixBrut, ligne.Designation));
            Assert.Contains("Texte de la proforma", ligne.Texte);
            Assert.True((await proformas.LireAsync(numero.Value))!.PasseeEnCommande);
            Assert.EndsWith("est déjà passée en commande.",
                (await Assert.ThrowsAsync<RegleMetierException>(() => passage.PasserEnCommandeAsync(demande))).Message);

            // Proforma d'un prospect non passé en client : client de destination obligatoire
            var copie = (await proformas.PreparerCopieAsync(numero.Value, CleTiers.DuProspect(2)))!;
            if (copie.ModeReglement == "") copie.ModeReglement = "56";
            if (copie.Adresse.Rue1 == "") copie.Adresse.Rue1 = "rue d'essai";
            if (copie.Adresse.Ville == "") copie.Adresse.Ville = "PARIS";
            prospect = await proformas.EnregistrerAsync(copie);
            Assert.Null((await passage.PreparerAsync(prospect.Value)).Client);
            Assert.Equal("Le client de la commande doit être renseigné.", (await Assert.ThrowsAsync<RegleMetierException>(() =>
                passage.PasserEnCommandeAsync(new DemandeCommandeProforma { Numero = prospect.Value, DateLivraison = demande.DateLivraison }))).Message);
            // Une erreur de l'en-tête (délai passé) laisse la proforma non commandée
            await Assert.ThrowsAnyAsync<Exception>(() => passage.PasserEnCommandeAsync(new DemandeCommandeProforma
            {
                Numero = prospect.Value, CompteGeneral = BaseDeTest.CompteGeneral, CompteClient = BaseDeTest.CompteClient,
                Enseigne = demande.Enseigne, Interlocuteur = "TEST SAAS", Fabricant = "LEN", DateLivraison = DateOnly.FromDateTime(DateTime.Today.AddDays(-10)),
            }));
            Assert.False((await proformas.LireAsync(prospect.Value))!.PasseeEnCommande);
        }
        finally
        {
            IActionsCommande actions = lignes;
            if (cle is not null) await actions.SupprimerAsync(cle);
            var donnees = new ProformasDb2(BaseDeTest.Configuration);
            foreach (var n in new[] { numero, prospect })
                if (n is { } x)
                {
                    await donnees.MarquerCommandeeAsync(BaseDeTest.Societe, x, false, default);
                    await proformas.SupprimerAsync(x);
                }
        }
    }
}
