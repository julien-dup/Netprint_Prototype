using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle.Session;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Commandes;

// Articles avec nomenclature de bout en bout sur NP11F de test, société 29 (client d'essai 411029 1, qui a des articles
// composés) : ligne « à la demande » d'un article composé → lignes des composants ; appel → appels des composants ;
// suppressions en cascade. La commande d'essai est supprimée à la fin.
public class NomenclatureDb2Tests(ITestOutputHelper sortie)
{
    private const int Societe = 29, CompteGeneral = 411029, CompteClient = 1;

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() => Task.FromResult(new UtilisateurConnecte("NP11", Societe, "TEST", CompteGeneral));
    }

    private static readonly ConsultationCommandesDb2 Consultation = new(BaseDeTest.Configuration);
    private static readonly LignesCommandeDb2 Lignes = new(BaseDeTest.Configuration);

    private static (SaisieCommandesService Commandes, SaisieLignesService Lignes) Services()
    {
        var u = new Utilisateur();
        var production = new NetPrint.Modules.Production.Services.InitialisationProductionService(
            new NetPrint.Modules.Production.Donnees.DemandesOfDb2(BaseDeTest.Configuration),
            new NetPrint.Modules.Production.Donnees.ReferencesProductionDb2(BaseDeTest.Configuration), u,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<NetPrint.Modules.Production.Services.InitialisationProductionService>.Instance);
        return (new SaisieCommandesService(new SaisieCommandesDb2(BaseDeTest.Configuration), DroitsSimules.Base(u), u),
            new SaisieLignesService(Lignes, DroitsSimules.Base(u), u, production));
    }

    // Article composé du client d'essai dont tous les composants existent
    private static async Task<(string Article, string Indice)> ArticleComposeAsync(bool sansIndice = false)
    {
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = """
            SELECT a.AARTIC, a.AINDIC FROM NP11F.SPF010 a
            WHERE a.RSOC = ? AND a.AGEN = ? AND a.ACLI = ? AND a.ATYPEA = '2' AND a.ATYFAC = '1' AND a.AREMPL NOT IN ('C', 'O')
              AND (? = 0 OR a.AINDIC = ' ')
              AND EXISTS (SELECT 1 FROM NP11F.AA00083 u WHERE u.RSOC = a.RSOC AND u.RTABLE = 'UV' AND u.RARG = a.AUNITE)
              AND EXISTS (SELECT 1 FROM NP11F.SPFNOM n WHERE n.RSOC = a.RSOC AND n.AARTIC = a.AARTIC AND n.AINDIC = a.AINDIC AND n.ANQTE > 0)
              AND NOT EXISTS (SELECT 1 FROM NP11F.SPFNOM n WHERE n.RSOC = a.RSOC AND n.AARTIC = a.AARTIC AND n.AINDIC = a.AINDIC
                  AND NOT EXISTS (SELECT 1 FROM NP11F.SPF010 k WHERE k.RSOC = n.RSOC AND k.AARTIC = n.ANCOMPA AND k.AINDIC = n.ANCOMPI))
            ORDER BY a.AARTIC DESC FETCH FIRST 1 ROW ONLY
            """;
        foreach (var v in new object[] { Societe, CompteGeneral, CompteClient, sansIndice ? 1 : 0 }) cmd.Parameters.AddWithValue("p", v);
        await using var rd = await cmd.ExecuteReaderAsync();
        Assert.True(await rd.ReadAsync());
        return (rd.GetString(0).Trim(), rd.GetString(1).Trim());
    }

    private static DateOnly JourOuvre(DateOnly d) =>
        d.DayOfWeek switch { DayOfWeek.Saturday => d.AddDays(2), DayOfWeek.Sunday => d.AddDays(1), _ => d };

    private static HashSet<string> Avertissements() => [.. typeof(AvertissementsLigne).GetFields().Select(f => (string)f.GetValue(null)!)];

    // Import Excel en mode 2 d'un article composé : ligne « à la demande », ses composants, puis les appels du composé et ceux
    // de ses composants, liés par DNLCOM
    [FactDb2Ecriture]
    public async Task Import_d_un_article_compose_avec_ses_composants()
    {
        var (article, _) = await ArticleComposeAsync(sansIndice: true);
        var nomenclature = await Lignes.NomenclatureAsync(Societe, article, "", default);
        var (commandes, lignes) = Services();
        var contexte = await commandes.LireContexteAsync();
        var livraison = JourOuvre(DateOnly.FromDateTime(DateTime.Today.AddDays(20)));
        CleCommande? cle = null;
        try
        {
            var e = await commandes.PreparerAsync(new DebutCommande
            {
                CompteGeneral = CompteGeneral, CompteClient = CompteClient, ForcerQualite = true,
                Enseigne = contexte.GereEnseignes ? contexte.Enseignes[0].Code : null,
            });
            (e.Designation1, e.Interlocuteur, e.Fabricant, e.DateLivraison) = ("ESSAI IMPORT NOMENCLATURE SAAS", "TEST SAAS", "LEN", livraison);
            cle = await commandes.CreerAsync(e);

            var import = new NetPrint.Modules.Ventes.Services.Import.ImportCommandeService(lignes, Lignes,
                new ModelesImportDb2(BaseDeTest.Configuration), new Utilisateur());
            var modele = new ModeleImport
            {
                Nom = "Essai nomenclature", Generation = GenerationLignes.ALaDemandeEtAppels, LigneTitres = 1, PremiereLigne = 2,
                Colonnes = new ColonnesImport { Article = 1, Quantite = 2, DateLivraison = 3, Prix = 4, NumeroAppel = 5 },
            };
            var jour = livraison.ToDateTime(TimeOnly.MinValue);
            var fichier = SaisieLignesDb2Tests.Classeur(["Article", "Qté", "Date", "Prix", "Appel"],
                [article, 1000, jour, 12.5, "APP-1"], [article, 500, jour, 12.5, "APP-2"]);
            var options = new OptionsImport { Modele = modele, Adresse = AdresseImport.Aucune };
            var apercu = await import.AnalyserAsync(cle, fichier, options);
            foreach (var a in apercu.Anomalies) sortie.WriteLine($"{(a.Bloquante ? "BLOQUANT" : "avert.")} l.{a.Ligne} {a.Message}");
            Assert.False(apercu.Bloque);
            var parBloc = 1 + nomenclature.Count;
            Assert.Equal(3 * parBloc, apercu.Lignes.Count);
            var r = await import.ImporterAsync(cle, fichier, options with { AvertissementsAcceptes = [.. apercu.Anomalies.Where(x => !x.Bloquante)] });
            Assert.Equal((3 * parBloc, 1), (r.Lignes, r.PremiereLigne));

            // Ligne 1 : le composé « à la demande » (1 500, soldée par ses appels) ; puis ses composants
            foreach (var (i, (art, ind, qte, aFacturer)) in nomenclature.Index())
            {
                var k = (await lignes.LireAsync(cle, 2 + i))!;
                Assert.Equal((art, ind, 1, StatutsLigne.ALaDemande, 1500 * qte, !aFacturer), (k.Article, k.Indice, k.LigneComposee, k.Statut, k.QuantiteOrigine, k.Gratuite));
                // Appels des composants : sous l'appel du composé, sur la ligne du composant
                foreach (var (bloc, quantite) in new[] { (1, 1000), (2, 500) })
                {
                    var appel = (await lignes.LireAsync(cle, 1 + bloc * parBloc + 1 + i))!;
                    Assert.Equal((art, 2 + i, 1 + bloc * parBloc, quantite * qte), (appel.Article, appel.LigneOrigine, appel.LigneComposee, appel.Quantite!.Value));
                }
            }
        }
        finally
        {
            IActionsCommande actions = lignes;
            if (cle is not null) await actions.SupprimerAsync(cle);
        }
    }

    [FactDb2Ecriture]
    public async Task Composants_crees_appeles_et_supprimes_avec_l_article_compose()
    {
        var (article, indice) = await ArticleComposeAsync();
        var nomenclature = await Lignes.NomenclatureAsync(Societe, article, indice, default);
        sortie.WriteLine($"Article composé {article} : {string.Join(", ", nomenclature.Select(n => $"{n.Article} × {n.Quantite}{(n.AFacturer ? " (à facturer)" : "")}"))}");
        var (commandes, lignes) = Services();
        var contexte = await commandes.LireContexteAsync();
        var livraison = JourOuvre(DateOnly.FromDateTime(DateTime.Today.AddDays(20)));
        CleCommande? cle = null;
        try
        {
            var e = await commandes.PreparerAsync(new DebutCommande
            {
                CompteGeneral = CompteGeneral, CompteClient = CompteClient, ForcerQualite = true,
                Enseigne = contexte.GereEnseignes ? contexte.Enseignes[0].Code : null,
            });
            (e.Designation1, e.Interlocuteur, e.Fabricant, e.DateLivraison) = ("ESSAI NOMENCLATURE SAAS", "TEST SAAS", "LEN", livraison);
            try { cle = await commandes.CreerAsync(e); }
            catch (SaisieInvalideException ex) { sortie.WriteLine(string.Join("\n", ex.Erreurs.Select(x => $"{x.Zone} : {x.Message}"))); throw; }

            // Ligne « à la demande » de l'article composé
            var l = await lignes.NouvelleAsync(cle);
            (l.Article, l.Indice, l.Statut, l.Quantite, l.DateLivraison, l.AdresseSiege) = (article, indice, StatutsLigne.ALaDemande, 1000, livraison, true);
            l = await lignes.CompleterAsync(cle, l);
            if (l.PrixBrut is null or 0) (l.PrixBrut, l.PrixSaisi) = (12m, true);
            l.AvertissementsAcceptes = Avertissements();
            int compose;
            try { compose = await lignes.EnregistrerAsync(cle, l); }
            catch (SaisieInvalideException ex) { sortie.WriteLine(string.Join("\n", ex.Erreurs.Select(x => $"{x.Zone} : {x.Message}"))); throw; }

            var numeros = await Lignes.LignesComposantsAsync(Societe, cle, compose, default);
            Assert.Equal(nomenclature.Count, numeros.Count);
            foreach (var (n, (art, ind, qte, aFacturer)) in numeros.Zip(nomenclature))
            {
                var k = (await lignes.LireAsync(cle, n))!;
                Assert.Equal((art, ind, compose, StatutsLigne.ALaDemande, 1000 * qte), (k.Article, k.Indice, k.LigneComposee, k.Statut, k.Quantite!.Value));
                Assert.Equal((1000 * qte, !aFacturer, aFacturer, 0m), (k.QuantiteOrigine, k.Gratuite, k.PrixADefinir, k.PrixNet));
            }

            // Quantité du composé portée à 1500 : ses composants suivent (contrat et reste)
            var lu = (await lignes.LireAsync(cle, compose))!;
            (lu.Quantite, lu.AvertissementsAcceptes) = (1500, Avertissements());
            await lignes.EnregistrerAsync(cle, lu);
            foreach (var (n, (_, _, qte, _)) in numeros.Zip(nomenclature))
            {
                var k = (await lignes.LireAsync(cle, n))!;
                Assert.Equal((1500 * qte, 1500 * qte), (k.Quantite!.Value, k.QuantiteOrigine));
            }

            // Appel de 300 sur le composé : appel de chaque composant sur sa ligne « à la demande »
            IAppelsLivraison appels = lignes;
            var appel = await appels.NouvelAsync(cle, compose);
            (appel.Quantite, appel.DateLivraison, appel.NumeroAppel, appel.AvertissementsAcceptes) = (300, livraison, "APP ESSAI", Avertissements());
            var numeroAppel = await appels.EnregistrerAsync(cle, appel, CanalAppel.Saisie);
            var appelsComposants = await Lignes.LignesComposantsAsync(Societe, cle, numeroAppel, default);
            Assert.Equal(nomenclature.Count, appelsComposants.Count);
            foreach (var (n, origine) in appelsComposants.Zip(numeros))
            {
                var k = (await lignes.LireAsync(cle, n))!;
                var o = (await lignes.LireAsync(cle, origine))!;
                Assert.True(k.EstAppel);
                Assert.Equal((origine, numeroAppel, "APP ESSAI"), (k.LigneOrigine, k.LigneComposee, k.NumeroAppel));
                Assert.Equal(o.QuantiteOrigine - k.Quantite, o.Quantite);   // reste à appeler du composant diminué
            }

            // Appel du composé ramené à 200 : appels des composants ramenés, leurs origines retrouvent la différence
            var appelLu = (await lignes.LireAsync(cle, numeroAppel))!;
            (appelLu.Quantite, appelLu.AvertissementsAcceptes) = (200, Avertissements());
            await lignes.EnregistrerAsync(cle, appelLu);
            foreach (var ((n, origine), (_, _, qte, _)) in appelsComposants.Zip(numeros).Zip(nomenclature))
            {
                Assert.Equal(200 * qte, (await lignes.LireAsync(cle, n))!.Quantite);
                var o = (await lignes.LireAsync(cle, origine))!;
                Assert.Equal(o.QuantiteOrigine - 200 * qte, o.Quantite);
            }

            // Suppression de l'appel du composé : ses composants partent avec lui, leurs origines retrouvent leur reste
            await lignes.SupprimerAsync(cle, numeroAppel);
            foreach (var n in appelsComposants) Assert.Null(await lignes.LireAsync(cle, n));
            foreach (var origine in numeros)
            {
                var o = (await lignes.LireAsync(cle, origine))!;
                Assert.Equal(o.QuantiteOrigine, o.Quantite);
            }

            // Suppression du composé : ses composants aussi
            await lignes.SupprimerAsync(cle, compose);
            foreach (var n in numeros) Assert.Null(await lignes.LireAsync(cle, n));
        }
        finally
        {
            IActionsCommande actions = lignes;
            if (cle is not null) await actions.SupprimerAsync(cle);
        }
    }
}
