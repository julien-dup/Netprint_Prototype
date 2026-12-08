using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle.Session;
using NSubstitute;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Commandes;

// Copie d'une commande de bout en bout sur NP11F de test : commande d'essai (client Clarins) avec une ligne normale, une
// ligne « à la demande » et un appel, copiée avec ses lignes ; les deux commandes sont supprimées à la fin
public class CopieCommandeDb2Tests(ITestOutputHelper sortie)
{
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

    private static (SaisieCommandesService Commandes, SaisieLignesService Lignes, CopieCommandeService Copie) Services()
    {
        var u = new Utilisateur();
        var commandes = new SaisieCommandesService(new SaisieCommandesDb2(BaseDeTest.Configuration), DroitsSimules.Base(u), u);
        var lignes = new SaisieLignesService(Lignes, DroitsSimules.Base(u), u, Production());
        var facturation = new FacturationAutomatiqueService(new FacturationAutomatiqueDb2(BaseDeTest.Configuration), commandes, DroitsSimules.Base(u), u,
            Substitute.For<IDossiersFabrication>());
        return (commandes, lignes, new CopieCommandeService(commandes, lignes, facturation, Lignes, u));
    }

    // Article commandable du client d'essai (même choix que les tests du passage en commande)
    private static async Task<(string Article, string Indice)> ArticleAsync()
    {
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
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

    // Stock, calendrier… : avertissements acceptés d'avance (le test ne porte pas sur eux)
    private static IEnumerable<string> Avertissements(string prefixe = "") =>
        typeof(AvertissementsLigne).GetFields().Select(f => prefixe + (string)f.GetValue(null)!);

    [FactDb2Ecriture]
    public async Task Copie_avec_les_lignes_de_bout_en_bout()
    {
        var (article, indice) = await ArticleAsync();
        var (commandes, lignes, copie) = Services();
        var contexte = await commandes.LireContexteAsync();
        var livraison = JourOuvre(DateOnly.FromDateTime(DateTime.Today.AddDays(20)));
        CleCommande? source = null, cible = null;
        try
        {
            var e = await commandes.PreparerAsync(new DebutCommande
            {
                CompteGeneral = BaseDeTest.CompteGeneral, CompteClient = BaseDeTest.CompteClient,
                Enseigne = contexte.GereEnseignes ? contexte.Enseignes[0].Code : null, ForcerQualite = true,
            });
            (e.Designation1, e.ReferenceCommandeClient, e.Interlocuteur, e.Fabricant, e.DateLivraison) = ("ESSAI COPIE SAAS", "REF COPIE", "TEST SAAS", "LEN", livraison);
            e.TexteComplementaire = "Texte de la commande copiée";
            source = await commandes.CreerAsync(e);

            async Task<int> AjouterAsync(string statut, int quantite)
            {
                var l = await lignes.NouvelleAsync(source);
                (l.Article, l.Indice, l.Statut, l.Quantite, l.DateLivraison, l.AdresseSiege) = (article, indice, statut, quantite, livraison, true);
                l = await lignes.CompleterAsync(source, l);
                if (l.PrixBrut is null or 0) (l.PrixBrut, l.PrixSaisi) = (49m, true);
                l.Texte = $"Texte {statut}";
                l.AvertissementsAcceptes = [.. Avertissements()];
                return await lignes.EnregistrerAsync(source, l);
            }
            var normale = await AjouterAsync(StatutsLigne.Normal, 2500);
            var aLaDemande = await AjouterAsync(StatutsLigne.ALaDemande, 10000);
            IAppelsLivraison appels = lignes;
            var appel = await appels.NouvelAsync(source, aLaDemande);
            (appel.Quantite, appel.DateLivraison, appel.AvertissementsAcceptes) = (4000, livraison, [.. Avertissements()]);
            await appels.EnregistrerAsync(source, appel, CanalAppel.Saisie);

            var p = await copie.PreparerAsync(source, forcerQualite: true);
            Assert.Equal((2, 1), (p.LignesCopiables, p.AppelsNonCopies));
            Assert.Equal(("ESSAI COPIE SAAS", "REF COPIE", "Texte de la commande copiée"), (p.Entete.Designation1, p.Entete.ReferenceCommandeClient, p.Entete.TexteComplementaire));
            p.Entete.Fabricant = "LEN";
            var demande = new DemandeCopie
            {
                Source = source, Entete = p.Entete, AvecLignes = true, DateLivraisonLignes = livraison.AddDays(7).DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
                    ? JourOuvre(livraison.AddDays(7)) : livraison.AddDays(7),
                AvertissementsAcceptes = [.. Avertissements($"{normale}:").Concat(Avertissements($"{aLaDemande}:"))],
            };
            ResultatCopie r;
            try { r = await copie.CopierAsync(demande); }
            catch (SaisieInvalideException ex) { sortie.WriteLine(string.Join("\n", ex.Erreurs.Select(x => $"{x.Zone} : {x.Message}"))); throw; }
            cible = r.Commande;
            sortie.WriteLine($"Commande {source.Libelle} copiée en {cible.Libelle} ({r.LignesCopiees} lignes) ; remarques : {string.Join(" / ", r.Remarques)}");
            Assert.Equal(2, r.LignesCopiees);
            Assert.NotEqual(source, cible);

            var copieeNormale = (await lignes.LireAsync(cible, 1))!;
            Assert.Equal((article, 2500, StatutsLigne.Normal, demande.DateLivraisonLignes, "Texte 1"),
                (copieeNormale.Article, copieeNormale.Quantite!.Value, copieeNormale.Statut, copieeNormale.DateLivraison, copieeNormale.Texte));
            Assert.Equal(0, copieeNormale.QuantiteLivree);
            var copieeDemande = (await lignes.LireAsync(cible, 2))!;
            // Ligne « à la demande » : quantité de son contrat (10 000), pas son reste à appeler (6 000)
            Assert.Equal((StatutsLigne.ALaDemande, 10000, 10000), (copieeDemande.Statut, copieeDemande.Quantite!.Value, copieeDemande.QuantiteOrigine));
            Assert.Null(await lignes.LireAsync(cible, 3));                // l'appel n'est pas copié
            var en = (await commandes.LireAsync(cible))!;
            Assert.Equal(("ESSAI COPIE SAAS", "Texte de la commande copiée"), (en.Designation1, en.TexteComplementaire));
        }
        finally
        {
            IActionsCommande actions = lignes;
            foreach (var c in new[] { cible, source })
                if (c is not null) await actions.SupprimerAsync(c);
        }
    }
}
