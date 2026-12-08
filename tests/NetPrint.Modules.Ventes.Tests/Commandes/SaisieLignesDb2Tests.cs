using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;
using NetPrint.Socle.Session;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Commandes;

// Intégration DB2 de la saisie des lignes : création réelle d'une commande et de ses lignes (sur demande), nettoyage
public class SaisieLignesDb2Tests(ITestOutputHelper sortie)
{
    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    private static readonly ConsultationCommandesDb2 Consultation = new(BaseDeTest.Configuration);
    private static readonly LignesCommandeDb2 Lignes = new(BaseDeTest.Configuration);

    // Lecture seule : sans « commandes.solder » (même avec le droit de créer), ni solde ni réactivation ; le refus tombe avant
    // toute écriture et garde le message d'origine
    [FactDb2]
    public async Task Solder_une_commande_exige_le_droit_solder()
    {
        var u = await new Utilisateur().LireAsync();
        var commandes = await Consultation.RechercherAsync(u.Societe,
            new CriteresCommandes { CompteGeneral = BaseDeTest.CompteGeneral, CompteClient = BaseDeTest.CompteClient }, default);
        CleCommande? cle = null;
        foreach (var c in commandes.Select(l => new CleCommande(l.Rdoss, l.Ccdcle)).Distinct().Take(20))
            if (await Lignes.ContexteAsync(u.Societe, c, null, default) is { NonModifiable: false }) { cle = c; break; }
        Assert.NotNull(cle);

        IActionsCommande actions = new SaisieLignesService(Lignes, new DroitsRefuses(DroitsCommandesCatalogue.Solder), new Utilisateur(),
            NSubstitute.Substitute.For<IInitialisationProduction>());
        foreach (var action in new Func<Task>[] { () => actions.SolderAsync(cle), () => actions.ReactiverAsync(cle) })
            Assert.Equal("Vous n'êtes pas autorisé à faire cette opération sur les commandes.",
                (await Assert.ThrowsAsync<AccesRefuseException>(action)).Message);
    }

    [FactDb2Ecriture]
    public async Task Lignes_d_une_commande_de_bout_en_bout()
    {
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        var article = await ArticleDuClientAsync(cnx);
        Assert.NotNull(article);
        var client = await ValeursAsync(cnx, "SELECT CDDTPC, CDDTDC, CDDDOS, CDDCLE FROM NP11F.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?",
            BaseDeTest.Societe, BaseDeTest.CompteGeneral, BaseDeTest.CompteClient);
        var adtcde = await ValeursAsync(cnx, "SELECT ADTCDE FROM NP11F.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?",
            BaseDeTest.Societe, article.Value.Article, article.Value.Indice);
        CleCommande? cle = null;
        try
        {
            // En-tête
            var entete = new SaisieCommandesService(new SaisieCommandesDb2(BaseDeTest.Configuration), DroitsSimules.Base(new Utilisateur()), new Utilisateur());
            var e = await entete.PreparerAsync(new DebutCommande
            {
                CompteGeneral = BaseDeTest.CompteGeneral, CompteClient = BaseDeTest.CompteClient, TypeCommande = "4", Enseigne = "1",
            });
            e.Designation1 = "TEST NETPRINT SAAS LIGNES - A SUPPRIMER";
            e.DateLivraison = DateOnly.FromDateTime(DateTime.Today.AddDays(20));
            e.Interlocuteur = "TEST SAAS";
            e.Fabricant = "LEN";
            cle = await entete.CreerAsync(e);
            sortie.WriteLine($"Commande {cle.Libelle}, article {article.Value.Article} {article.Value.Indice}");

            // Ligne : valeurs par défaut, compléments, avertissements acceptés
            var service = new SaisieLignesService(Lignes, DroitsSimules.Base(new Utilisateur()), new Utilisateur(), Production());
            var l = await service.NouvelleAsync(cle);
            l.Article = article.Value.Article;
            l.Indice = article.Value.Indice;
            l.Quantite = 2500;
            l.PrixBrut = 49;
            l.PrixSaisi = true;
            l.DateLivraison = NextWorkingDay(DateOnly.FromDateTime(DateTime.Today.AddDays(15)));
            l.AdresseSiege = true;
            l = await service.CompleterAsync(cle, l);
            sortie.WriteLine($"Complétée : « {l.Designation} » {l.Unite} montant {l.Montant} cession {l.PrixCession} commission {l.TauxCommission}");
            l.AvertissementsAcceptes = [.. typeof(AvertissementsLigne).GetFields().Select(f => (string)f.GetValue(null)!)];
            var numero = await service.EnregistrerAsync(cle, l);
            Assert.Equal(1, numero);

            var fiche = await Consultation.LireFicheAsync(BaseDeTest.Societe, cle, null, default);
            Assert.NotNull(fiche);
            var ligne = Assert.Single(fiche.Lignes);
            Assert.Equal(2500, ligne.Ligne.Dnqtec);
            Assert.Equal(49m, ligne.Ligne.Dnpus);
            var total = await ValeursAsync(cnx, "SELECT CCPXVE, CCUNIT FROM NP11F.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?",
                BaseDeTest.Societe, cle.Numero, cle.Cle);
            sortie.WriteLine($"En-tête : total {total[0]}, unité {total[1]}");
            Assert.Equal("LT", Convert.ToString(total[1])!.Trim());

            // Modification de la quantité
            var lue = (await service.LireAsync(cle, 1))!;
            lue.Quantite = 5000;
            lue.AvertissementsAcceptes = l.AvertissementsAcceptes;
            await service.EnregistrerAsync(cle, lue);
            Assert.Equal(5000, (await service.LireAsync(cle, 1))!.Quantite);

            // Solde puis réactivation, puis suppression
            await service.SolderAsync(cle, 1);
            Assert.True((await service.LireAsync(cle, 1))!.Soldee);
            await service.ReactiverAsync(cle, 1);
            Assert.False((await service.LireAsync(cle, 1))!.Soldee);
            await service.SupprimerAsync(cle, 1);
            Assert.Null(await service.LireAsync(cle, 1));

            // Actions sur la commande : nouvelle ligne, solde, réactivation, suppression
            var l2 = l.Avec(x => { x.NumeroLigne = 0; x.Empreinte = ""; });
            Assert.Equal(1, await service.EnregistrerAsync(cle, l2));
            IActionsCommande actions = service;
            await actions.SolderAsync(cle);
            Assert.True((await service.LireAsync(cle, 1))!.Soldee);
            Assert.Equal("D", Convert.ToString((await ValeursAsync(cnx, "SELECT CCTAGS FROM NP11F.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?",
                BaseDeTest.Societe, cle.Numero, cle.Cle))[0])!.Trim());
            await Assert.ThrowsAsync<NetPrint.Socle.RegleMetierException>(() => actions.SolderAsync(cle));
            await actions.ReactiverAsync(cle);
            await actions.SupprimerAsync(cle);
            Assert.Empty(await ValeursAsync(cnx, "SELECT 1 FROM NP11F.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", BaseDeTest.Societe, cle.Numero, cle.Cle));
            Assert.Empty(await ValeursAsync(cnx, "SELECT 1 FROM NP11F.NEG100 WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ?", BaseDeTest.Societe, cle.Numero, cle.Cle));

            var journal = await ValeursAsync(cnx, "SELECT LISTAGG(DETYMO, '') WITHIN GROUP (ORDER BY DEDTHE) FROM NP11F.NEG100E WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ?",
                BaseDeTest.Societe, cle.Numero, cle.Cle);
            sortie.WriteLine($"Journal NEG100E : {journal[0]}");
        }
        finally
        {
            if (cle is not null) await NettoyerAsync(cnx, cle, client, article!.Value, adtcde);
        }
    }

    // Appels de livraison : ligne « à la demande » de 10 000, appels créés, modifiés, supprimés ; reste de l'origine, solde,
    // report de prix
    [FactDb2Ecriture]
    public async Task Appels_de_livraison_de_bout_en_bout()
    {
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        var article = await ArticleDuClientAsync(cnx);
        Assert.NotNull(article);
        var client = await ValeursAsync(cnx, "SELECT CDDTPC, CDDTDC, CDDDOS, CDDCLE FROM NP11F.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?",
            BaseDeTest.Societe, BaseDeTest.CompteGeneral, BaseDeTest.CompteClient);
        var adtcde = await ValeursAsync(cnx, "SELECT ADTCDE FROM NP11F.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?",
            BaseDeTest.Societe, article.Value.Article, article.Value.Indice);
        HashSet<string> tous = [.. typeof(AvertissementsLigne).GetFields().Select(f => (string)f.GetValue(null)!)];
        var date = NextWorkingDay(DateOnly.FromDateTime(DateTime.Today.AddDays(15)));
        CleCommande? cle = null;
        try
        {
            var entete = new SaisieCommandesService(new SaisieCommandesDb2(BaseDeTest.Configuration), DroitsSimules.Base(new Utilisateur()), new Utilisateur());
            var e = await entete.PreparerAsync(new DebutCommande
            {
                CompteGeneral = BaseDeTest.CompteGeneral, CompteClient = BaseDeTest.CompteClient, TypeCommande = "4", Enseigne = "1",
            });
            e.Designation1 = "TEST NETPRINT SAAS APPELS - A SUPPRIMER";
            e.DateLivraison = DateOnly.FromDateTime(DateTime.Today.AddDays(20));
            e.Interlocuteur = "TEST SAAS";
            e.Fabricant = "LEN";
            cle = await entete.CreerAsync(e);
            sortie.WriteLine($"Commande {cle.Libelle}");

            var service = new SaisieLignesService(Lignes, DroitsSimules.Base(new Utilisateur()), new Utilisateur(), Production());
            IAppelsLivraison appels = service;
            async Task<(int Qteo, int Qtea, int Qtec, string Sold)> Origine()
            {
                var v = await ValeursAsync(cnx, "SELECT DNQTEO, DNQTEA, DNQTEC, DNSOLD FROM NP11F.NEG100 WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ? AND DNNLIG = 1",
                    BaseDeTest.Societe, cle.Numero, cle.Cle);
                return (Convert.ToInt32(v[0]), Convert.ToInt32(v[1]), Convert.ToInt32(v[2]), Convert.ToString(v[3])!.Trim());
            }

            // Ligne « à la demande » de 10 000
            var o = await service.NouvelleAsync(cle);
            (o.Article, o.Indice, o.Statut, o.Quantite, o.PrixBrut, o.PrixSaisi) = (article.Value.Article, article.Value.Indice, StatutsLigne.ALaDemande, 10000, 49, true);
            o.DateLivraison = date;
            o.AdresseSiege = true;
            o = await service.CompleterAsync(cle, o);
            o.AvertissementsAcceptes = tous;
            Assert.Equal(1, await service.EnregistrerAsync(cle, o));
            Assert.Equal((10000, 0, 10000, ""), await Origine());

            // Appel de 3000 (canal navigateur)
            var a = await appels.NouvelAsync(cle, 1);
            Assert.Equal(10000, a.ResteOrigine);
            (a.Quantite, a.DateLivraison, a.AvertissementsAcceptes) = (3000, date, tous);
            Assert.Equal(2, await appels.EnregistrerAsync(cle, a, CanalAppel.Navigateur));
            Assert.Equal((10000, 3000, 7000, ""), await Origine());
            var appel = await ValeursAsync(cnx, "SELECT DNSTAT, DNLORI, DNPUS, DNQTEO, DNQTEC FROM NP11F.NEG100 WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ? AND DNNLIG = 2",
                BaseDeTest.Societe, cle.Numero, cle.Cle);
            Assert.Equal(("1", 1, 49m, 0, 3000), (Convert.ToString(appel[0])!.Trim(), Convert.ToInt32(appel[1]), Convert.ToDecimal(appel[2]),
                Convert.ToInt32(appel[3]), Convert.ToInt32(appel[4])));

            // Dépassement du reste : avertissement à accepter
            var trop = await appels.NouvelAsync(cle, 1);
            (trop.Quantite, trop.DateLivraison) = (8000, date);
            trop.AvertissementsAcceptes = [.. tous.Where(x => x != AvertissementsLigne.DepassementOrigine)];
            var ex = await Assert.ThrowsAsync<SaisieInvalideException>(() => appels.EnregistrerAsync(cle, trop, CanalAppel.Saisie));
            Assert.True(ex.Forcable);
            Assert.Contains(ex.Erreurs, x => x.Zone == AvertissementsLigne.DepassementOrigine);

            // Modification de l'appel par la saisie des lignes (même moteur) : 3000 → 4000
            var lue = (await service.LireAsync(cle, 2))!;
            Assert.True(lue.EstAppel);
            Assert.Equal(7000, lue.ResteOrigine);
            (lue.Quantite, lue.AvertissementsAcceptes) = (4000, tous);
            await service.EnregistrerAsync(cle, lue);
            Assert.Equal((10000, 4000, 6000, ""), await Origine());

            // Nouveau prix de l'origine reporté sur l'appel
            var lo = (await service.LireAsync(cle, 1))!;
            (lo.PrixBrut, lo.AvertissementsAcceptes) = (55, tous);
            await service.EnregistrerAsync(cle, lo);
            Assert.Equal([2], await appels.ReporterPrixAsync(cle, 1));
            Assert.Equal(55m, Convert.ToDecimal((await ValeursAsync(cnx, "SELECT DNPUS FROM NP11F.NEG100 WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ? AND DNNLIG = 2",
                BaseDeTest.Societe, cle.Numero, cle.Cle))[0]));
            Assert.Empty(await appels.ReporterPrixAsync(cle, 1));
            sortie.WriteLine($"Solde du maxi : {await appels.CalculerMaxiAsync(cle, 1)}");

            // Appel du reste : origine soldée ; sa suppression la remet en cours
            var fin = await appels.NouvelAsync(cle, 1);
            (fin.Quantite, fin.DateLivraison, fin.AvertissementsAcceptes) = (6000, date, tous);
            Assert.Equal(3, await appels.EnregistrerAsync(cle, fin, CanalAppel.Edi));
            Assert.Equal((10000, 10000, 0, "O"), await Origine());
            await service.SupprimerAsync(cle, 3);
            Assert.Equal((10000, 4000, 6000, ""), await Origine());

            // L'origine ne se supprime pas tant qu'elle a des appels ; l'appel, si
            await Assert.ThrowsAsync<NetPrint.Socle.RegleMetierException>(() => service.SupprimerAsync(cle, 1));
            await appels.SupprimerAsync(cle, 2, CanalAppel.Saisie);
            Assert.Equal((10000, 0, 10000, ""), await Origine());

            var journal = await ValeursAsync(cnx, "SELECT LISTAGG(DNNLIG || DETYMO, ' ') WITHIN GROUP (ORDER BY DEDTHE, DNNLIG) FROM NP11F.NEG100E WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ?",
                BaseDeTest.Societe, cle.Numero, cle.Cle);
            sortie.WriteLine($"Journal NEG100E : {journal[0]}");
        }
        finally
        {
            if (cle is not null) await NettoyerAsync(cnx, cle, client, article!.Value, adtcde);
        }
    }

    // Tableau de bord EDI : appel créé, contrôlé sans écriture, modifié en place puis supprimé, son lien EDI105 écrit et retiré dans
    // la transaction de l'appel ; une écriture liée en échec annule l'appel. N° EDI fictif (aucune ligne EDI100 touchée).
    [FactDb2Ecriture]
    public async Task Appel_EDI_et_son_lien_EDI105_dans_la_meme_transaction()
    {
        const long idEdi = 999_999_901;
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        var article = await ArticleDuClientAsync(cnx);
        Assert.NotNull(article);
        var client = await ValeursAsync(cnx, "SELECT CDDTPC, CDDTDC, CDDDOS, CDDCLE FROM NP11F.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?",
            BaseDeTest.Societe, BaseDeTest.CompteGeneral, BaseDeTest.CompteClient);
        var adtcde = await ValeursAsync(cnx, "SELECT ADTCDE FROM NP11F.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?",
            BaseDeTest.Societe, article.Value.Article, article.Value.Indice);
        HashSet<string> tous = [.. typeof(AvertissementsLigne).GetFields().Select(f => (string)f.GetValue(null)!)];
        var date = NextWorkingDay(DateOnly.FromDateTime(DateTime.Today.AddDays(15)));
        var edi = new TraitementAppelsEdiDb2(BaseDeTest.Configuration);
        CleCommande? cle = null;
        async Task<int> Liens(int ligne) => Convert.ToInt32((await ValeursAsync(cnx,
            "SELECT COUNT(*) FROM NP11F.EDI105 WHERE RSOC = ? AND ID = ? AND LEDOSS = ? AND LEDCLE = ? AND LELIGC = ? AND LELIGAD = 1",
            BaseDeTest.Societe, idEdi, cle!.Numero, cle.Cle, ligne))[0]);
        try
        {
            var entete = new SaisieCommandesService(new SaisieCommandesDb2(BaseDeTest.Configuration), DroitsSimules.Base(new Utilisateur()), new Utilisateur());
            var e = await entete.PreparerAsync(new DebutCommande
            {
                CompteGeneral = BaseDeTest.CompteGeneral, CompteClient = BaseDeTest.CompteClient, TypeCommande = "4", Enseigne = "1",
            });
            e.Designation1 = "TEST NETPRINT SAAS APPELS EDI - A SUPPRIMER";
            e.DateLivraison = DateOnly.FromDateTime(DateTime.Today.AddDays(20));
            e.Interlocuteur = "TEST SAAS";
            e.Fabricant = "LEN";
            cle = await entete.CreerAsync(e);
            sortie.WriteLine($"Commande {cle.Libelle}");
            var service = new SaisieLignesService(Lignes, DroitsSimules.Base(new Utilisateur()), new Utilisateur(), Production());

            var o = await service.NouvelleAsync(cle);
            (o.Article, o.Indice, o.Statut, o.Quantite, o.PrixBrut, o.PrixSaisi) = (article.Value.Article, article.Value.Indice, StatutsLigne.ALaDemande, 10000, 49, true);
            o.DateLivraison = date;
            o.AdresseSiege = true;
            o = await service.CompleterAsync(cle, o);
            o.AvertissementsAcceptes = tous;
            Assert.Equal(1, await service.EnregistrerAsync(cle, o));

            // Contrôle seul : rien d'écrit
            var a = await service.NouvelAsync(cle, 1);
            (a.Quantite, a.DateLivraison, a.NumeroAppel, a.AvertissementsAcceptes) = (3000, date, "CDE-EDI-10", tous);
            Assert.Equal(0, await service.EnregistrerAppelEdiAsync(cle, a, edi.Lier(BaseDeTest.Societe, idEdi, cle, 1), simuler: true));
            Assert.Null(await service.LireAsync(cle, 2));

            // Écriture liée en échec : l'appel n'est pas écrit non plus
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.EnregistrerAppelEdiAsync(cle, a,
                (_, _, _, _) => throw new InvalidOperationException("échec du lien"), simuler: false));
            Assert.Null(await service.LireAsync(cle, 2));

            // Création avec son lien
            Assert.Equal(2, await service.EnregistrerAppelEdiAsync(cle, a, edi.Lier(BaseDeTest.Societe, idEdi, cle, 1), simuler: false));
            Assert.Equal(1, await Liens(2));

            // Modification en place : même ligne, lien remplacé (pas de doublon)
            var m = (await service.LireAsync(cle, 2))!;
            (m.Quantite, m.AvertissementsAcceptes) = (3500, tous);
            Assert.Equal(2, await service.EnregistrerAppelEdiAsync(cle, m, edi.Lier(BaseDeTest.Societe, idEdi, cle, 1), simuler: false));
            Assert.Equal(3500, (await service.LireAsync(cle, 2))!.Quantite);
            Assert.Equal(1, await Liens(2));

            // Un appel EDI ne se supprime pas par la saisie ; par l'EDI, son lien part avec lui
            await Assert.ThrowsAsync<NetPrint.Socle.RegleMetierException>(() => service.SupprimerAsync(cle, 2));
            await service.SupprimerAppelEdiAsync(cle, 2, edi.Delier(BaseDeTest.Societe, cle), simuler: false);
            Assert.Null(await service.LireAsync(cle, 2));
            Assert.Equal(0, await Liens(2));
        }
        finally
        {
            await using (var cmd = cnx.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM NP11F.EDI105 WHERE RSOC = ? AND ID = ?";
                cmd.Parameters.AddWithValue("a", BaseDeTest.Societe);
                cmd.Parameters.AddWithValue("b", idEdi);
                await cmd.ExecuteNonQueryAsync();
            }
            if (cle is not null) await NettoyerAsync(cnx, cle, client, article!.Value, adtcde);
        }
    }

    // Lecture seule : norme de la ligne cherchée dans NOR010F pour l'enseigne de la commande (CTL520)
    [FactDb2]
    public async Task Norme_controlee_pour_l_enseigne_de_la_commande()
    {
        var cle = new CleCommande(68916, "9");
        var c = (await Lignes.ContexteAsync(BaseDeTest.Societe, cle, null, default))!;
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        var norme = Convert.ToString((await ValeursAsync(cnx, "SELECT NOCOD FROM NP11F.NOR010F WHERE RSOC = ? AND NOENS = ? FETCH FIRST 1 ROW ONLY",
            BaseDeTest.Societe, c.Enseigne))[0])!.Trim();
        Assert.True((await Lignes.VerifierAsync(BaseDeTest.Societe, cle, c, new LigneSaisie { Norme = norme }, null, default)).NormeExiste);
        Assert.False((await Lignes.VerifierAsync(BaseDeTest.Societe, cle, c, new LigneSaisie { Norme = "ZZZZ" }, null, default)).NormeExiste);
        Assert.True((await Lignes.VerifierAsync(BaseDeTest.Societe, cle, c, new LigneSaisie(), null, default)).NormeExiste);
    }

    // Lecture seule : une ligne présente dans un pré-BL non basculé (EXP510 / EXP509.HENBL <> 'O') est repérée par les vérifications
    [FactDb2]
    public async Task Ligne_d_un_pre_BL_non_bascule_reperee()
    {
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        var v = await ValeursAsync(cnx, """
            SELECT p.HNOBL, p.HNODOS, p.HCLEF, p.HNUMLC FROM NP11F.EXP510 p
            JOIN NP11F.EXP509 e ON e.RSOC = p.RSOC AND e.HNOBL = p.HNOBL AND e.HENBL <> 'O'
            JOIN NP11F.AB001 a ON a.RSOC = p.RSOC AND a.RDOSS = p.HNODOS AND a.CCDCLE = p.HCLEF AND a.CCTYPC IN ('3', '4')
            WHERE p.RSOC = ? AND p.HNUMLC > 0 FETCH FIRST 1 ROW ONLY
            """, BaseDeTest.Societe);
        Assert.NotEmpty(v);
        var cle = new CleCommande(Convert.ToInt32(v[1]), Convert.ToString(v[2])!.Trim());
        var c = (await Lignes.ContexteAsync(BaseDeTest.Societe, cle, null, default))!;
        var ligne = new LigneSaisie { NumeroLigne = Convert.ToInt32(v[3]) };
        var verifs = await Lignes.VerifierAsync(BaseDeTest.Societe, cle, c, ligne, null, default);
        Assert.NotNull(verifs.PreBlNonBascule);
        Assert.Null((await Lignes.VerifierAsync(BaseDeTest.Societe, cle, c, new LigneSaisie(), null, default)).PreBlNonBascule);
    }

    // Trace d'un forçage de l'encours (EVE200 « FE ») : écrite puis supprimée (ligne d'audit du test seulement)
    [FactDb2Ecriture]
    public async Task Forcage_de_l_encours_trace_dans_EVE200()
    {
        var cle = new CleCommande(68916, "9");
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        var avant = Convert.ToInt32((await ValeursAsync(cnx, "SELECT COALESCE(MAX(AMLIG), 0) FROM NP11F.EVE200"))[0]);
        await Lignes.TracerForcageEncoursAsync(BaseDeTest.Societe, "np11", cle, BaseDeTest.CompteGeneral, BaseDeTest.CompteClient, "ARTESSAI", "", default);
        var v = await ValeursAsync(cnx, """
            SELECT AMLIG, AMTYPE, AMPROF, AMDOSS, AMDCLE, AMGEN, AMCLI, AMART FROM NP11F.EVE200
            WHERE AMLIG > ? AND RSOC = ? AND AMTYPE = 'FE' AND AMDOSS = ? ORDER BY AMLIG DESC FETCH FIRST 1 ROW ONLY
            """, avant, BaseDeTest.Societe, cle.Numero);
        try
        {
            Assert.NotEmpty(v);
            Assert.Equal(("NP11", "9", BaseDeTest.CompteGeneral, BaseDeTest.CompteClient, "ARTESSAI"),
                (Convert.ToString(v[2])!.Trim(), Convert.ToString(v[4])!.Trim(), Convert.ToInt32(v[5]), Convert.ToInt32(v[6]), Convert.ToString(v[7])!.Trim()));
        }
        finally
        {
            if (v.Length > 0)
            {
                await using var cmd = cnx.CreateCommand();
                cmd.CommandText = "DELETE FROM NP11F.EVE200 WHERE AMLIG = ? AND AMTYPE = 'FE'";
                cmd.Parameters.AddWithValue("p", Convert.ToInt32(v[0]));
                await cmd.ExecuteNonQueryAsync();
            }
        }
    }

    // Lecture seule : une commande livrée et facturée du client d'essai serait refusée à la suppression
    [FactDb2]
    public async Task Commande_livree_non_supprimable()
    {
        var pieces = await Lignes.PiecesAsync(BaseDeTest.Societe, new CleCommande(68537, "9"), default);
        Assert.Equal((true, true), pieces);
        Assert.NotNull(SaisieLignesService.RefusSuppressionCommande(pieces.Bl, pieces.Facture));
    }

    [FactDb2Ecriture]
    public async Task Recalcul_des_reservations_par_STOCK03()
    {
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        var avant = await ValeursAsync(cnx, "SELECT PRQRES FROM NP11F.AK00F WHERE RSOC = 8 AND PRTSTO = 'P1' AND PRDEP = 1 AND PRREF = 'PPG01' AND PRIND = ' '");
        await Lignes.RecalculerStockAsync(8, "P1", 1, "PPG01", "", default);
        var apres = await ValeursAsync(cnx, "SELECT PRQRES FROM NP11F.AK00F WHERE RSOC = 8 AND PRTSTO = 'P1' AND PRDEP = 1 AND PRREF = 'PPG01' AND PRIND = ' '");
        sortie.WriteLine($"PRQRES avant {avant.FirstOrDefault()}, après {apres.FirstOrDefault()}");
    }

    // Import Excel : modes 2 (à la demande soldée + appels), planches (sous-références NEG100S), D puis E (appels sur la
    // ligne « à la demande » importée) dans une commande d'essai, puis suppression de la commande
    [FactDb2Ecriture]
    public async Task Import_Excel_de_bout_en_bout()
    {
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        var article = await ArticleDuClientAsync(cnx);
        Assert.NotNull(article);
        var (code, indice) = article.Value;
        Assert.True(indice == "", "L'import lit les articles d'indice vide (comme le WinDev)");
        var client = await ValeursAsync(cnx, "SELECT CDDTPC, CDDTDC, CDDDOS, CDDCLE FROM NP11F.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?",
            BaseDeTest.Societe, BaseDeTest.CompteGeneral, BaseDeTest.CompteClient);
        var adtcde = await ValeursAsync(cnx, "SELECT ADTCDE FROM NP11F.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?",
            BaseDeTest.Societe, code, " ");
        var adresse = await ValeursAsync(cnx, "SELECT MIN(ALNLIG) FROM NP11F.A500F WHERE RSOC = ? AND RGEN = ? AND RCLI = ?",
            BaseDeTest.Societe, BaseDeTest.CompteGeneral, BaseDeTest.CompteClient);
        CleCommande? cle = null;
        try
        {
            var entete = new SaisieCommandesService(new SaisieCommandesDb2(BaseDeTest.Configuration), DroitsSimules.Base(new Utilisateur()), new Utilisateur());
            var e = await entete.PreparerAsync(new DebutCommande
            {
                CompteGeneral = BaseDeTest.CompteGeneral, CompteClient = BaseDeTest.CompteClient, TypeCommande = "4", Enseigne = "1",
            });
            e.Designation1 = "TEST NETPRINT SAAS IMPORT - A SUPPRIMER";
            e.DateLivraison = DateOnly.FromDateTime(DateTime.Today.AddDays(20));
            e.Interlocuteur = "TEST SAAS";
            e.Fabricant = "LEN";
            cle = await entete.CreerAsync(e);
            sortie.WriteLine($"Commande {cle.Libelle}, article {code}");

            var saisie = new SaisieLignesService(Lignes, DroitsSimules.Base(new Utilisateur()), new Utilisateur(), Production());
            var import = new NetPrint.Modules.Ventes.Services.Import.ImportCommandeService(saisie, Lignes,
                new ModelesImportDb2(BaseDeTest.Configuration), new Utilisateur());
            var d1 = NextWorkingDay(DateOnly.FromDateTime(DateTime.Today.AddDays(15)));
            var d2 = NextWorkingDay(d1.AddDays(7));
            DateTime J(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);
            // Import après analyse, avec les avertissements de l'analyse acceptés (comme l'écran)
            async Task<ResultatImport> Importer(FichierImport f, OptionsImport o)
            {
                var a = await import.AnalyserAsync(cle, f, o);
                return await import.ImporterAsync(cle, f, o with { AvertissementsAcceptes = [.. a.Anomalies.Where(x => !x.Bloquante)] });
            }

            // Mode 2 : article col. A, quantité B, date C, prix D, n° d'appel E
            var detail = new ModeleImport
            {
                Nom = "Essai 2", Generation = GenerationLignes.ALaDemandeEtAppels, LigneTitres = 1, PremiereLigne = 2,
                Colonnes = new ColonnesImport { Article = 1, Quantite = 2, DateLivraison = 3, Prix = 4, NumeroAppel = 5 },
            };
            var fichier = Classeur(["Article", "Qté", "Date", "Prix", "Appel"],
                [code, 1000, J(d1), 49.5, "APP-1"], [code, 1500, J(d2), 49.5, "APP-2"]);
            var options = new OptionsImport { Modele = detail, Adresse = AdresseImport.Aucune };
            var apercu = await import.AnalyserAsync(cle, fichier, options);
            foreach (var a in apercu.Anomalies) sortie.WriteLine($"{(a.Bloquante ? "BLOQUANT" : "avert.")} l.{a.Ligne} c.{a.Colonne} {a.Message}");
            Assert.False(apercu.Bloque);
            Assert.Equal(3, apercu.Lignes.Count);
            var r = await Importer(fichier, options);
            Assert.Equal((3, 1, 3), (r.Lignes, r.PremiereLigne, r.DerniereLigne));
            var origine = await ValeursAsync(cnx, "SELECT DNSTAT, DNSOLD, DNQTEC, DNQTEO, DNQTEA, DNLORI FROM NP11F.NEG100 WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ? AND DNNLIG = 1",
                BaseDeTest.Societe, cle.Numero, cle.Cle);
            Assert.Equal(("3", "O", 0, 2500, 2500, 1), (Convert.ToString(origine[0])!.Trim(), Convert.ToString(origine[1])!.Trim(),
                Convert.ToInt32(origine[2]), Convert.ToInt32(origine[3]), Convert.ToInt32(origine[4]), Convert.ToInt32(origine[5])));
            var appel = (await saisie.LireAsync(cle, 3))!;
            Assert.Equal((StatutsLigne.Normal, 1, 1500, "APP-2", d2, 49.5m), (appel.Statut, appel.LigneOrigine, appel.Quantite, appel.NumeroAppel,
                appel.DateLivraison, appel.PrixBrut));

            // Planches : 2 planches (quantités 1 000 et 500), 2 sous-références
            var planches = new ModeleImport
            {
                Nom = "Essai planches", Type = TypeImport.Planches, LigneTitres = 3, PremiereLigne = 4, PlancheColonneDe = 6, PlancheColonneA = 7,
                PlancheLigneAppel = 1, PlancheLigneQuantite = 2,
                Colonnes = new ColonnesImport { Article = 1, DateLivraison = 2, Prix = 3, CodeSousReference = 4, DesignationSousReference = 5, Marque = 8 },
            };
            var fp = Classeur([null, null, null, null, null, "PL-1", "PL-2"], [null, null, null, null, null, 1000, 500],
                ["Article", "Date", "Prix", "Sous-réf.", "Désignation", "P1", "P2", "Marque"],
                [code, J(d1), 30, "SREF-1", "SOUS REF UN", 2, 1, "MARQUE"], [code, J(d1), 30, "SREF-2", "SOUS REF DEUX", 1, null, "MARQUE"]);
            var op = new OptionsImport { Modele = planches, Adresse = AdresseImport.Aucune };
            var ap = await import.AnalyserAsync(cle, fp, op);
            foreach (var a in ap.Anomalies) sortie.WriteLine($"{(a.Bloquante ? "BLOQUANT" : "avert.")} l.{a.Ligne} c.{a.Colonne} {a.Message}");
            Assert.False(ap.Bloque);
            var rp = await Importer(fp, op);
            Assert.Equal((3, 3, 4, 6), (rp.Lignes, rp.SousReferences, rp.PremiereLigne, rp.DerniereLigne));
            var sous = await ValeursAsync(cnx, "SELECT COUNT(*), SUM(DSQTEC), MAX(DSSREF) FROM NP11F.NEG100S WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ? AND DNNLIG = 5",
                BaseDeTest.Societe, cle.Numero, cle.Cle);
            Assert.Equal((2, 3000, "SREF-2"), (Convert.ToInt32(sous[0]), Convert.ToInt32(sous[1]), Convert.ToString(sous[2])!.Trim()));
            Assert.Equal(3000, (await saisie.LireAsync(cle, 5))!.Quantite);   // (2 + 1) poses × 1 000

            // D puis E : une ligne « à la demande » de 5 000, puis deux appels dessus (adresse lue dans le fichier)
            if (adresse.Length > 0 && adresse[0] is not DBNull)
            {
                var d = detail with { Nom = "Essai D", Generation = GenerationLignes.ALaDemande };
                var fd = Classeur(["Article", "Qté", "Date", "Prix", "Appel"], [code, 5000, J(d2), 40, ""]);
                await Importer(fd, options with { Modele = d });
                var existantes = new ModeleImport
                {
                    Nom = "Essai E", Generation = GenerationLignes.AppelsSurExistantes, LigneTitres = 1, PremiereLigne = 2,
                    Colonnes = new ColonnesImport { Article = 1, Quantite = 2, DateLivraison = 3, NumeroAdresse = 4 },
                };
                var fe = Classeur(["Article", "Qté", "Date", "Adresse"], [code, 1000, J(d1), Convert.ToInt32(adresse[0])], [code, 1500, J(d2), Convert.ToInt32(adresse[0])]);
                var ae = await import.AnalyserAsync(cle, fe, options with { Modele = existantes });
                foreach (var a in ae.Anomalies) sortie.WriteLine($"{(a.Bloquante ? "BLOQUANT" : "avert.")} l.{a.Ligne} c.{a.Colonne} {a.Message}");
                Assert.All(ae.Lignes, l => Assert.Equal(7, l.LigneOrigine));
                var re = await Importer(fe, options with { Modele = existantes });
                Assert.Equal((8, 9), (re.PremiereLigne, re.DerniereLigne));
                Assert.Equal(2500, (await saisie.LireAsync(cle, 7))!.Quantite);   // reste à appeler 5 000 − 2 500
            }

            // Import refusé (article inexistant) : rien n'est écrit
            var avant = Convert.ToInt32((await ValeursAsync(cnx, "SELECT COUNT(*) FROM NP11F.NEG100 WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ?",
                BaseDeTest.Societe, cle.Numero, cle.Cle))[0]);
            var faux = Classeur(["Article", "Qté", "Date", "Prix", "Appel"], ["ARTICLE-INEXISTANT", 1000, J(d1), 10, "X"]);
            await Assert.ThrowsAsync<NetPrint.Socle.RegleMetierException>(() => Importer(faux, options));
            Assert.Equal(avant, Convert.ToInt32((await ValeursAsync(cnx, "SELECT COUNT(*) FROM NP11F.NEG100 WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ?",
                BaseDeTest.Societe, cle.Numero, cle.Cle))[0]));

            IActionsCommande actions = saisie;
            await actions.SupprimerAsync(cle);
            Assert.Empty(await ValeursAsync(cnx, "SELECT 1 FROM NP11F.NEG100S WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ?", BaseDeTest.Societe, cle.Numero, cle.Cle));
        }
        finally
        {
            if (cle is not null) await NettoyerAsync(cnx, cle, client, article!.Value, adtcde);
        }
    }

    internal static FichierImport Classeur(params object?[][] lignes)
    {
        using var classeur = new ClosedXML.Excel.XLWorkbook();
        var feuille = classeur.AddWorksheet("Commande");
        for (var i = 0; i < lignes.Length; i++)
            for (var j = 0; j < lignes[i].Length; j++)
            {
                var c = feuille.Cell(i + 1, j + 1);
                switch (lignes[i][j])
                {
                    case string t: c.Value = t; break;
                    case DateTime d: c.Value = d; break;
                    case int n: c.Value = n; break;
                    case double x: c.Value = x; break;
                    case decimal m: c.Value = (double)m; break;
                }
            }
        using var flux = new MemoryStream();
        classeur.SaveAs(flux);
        return new FichierImport("essai.xlsx", flux.ToArray());
    }

    private static DateOnly NextWorkingDay(DateOnly d) =>
        d.DayOfWeek switch { DayOfWeek.Saturday => d.AddDays(2), DayOfWeek.Sunday => d.AddDays(1), _ => d };

    // Lancement en fabrication (NEG515, NEG510 F10) d'une commande d'essai d'une ligne : valeurs proposées, contrôles,
    // lancement, modification, F10 refusé puis accepté, rattachement, affectation de stock s'il y en a, suppression
    [FactDb2Ecriture]
    public async Task Lancement_en_fabrication_de_bout_en_bout()
    {
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        var article = await ArticleDuClientAsync(cnx, avecStock: true);
        Assert.NotNull(article);
        var client = await ValeursAsync(cnx, "SELECT CDDTPC, CDDTDC, CDDDOS, CDDCLE FROM NP11F.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?",
            BaseDeTest.Societe, BaseDeTest.CompteGeneral, BaseDeTest.CompteClient);
        var adtcde = await ValeursAsync(cnx, "SELECT ADTCDE FROM NP11F.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?",
            BaseDeTest.Societe, article.Value.Article, article.Value.Indice);
        var production = Production();
        var lancement = new LancementCommandeService(new LancementCommandeDb2(BaseDeTest.Configuration), DroitsSimules.Base(new Utilisateur()), production, new Utilisateur());
        var crees = new List<NumeroOf>();
        var commandes = new List<CleCommande>();
        var livraison = DateOnly.FromDateTime(DateTime.Today.AddDays(25));
        // Commande d'essai d'une ligne de l'article
        async Task<CleCommande> CommandeAsync(int quantite)
        {
            var entete = new SaisieCommandesService(new SaisieCommandesDb2(BaseDeTest.Configuration), DroitsSimules.Base(new Utilisateur()), new Utilisateur());
            var e = await entete.PreparerAsync(new DebutCommande
            {
                CompteGeneral = BaseDeTest.CompteGeneral, CompteClient = BaseDeTest.CompteClient, TypeCommande = "4", Enseigne = "1",
            });
            (e.Designation1, e.DateLivraison, e.Interlocuteur, e.Fabricant) = ("TEST NETPRINT SAAS LANCEMENT - A SUPPRIMER", livraison, "TEST SAAS", "LEN");
            var c = await entete.CreerAsync(e);
            commandes.Add(c);
            var service = new SaisieLignesService(Lignes, DroitsSimules.Base(new Utilisateur()), new Utilisateur(), Production());
            var l = await service.NouvelleAsync(c);
            (l.Article, l.Indice, l.Quantite, l.PrixBrut, l.PrixSaisi, l.AdresseSiege) = (article.Value.Article, article.Value.Indice, quantite, 49, true, true);
            l.DateLivraison = NextWorkingDay(DateOnly.FromDateTime(DateTime.Today.AddDays(15)));
            l = await service.CompleterAsync(c, l);
            l.AvertissementsAcceptes = [.. typeof(AvertissementsLigne).GetFields().Select(f => (string)f.GetValue(null)!)];
            await service.EnregistrerAsync(c, l);
            return c;
        }
        try
        {
            var cle = await CommandeAsync(2500);
            var reference = new ReferenceArticle(article.Value.Article, article.Value.Indice);
            sortie.WriteLine($"Commande {cle.Libelle}, article {reference.Article} {reference.Indice}");

            async Task<ArticleALancer> ArticleAsync() => (await lancement.LireAsync(cle))!.Articles.Single();
            Assert.Equal(2500, (await ArticleAsync()).ResteAAffecter);

            // Valeurs proposées
            var demande = await lancement.PreparerAsync(cle, [reference]);
            sortie.WriteLine($"Proposé : « {demande.Designation1} » cat. {demande.Categorie}/{demande.SousCategorie} MAD {demande.DateMiseADisposition} " +
                $"modèle {demande.Modele}{demande.IndiceComposition} préc. {demande.DossierPrecedent?.Libelle} devis {demande.Devis?.Numero} norme {demande.Norme}");
            var besoin = Assert.Single(demande.Articles);
            Assert.Equal((2500, 2500, livraison), (besoin.AFabriquer, besoin.AAffecter, demande.DateMiseADisposition));
            Assert.Equal((BaseDeTest.CompteClient, "1"), (demande.CompteClient, demande.Enseigne));
            if (demande.Designation1 == "") demande = demande with { Designation1 = "TEST NETPRINT SAAS LANCEMENT" };

            // Affecté au-delà du commandé : refusé
            var trop = await Assert.ThrowsAsync<DemandeOfInvalideException>(() =>
                lancement.LancerAsync(cle, demande with { Articles = [besoin with { AFabriquer = 3000, AAffecter = 3000 }] }));
            Assert.Contains(trop.Erreurs, x => x.Message == PreparationLancement.Messages.AffecteSuperieurCommande);

            var of = await lancement.LancerAsync(cle, demande);
            crees.Add(of);
            sortie.WriteLine($"OF {of.Libelle}");
            var a = await ArticleAsync();
            Assert.Equal(0, a.ResteAAffecter);
            Assert.Contains(a.Sources, s => s.Of == of && s.Nature == NatureSource.OfAOuvrir && s.AffecteCommande == 2500);

            // Modification : 3000 à fabriquer, 2000 affectés
            var lue = (await lancement.LireLancementAsync(cle, of))!;
            await lancement.ModifierLancementAsync(cle, of, lue with { Articles = [lue.Articles[0] with { AFabriquer = 3000, AAffecter = 2000 }] });
            Assert.Equal(500, (await ArticleAsync()).ResteAAffecter);

            // F10 refusé tant qu'un OF existe pour la commande
            var refus = await Assert.ThrowsAsync<NetPrint.Socle.RegleMetierException>(() => lancement.CreerOfAutomatiqueAsync(cle));
            Assert.Equal("Un OF a déjà été créé pour cette commande.", refus.Message);

            // Rattachement (AL) refusé : l'OF sert déjà la commande
            await Assert.ThrowsAsync<NetPrint.Socle.RegleMetierException>(() => lancement.RattacherAsync(cle, of, reference));

            await lancement.SupprimerLancementAsync(cle, of);
            Assert.Equal(EtatOf.Inconnu, await production.EtatAsync(of));
            Assert.Equal(2500, (await ArticleAsync()).ResteAAffecter);

            // F10 : un OF, tout le commandé fabriqué et affecté
            var auto = await lancement.CreerOfAutomatiqueAsync(cle);
            crees.Add(auto);
            Assert.Equal(EtatOf.AOuvrir, await production.EtatAsync(auto));
            var d = (await lancement.LireLancementAsync(cle, auto))!;
            sortie.WriteLine($"F10 : OF {auto.Libelle} « {d.Designation1} » cat. {d.Categorie} lancé {d.QuantiteLancee} dossier du {d.DateDossier}");
            Assert.Equal((2500, 2500), (d.Articles.Single().AFabriquer, d.Articles.Single().AAffecter));

            // Rattachement (AL) d'une 2e commande à l'OF à ouvrir : reste à affecter fabriqué et affecté, quantité lancée augmentée
            var autre = await CommandeAsync(1000);
            await lancement.RattacherAsync(autre, auto, reference);
            Assert.Equal(0, (await lancement.LireAsync(autre))!.Articles.Single().ResteAAffecter);
            Assert.Equal(d.QuantiteLancee + 1000, (await lancement.LireLancementAsync(autre, auto))!.QuantiteLancee);
            await Assert.ThrowsAsync<NetPrint.Socle.RegleMetierException>(() => lancement.RattacherAsync(autre, auto, reference));
            // Un lien sans affectation reste modifiable et supprimable (pas de rattachement par-dessus)
            var lueAutre = (await lancement.LireLancementAsync(autre, auto))!;
            await lancement.ModifierLancementAsync(autre, auto, lueAutre with { Articles = [lueAutre.Articles[0] with { AFabriquer = 500, AAffecter = 0 }] });
            Assert.Contains((await lancement.LireAsync(autre))!.Articles.Single().Sources, s => s.Of == auto && s.LieALaCommande && s.AffecteCommande == 0);
            await lancement.SupprimerLancementAsync(autre, auto);
            Assert.Equal(EtatOf.AOuvrir, await production.EtatAsync(auto));   // sert encore la 1re commande
            await lancement.SupprimerLancementAsync(cle, auto);
            Assert.Equal(EtatOf.Inconnu, await production.EtatAsync(auto));

            // Affectation du stock d'un OF ouvert (ou d'un lot) disponible, puis sa suppression
            a = await ArticleAsync();
            var stock = a.Sources.FirstOrDefault(s => s.Nature != NatureSource.OfAOuvrir && s.Disponible > 0);
            if (stock is null)
                sortie.WriteLine("Aucun stock disponible pour cet article : affectation non essayée.");
            else
            {
                var q = Math.Min(stock.Disponible, a.ResteAAffecter);
                sortie.WriteLine($"Affectation de {q} sur {stock.Of.Libelle} ({stock.Nature}, dispo {stock.Disponible})");
                await Assert.ThrowsAsync<DemandeOfInvalideException>(() => lancement.AffecterStockAsync(cle, stock.Of, reference, stock.Disponible + 1));
                await lancement.AffecterStockAsync(cle, stock.Of, reference, q);
                var s = (await ArticleAsync()).Sources.Single(x => x.Of == stock.Of);
                Assert.Equal((q, true), (s.AffecteCommande, s.AffectationStock));
                await lancement.SupprimerAffectationAsync(cle, stock.Of, reference);
                Assert.Equal(2500, (await ArticleAsync()).ResteAAffecter);
            }

            // Suppression d'une commande lancée : son OF à ouvrir est gardé tant qu'il sert une autre commande, puis supprimé
            var supprimee = await CommandeAsync(500);
            var ofSupprime = await lancement.CreerOfAutomatiqueAsync(supprimee);
            crees.Add(ofSupprime);
            var partage = await CommandeAsync(300);
            await lancement.RattacherAsync(partage, ofSupprime, reference);
            IActionsCommande actions = new SaisieLignesService(Lignes, DroitsSimules.Base(new Utilisateur()), new Utilisateur(), production);
            await actions.SupprimerAsync(supprimee);
            Assert.Equal(EtatOf.AOuvrir, await production.EtatAsync(ofSupprime));
            await actions.SupprimerAsync(partage);
            Assert.Equal(EtatOf.Inconnu, await production.EtatAsync(ofSupprime));
        }
        finally
        {
            foreach (var cle in commandes)
            {
                await using (var cmd = new OdbcCommand("DELETE FROM NP11F.AB0020 WHERE RSOC = ? AND LADOSC = ? AND LACLDC = ?", cnx))
                {
                    cmd.Parameters.AddWithValue("s", BaseDeTest.Societe);
                    cmd.Parameters.AddWithValue("n", cle.Numero);
                    cmd.Parameters.AddWithValue("c", cle.Cle);
                    sortie.WriteLine($"{await cmd.ExecuteNonQueryAsync()} lien(s) AB0020 restant(s) supprimé(s)");
                }
                await NettoyerAsync(cnx, cle, client, article!.Value, adtcde);
            }
            foreach (var of in crees)
                await using (var cmd = new OdbcCommand("DELETE FROM NP11F.AB001T WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", cnx))
                {
                    cmd.Parameters.AddWithValue("s", BaseDeTest.Societe);
                    cmd.Parameters.AddWithValue("n", of.Numero);
                    cmd.Parameters.AddWithValue("c", of.Cle);
                    await cmd.ExecuteNonQueryAsync();
                }
        }
    }

    // Report de date en masse (NEG520 F19) : deux lignes à des dates différentes, seule celle à la date d'origine bouge
    [FactDb2Ecriture]
    public async Task Report_de_dates_en_masse()
    {
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        var article = await ArticleDuClientAsync(cnx);
        Assert.NotNull(article);
        var client = await ValeursAsync(cnx, "SELECT CDDTPC, CDDTDC, CDDDOS, CDDCLE FROM NP11F.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?",
            BaseDeTest.Societe, BaseDeTest.CompteGeneral, BaseDeTest.CompteClient);
        var adtcde = await ValeursAsync(cnx, "SELECT ADTCDE FROM NP11F.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?",
            BaseDeTest.Societe, article.Value.Article, article.Value.Indice);
        CleCommande? cle = null;
        try
        {
            var entete = new SaisieCommandesService(new SaisieCommandesDb2(BaseDeTest.Configuration), DroitsSimules.Base(new Utilisateur()), new Utilisateur());
            var e = await entete.PreparerAsync(new DebutCommande
            {
                CompteGeneral = BaseDeTest.CompteGeneral, CompteClient = BaseDeTest.CompteClient, TypeCommande = "4", Enseigne = "1",
            });
            (e.Designation1, e.DateLivraison, e.Interlocuteur, e.Fabricant) =
                ("TEST NETPRINT SAAS DATES - A SUPPRIMER", DateOnly.FromDateTime(DateTime.Today.AddDays(20)), "TEST SAAS", "LEN");
            cle = await entete.CreerAsync(e);
            var service = new SaisieLignesService(Lignes, DroitsSimules.Base(new Utilisateur()), new Utilisateur(), Production());
            var d1 = NextWorkingDay(DateOnly.FromDateTime(DateTime.Today.AddDays(15)));
            var d2 = NextWorkingDay(d1.AddDays(3));
            var d3 = NextWorkingDay(d2.AddDays(5));
            async Task<int> LigneAsync(DateOnly date)
            {
                var l = await service.NouvelleAsync(cle);
                (l.Article, l.Indice, l.Quantite, l.PrixBrut, l.PrixSaisi, l.AdresseSiege, l.DateLivraison) =
                    (article.Value.Article, article.Value.Indice, 1000, 49, true, true, date);
                l = await service.CompleterAsync(cle, l);
                l.AvertissementsAcceptes = [.. typeof(AvertissementsLigne).GetFields().Select(f => (string)f.GetValue(null)!)];
                return await service.EnregistrerAsync(cle, l);
            }
            var l1 = await LigneAsync(d1);
            var l2 = await LigneAsync(d2);
            IActionsCommande actions = service;

            // Dates obligatoires
            var ex = await Assert.ThrowsAsync<SaisieInvalideException>(() => actions.ReporterDatesAsync(cle, new(ZoneDate.Livraison, null, ZoneDate.Livraison, d3)));
            Assert.Equal(nameof(ReportDates.DateOrigine), Assert.Single(ex.Erreurs).Zone);

            // Livraison d1 → d3 : la ligne 1 seulement
            Assert.Equal(1, await actions.ReporterDatesAsync(cle, new(ZoneDate.Livraison, d1, ZoneDate.Livraison, d3)));
            Assert.Equal((d3, d2), ((await service.LireAsync(cle, l1))!.DateLivraison!.Value, (await service.LireAsync(cle, l2))!.DateLivraison!.Value));

            // Date confirmée posée sur la ligne 2, puis plus rien à la date d'origine
            Assert.Equal(1, await actions.ReporterDatesAsync(cle, new(ZoneDate.Livraison, d2, ZoneDate.Confirmee, d3)));
            var lue2 = (await service.LireAsync(cle, l2))!;
            Assert.Equal((d2, (DateOnly?)d3), (lue2.DateLivraison!.Value, lue2.DateConfirmee));
            Assert.Equal(0, await actions.ReporterDatesAsync(cle, new(ZoneDate.Livraison, d1, ZoneDate.Livraison, d3)));
        }
        finally
        {
            if (cle is not null) await NettoyerAsync(cnx, cle, client, article!.Value, adtcde);
        }
    }

    // Ligne d'après un devis (NEG520 F10) : devis du client, ligne pré-remplie « à la demande », enregistrée avec son devis
    [FactDb2Ecriture]
    public async Task Ligne_d_apres_un_devis_de_bout_en_bout()
    {
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        var article = await ArticleDuClientAsync(cnx);
        Assert.NotNull(article);
        var client = await ValeursAsync(cnx, "SELECT CDDTPC, CDDTDC, CDDDOS, CDDCLE FROM NP11F.AA0003 WHERE RSOC = ? AND RGEN = ? AND RCLI = ?",
            BaseDeTest.Societe, BaseDeTest.CompteGeneral, BaseDeTest.CompteClient);
        var adtcde = await ValeursAsync(cnx, "SELECT ADTCDE FROM NP11F.SPF010 WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?",
            BaseDeTest.Societe, article.Value.Article, article.Value.Indice);
        CleCommande? cle = null;
        try
        {
            var entete = new SaisieCommandesService(new SaisieCommandesDb2(BaseDeTest.Configuration), DroitsSimules.Base(new Utilisateur()), new Utilisateur());
            var e = await entete.PreparerAsync(new DebutCommande
            {
                CompteGeneral = BaseDeTest.CompteGeneral, CompteClient = BaseDeTest.CompteClient, TypeCommande = "4", Enseigne = "1",
            });
            (e.Designation1, e.DateLivraison, e.Interlocuteur, e.Fabricant) =
                ("TEST NETPRINT SAAS DEVIS - A SUPPRIMER", DateOnly.FromDateTime(DateTime.Today.AddDays(20)), "TEST SAAS", "LEN");
            cle = await entete.CreerAsync(e);
            var service = new SaisieLignesService(Lignes, DroitsSimules.Base(new Utilisateur()), new Utilisateur(), Production());

            // Devis du client : les plus récents d'abord, recherche par n°
            var devis = await service.DevisAReprendreAsync(cle, null);
            Assert.NotEmpty(devis.Lignes);
            Assert.True(devis.Lignes.Zip(devis.Lignes.Skip(1)).All(p => p.First.Devis.Numero >= p.Second.Devis.Numero));
            var choisi = devis.Lignes.FirstOrDefault(d => d.Unite == "LT" && d.Adresses <= 1 && d.Quantite > 0)
                ?? devis.Lignes.First(d => d.Adresses <= 1 && d.Quantite > 0);
            Assert.All((await service.DevisAReprendreAsync(cle, choisi.Devis.Numero.ToString())).Lignes, d => Assert.Equal(choisi.Devis.Numero, d.Devis.Numero));
            sortie.WriteLine($"Commande {cle.Libelle}, devis {choisi.Devis.Libelle} « {choisi.Designation} » {choisi.Quantite} {choisi.Unite} à {choisi.Prix}");
            await Assert.ThrowsAsync<NetPrint.Socle.RegleMetierException>(() => service.NouvelleDepuisDevisAsync(cle, new ReferenceDevis(99999, 9, 9)));

            var l = await service.NouvelleDepuisDevisAsync(cle, choisi.Devis);
            Assert.Equal((StatutsLigne.ALaDemande, choisi.Devis, choisi.Designation), (l.Statut, l.Devis, l.Designation));
            if (choisi.Unite == "LT") Assert.Equal(Math.Truncate(choisi.Prix * 1000 / choisi.Quantite * 100) / 100, l.PrixBrut);
            // Devis d'un autre client : refusé par le service (pas seulement absent de la liste)
            var autreClient = await ValeursAsync(cnx, """
                SELECT RDEV, RVERS, RHYPO FROM NP11F.D5000F WHERE RSOC = ? AND RCOUT = 'C' AND NOT (RGEN = ? AND RCLI = ?) FETCH FIRST 1 ROW ONLY
                """, BaseDeTest.Societe, BaseDeTest.CompteGeneral, BaseDeTest.CompteClient);
            var etranger = new ReferenceDevis(Convert.ToInt32(autreClient[0]), Convert.ToInt32(autreClient[1]), Convert.ToInt32(autreClient[2]));
            await Assert.ThrowsAsync<NetPrint.Socle.RegleMetierException>(() => service.NouvelleDepuisDevisAsync(cle, etranger));
            Assert.Empty(await service.AdressesDevisAsync(cle, etranger));
            sortie.WriteLine($"Ligne proposée : {l.Quantite} {l.Unite} à {l.PrixBrut}, cession {l.PrixCession}, adresse {l.NumeroAdresse}/{l.AdresseSiege}");

            // Un devis à plusieurs adresses demande le choix de l'une d'elles
            if (devis.Lignes.FirstOrDefault(d => d.Adresses > 1) is { } multiple)
            {
                await Assert.ThrowsAsync<NetPrint.Socle.RegleMetierException>(() => service.NouvelleDepuisDevisAsync(cle, multiple.Devis));
                var adresses = await service.AdressesDevisAsync(cle, multiple.Devis);
                var autre = await service.NouvelleDepuisDevisAsync(cle, multiple.Devis, adresses[^1]);
                Assert.Equal(adresses[^1].Quantite, autre.Quantite);
            }

            // Article saisi ensuite : désignation, unité et prix du devis gardés ; enregistrement avec le devis
            l.Article = article.Value.Article;
            l.Indice = article.Value.Indice;
            l.DateLivraison = NextWorkingDay(DateOnly.FromDateTime(DateTime.Today.AddDays(15)));
            var complete = await service.CompleterAsync(cle, l);
            Assert.Equal((l.Designation, l.Unite, l.PrixBrut), (complete.Designation, complete.Unite, complete.PrixBrut));
            complete.AvertissementsAcceptes = [.. typeof(AvertissementsLigne).GetFields().Select(f => (string)f.GetValue(null)!)];
            var numero = await service.EnregistrerAsync(cle, complete);
            var lue = (await service.LireAsync(cle, numero))!;
            Assert.Equal((choisi.Devis, StatutsLigne.ALaDemande, complete.PrixBrut, complete.Quantite), (lue.Devis, lue.Statut, lue.PrixBrut, lue.Quantite));

            // Modification par une saisie qui ignore le devis (Devis inconnu) : DNDEV / DNVERS / DNHYPO conservés
            lue.Commentaire1 = "MODIFIEE";
            lue.Devis = null;
            lue.AvertissementsAcceptes = complete.AvertissementsAcceptes;
            await service.EnregistrerAsync(cle, lue);
            Assert.Equal(choisi.Devis, (await service.LireAsync(cle, numero))!.Devis);
        }
        finally
        {
            if (cle is not null) await NettoyerAsync(cnx, cle, client, article!.Value, adtcde);
        }
    }

    private static NetPrint.Modules.Production.Services.InitialisationProductionService Production() => new(
        new NetPrint.Modules.Production.Donnees.DemandesOfDb2(BaseDeTest.Configuration),
        new NetPrint.Modules.Production.Donnees.ReferencesProductionDb2(BaseDeTest.Configuration), new Utilisateur(),
        Microsoft.Extensions.Logging.Abstractions.NullLogger<NetPrint.Modules.Production.Services.InitialisationProductionService>.Instance);

    // Article commandable du client d'essai ; avecStock : géré en stock, avec des lots en stock (de préférence).
    // 111484 et 111485 sont écartés : ModificationArticleTests les clôture, et cette classe tourne en même temps qu'elle
    // (une ligne de commande réserve l'article, ce qui interdit sa clôture).
    private static async Task<(string Article, string Indice)?> ArticleDuClientAsync(OdbcConnection cnx, bool avecStock = false)
    {
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"""
            SELECT a.AARTIC, a.AINDIC FROM NP11F.SPF010 a
            WHERE a.RSOC = ? AND a.ATYPEA = '2' AND a.ATYFAC = '1' AND a.AGEN = ? AND a.ACLI = ? AND a.AREMPL NOT IN ('C', 'O')
              AND a.AOPT4 <> 'O' AND a.AUNITE <> ' ' AND a.AARTIC NOT LIKE '999%' AND a.AARTIC NOT IN ('111484', '111485')
              AND NOT EXISTS (SELECT 1 FROM NP11F.SPFNOM n WHERE n.RSOC = a.RSOC AND n.AARTIC = a.AARTIC AND n.AINDIC = a.AINDIC)
              AND EXISTS (SELECT 1 FROM NP11F.AA00083 u WHERE u.RSOC = a.RSOC AND u.RTABLE = 'UV' AND u.RARG = a.AUNITE)
            {(avecStock ? "AND a.ASTK = 'O'" : "")}
            {(avecStock ? "ORDER BY (SELECT COUNT(*) FROM NP11F.AL00F p WHERE p.RSOC = a.RSOC AND p.PLREF = a.AARTIC AND p.PLIND = a.AINDIC AND p.PLQENT > 0) DESC, a.AARTIC" : "")}
            FETCH FIRST 1 ROW ONLY
            """;
        cmd.Parameters.AddWithValue("a", BaseDeTest.Societe);
        cmd.Parameters.AddWithValue("b", BaseDeTest.CompteGeneral);
        cmd.Parameters.AddWithValue("c", BaseDeTest.CompteClient);
        await using var rd = await cmd.ExecuteReaderAsync();
        return await rd.ReadAsync() ? (Convert.ToString(rd.GetValue(0))!.Trim(), Convert.ToString(rd.GetValue(1))!.Trim()) : null;
    }

    private static async Task<object[]> ValeursAsync(OdbcConnection cnx, string sql, params object[] valeurs)
    {
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.AddWithValue("p", v);
        await using var rd = await cmd.ExecuteReaderAsync();
        if (!await rd.ReadAsync()) return [];
        var r = new object[rd.FieldCount];
        rd.GetValues(r);
        return r;
    }

    private async Task NettoyerAsync(OdbcConnection cnx, CleCommande cle, object[] client, (string Article, string Indice) article, object[] adtcde)
    {
        async Task Executer(string sql, params object[] valeurs)
        {
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = sql;
            foreach (var v in valeurs) cmd.Parameters.AddWithValue("p", v);
            sortie.WriteLine($"{await cmd.ExecuteNonQueryAsync()} ligne(s) : {sql[..Math.Min(40, sql.Length)]}");
        }
        object[] k = [BaseDeTest.Societe, cle.Numero, cle.Cle];
        await Executer("DELETE FROM NP11F.NEG100T WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ?", k);
        await Executer("DELETE FROM NP11F.NEG100S WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ?", k);
        await Executer("DELETE FROM NP11F.NEG100 WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ?", k);
        await Executer("DELETE FROM NP11F.NEG100E WHERE RSOC = ? AND RDOSS = ? AND DNDCLE = ?", k);
        await Executer("DELETE FROM NP11F.DOS040 WHERE RSOC = ? AND RDOSS = ? AND HICLE = ?", k);
        await Executer("DELETE FROM NP11F.EVE200 WHERE RSOC = ? AND AMDOSS = ? AND AMDCLE = ?", k);
        await Executer("DELETE FROM NP11F.AB0016 WHERE RSOC = ? AND RDOSS = ? AND F16CLE = ?", k);
        await Executer("DELETE FROM NP11F.AB001FA WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", k);
        await Executer("DELETE FROM NP11F.AB001 WHERE RSOC = ? AND RDOSS = ? AND CCDCLE = ?", k);
        await Executer("UPDATE NP11F.AA0003 SET CDDTPC = ?, CDDTDC = ?, CDDDOS = ?, CDDCLE = ? WHERE RSOC = ? AND RGEN = ? AND RCLI = ?",
            client[0], client[1], client[2], client[3], BaseDeTest.Societe, BaseDeTest.CompteGeneral, BaseDeTest.CompteClient);
        if (adtcde.Length > 0)
            await Executer("UPDATE NP11F.SPF010 SET ADTCDE = ? WHERE RSOC = ? AND AARTIC = ? AND AINDIC = ?",
                adtcde[0], BaseDeTest.Societe, article.Article, article.Indice == "" ? " " : article.Indice);
        // Les lignes viennent d'être supprimées par SQL, sans passer par le service : le réservé de l'article est recalculé,
        // sinon il garde la quantité des lignes d'essai
        var positions = new List<(string Type, int Depot)>();
        await using (var cmd = cnx.CreateCommand())
        {
            cmd.CommandText = "SELECT PRTSTO, PRDEP FROM NP11F.AK00F WHERE RSOC = ? AND PRREF = ? AND PRIND = ?";
            foreach (var v in new object[] { BaseDeTest.Societe, article.Article, article.Indice == "" ? " " : article.Indice }) cmd.Parameters.AddWithValue("p", v);
            await using var rd = await cmd.ExecuteReaderAsync();
            while (await rd.ReadAsync()) positions.Add((Convert.ToString(rd.GetValue(0))!.Trim(), Convert.ToInt32(rd.GetValue(1))));
        }
        foreach (var (type, depot) in positions)
            await Lignes.RecalculerStockAsync(BaseDeTest.Societe, type, depot, article.Article, article.Indice, default);
    }
}
