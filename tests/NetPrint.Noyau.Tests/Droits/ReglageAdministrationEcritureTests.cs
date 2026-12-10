using Microsoft.Extensions.Configuration;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Droits.Nouveau;

namespace NetPrint.Noyau.Tests.Droits;

// Écriture réelle d'un changement d'administration dans les tables DRT* de la base d'essai : à la demande
// (NETPRINT_TESTS_ECRITURE=1), et défaite à la fin. À lancer seul (filtre sur la classe) : pendant l'essai la reprise est
// fermée, et l'essai d'écriture de la reprise (SimulationRepriseTests) lancé en même temps serait refusé. Si le processus
// est tué au milieu, des restes d'essai demeurent et la reprise reste fermée : relancer ces essais (chacun commence par
// retirer ses restes : historique de l'auteur TESTSADM, service et utilisateur « Essai TESTSADM ») ; la portée et
// l'exception du premier essai, elles, ne s'effacent qu'en rejouant ensuite la reprise.
public class ReglageAdministrationEcritureTests
{
    // Un réglage d'administration écrit pour de bon (portée et exception d'un utilisateur sur une société), relu, tracé dans
    // l'historique, puis DÉFAIT : le réglage inverse est écrit et les lignes d'historique de l'essai sont retirées, pour que
    // la reprise reste rejouable sur la base d'essai. Ne touche que DRTPRE, DRTEXC et DRTHIS.
    [FactDb2Ecriture]
    public async Task Un_reglage_d_administration_est_ecrit_trace_puis_defait()
    {
        const string auteur = "TESTSADM";
        var Configuration = BaseDeTest.Configuration;
        var tables = new ModeleNouveauDb2(Configuration);
        var catalogue = new CatalogueDroits([]).Tous;                     // les droits du Noyau suffisent
        var bib = NetPrint.Socle.Donnees.BaseDb2.Bibliotheque(Configuration);

        async Task<int> ScalaireAsync(string sql)
        {
            await using var cnx = NetPrint.Socle.Donnees.BaseDb2.Connexion(Configuration);
            await cnx.OpenAsync();
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        async Task RetirerHistoriqueDeLEssaiAsync()
        {
            await using var cnx = NetPrint.Socle.Donnees.BaseDb2.Connexion(Configuration);
            await cnx.OpenAsync();
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = $"DELETE FROM {bib}.DRTHIS WHERE HACTION = 'M' AND HAUTEUR = '{auteur}'";
            await cmd.ExecuteNonQueryAsync();
        }

        await RetirerHistoriqueDeLEssaiAsync();                           // restes d'un essai interrompu
        var avant = await tables.LireAsync();
        var administreAvant = await tables.AdministreDepuisAsync();
        var dernier = await ScalaireAsync($"SELECT COALESCE(MAX(HID), 0) FROM {bib}.DRTHIS");
        // Un utilisateur à la portée par défaut, et un droit du catalogue sur lequel il n'a pas d'exception
        var presence = avant.Presences.First(p => p.Portee == PorteeReglee.ParDefaut);
        var (uid, soc) = (presence.Utilisateur, presence.Societe);
        ReglageSociete Reglage(ModeleNouveau m) => new(
            m.Presences.Single(p => p.Utilisateur == uid && p.Societe == soc).Portee,
            [.. m.Affectations.Where(a => a.Utilisateur == uid && a.Societe == soc).Select(a => new ServiceRegle(a.Service, a.Niveau))],
            [.. m.Exceptions.Where(e => e.Utilisateur == uid && e.Societe == soc).Select(e => new ExceptionReglee(e.Droit, e.EnPlus)).OrderBy(e => e.Droit, StringComparer.Ordinal)]);
        var initial = Reglage(avant);
        var droit = catalogue.First(d => initial.Exceptions.All(e => e.Droit != d.Code)).Code;
        var voulu = initial with { Portee = PorteeReglee.TousLesDossiers, Exceptions = [.. initial.Exceptions, new(droit, false)] };

        try
        {
            var ecrits = await tables.EcrireChangementsAsync(uid, soc, auteur, 0, m => AdministrationDroitsService.Appliquer(m, uid, soc, voulu, catalogue).Changements);

            Assert.Equal(2, ecrits);
            var relu = Reglage(await tables.LireAsync());
            Assert.Equal(PorteeReglee.TousLesDossiers, relu.Portee);
            Assert.Contains(new ExceptionReglee(droit, false), relu.Exceptions);
            Assert.Equal(initial.Services.Order(), relu.Services.Order());
            Assert.Equal(2, await ScalaireAsync(
                $"SELECT COUNT(*) FROM {bib}.DRTHIS WHERE HID > {dernier} AND HACTION = 'M' AND HAUTEUR = '{auteur}' AND HUID = {uid} AND HRSOC = {soc}"));
            Assert.NotNull(await tables.AdministreDepuisAsync());            // la reprise est fermée tant que ces lignes existent
            // Rien à enregistrer la seconde fois
            Assert.Equal(0, await tables.EcrireChangementsAsync(uid, soc, auteur, 0, m => AdministrationDroitsService.Appliquer(m, uid, soc, voulu, catalogue).Changements));
        }
        finally
        {
            // Même si la remise en place échoue, l'historique de l'essai est retiré : la reprise ne reste pas fermée
            try { await tables.EcrireChangementsAsync(uid, soc, auteur, 0, m => AdministrationDroitsService.Appliquer(m, uid, soc, initial, catalogue).Changements); }
            finally { await RetirerHistoriqueDeLEssaiAsync(); }
        }

        var remis = Reglage(await tables.LireAsync());
        Assert.Equal(initial.Portee, remis.Portee);
        Assert.Equal(initial.Exceptions, remis.Exceptions);
        Assert.Equal(administreAvant, await tables.AdministreDepuisAsync());
    }

    // Un service créé, réglé (nom, portefeuille, droits par niveau), relu, tracé, puis RETIRÉ avec son historique.
    // Ne touche que DRTSRV, DRTSRD et DRTHIS, et seulement le service de l'essai.
    [FactDb2Ecriture]
    public async Task Un_service_est_cree_regle_trace_puis_retire()
    {
        const string auteur = "TESTSADM";
        const string nom = "Essai TESTSADM (à retirer)";
        var configuration = BaseDeTest.Configuration;
        var tables = new ModeleNouveauDb2(configuration);
        var catalogue = new CatalogueDroits([]).Tous;
        var bib = NetPrint.Socle.Donnees.BaseDb2.Bibliotheque(configuration);

        async Task<int> SqlAsync(string sql, bool scalaire, params object[] valeurs)
        {
            await using var cnx = NetPrint.Socle.Donnees.BaseDb2.Connexion(configuration);
            await cnx.OpenAsync();
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = sql;
            foreach (var v in valeurs) cmd.Parameters.Add(new System.Data.Odbc.OdbcParameter { Value = v });
            return scalaire ? Convert.ToInt32(await cmd.ExecuteScalarAsync()) : await cmd.ExecuteNonQueryAsync();
        }
        async Task NettoyerAsync()
        {
            // Les droits du service suivent sa suppression (ON DELETE CASCADE) ; il n'a aucun membre
            await SqlAsync($"DELETE FROM {bib}.DRTSRV WHERE SNOM LIKE ? AND SORIG IS NULL", false, "Essai TESTSADM%");
            await SqlAsync($"DELETE FROM {bib}.DRTHIS WHERE HACTION = 'M' AND HAUTEUR = ?", false, auteur);
        }

        await NettoyerAsync();                                             // restes d'un essai interrompu
        var administreAvant = await tables.AdministreDepuisAsync();
        var servicesAvant = (await tables.LireAsync()).Services.Count;
        try
        {
            var sid = await tables.CreerServiceAsync(nom, auteur, 0, _ => { });
            var cree = (await tables.LireAsync()).Services.Single(s => s.Id == sid);
            Assert.Equal((nom, false, ""), (cree.Nom, cree.MembresLimites, cree.Origine));

            var (premier, second) = (catalogue[0].Code, catalogue[1].Code);
            var voulu = new ReglageService(nom + " 2", true, [new(premier, NiveauService.Membre), new(second, NiveauService.Direction)]);
            Assert.Equal(4, await tables.EcrireChangementsServiceAsync(sid, auteur, 0, m => AdministrationDroitsService.AppliquerService(m, sid, voulu, catalogue).Changements));
            // Puis le seuil d'un droit changé et l'autre retiré
            var ensuite = voulu with { Droits = [new(premier, NiveauService.ChefDeService)] };
            Assert.Equal(2, await tables.EcrireChangementsServiceAsync(sid, auteur, 0, m => AdministrationDroitsService.AppliquerService(m, sid, ensuite, catalogue).Changements));

            var relu = await tables.LireAsync();
            var service = relu.Services.Single(s => s.Id == sid);
            Assert.Equal((nom + " 2", true), (service.Nom, service.MembresLimites));
            Assert.Equal([new DroitDeService(sid, premier, NiveauService.ChefDeService)], relu.DroitsDeService.Where(d => d.Service == sid));
            Assert.Equal(7, await SqlAsync($"SELECT COUNT(*) FROM {bib}.DRTHIS WHERE HACTION = 'M' AND HAUTEUR = ? AND HSID = ?", true, auteur, sid));   // création + 6 changements
            Assert.Equal(0, await tables.EcrireChangementsServiceAsync(sid, auteur, 0, m => AdministrationDroitsService.AppliquerService(m, sid, ensuite, catalogue).Changements));
        }
        finally
        {
            await NettoyerAsync();
        }

        Assert.Equal(servicesAvant, (await tables.LireAsync()).Services.Count);
        Assert.Equal(administreAvant, await tables.AdministreDepuisAsync());
    }

    // Un utilisateur créé, ajouté à une société, réglé (code, représentant, identité), désactivé, retiré de la société,
    // relu et tracé à chaque pas, puis RETIRÉ avec son historique. Ne touche que l'utilisateur de l'essai.
    [FactDb2Ecriture]
    public async Task Un_utilisateur_est_cree_regle_desactive_trace_puis_retire()
    {
        const string auteur = "TESTSADM";
        const string nom = "Essai TESTSADM (à retirer)";
        const string code = "ZZTESTADM";
        var configuration = BaseDeTest.Configuration;
        var tables = new ModeleNouveauDb2(configuration);
        var catalogue = new CatalogueDroits([]).Tous;
        var bib = NetPrint.Socle.Donnees.BaseDb2.Bibliotheque(configuration);

        async Task<int> SqlAsync(string sql, bool scalaire, params object[] valeurs)
        {
            await using var cnx = NetPrint.Socle.Donnees.BaseDb2.Connexion(configuration);
            await cnx.OpenAsync();
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = sql;
            foreach (var v in valeurs) cmd.Parameters.Add(new System.Data.Odbc.OdbcParameter { Value = v });
            return scalaire ? Convert.ToInt32(await cmd.ExecuteScalarAsync()) : await cmd.ExecuteNonQueryAsync();
        }
        async Task NettoyerAsync()
        {
            // Présence, affectations et exceptions suivent la suppression de l'utilisateur (ON DELETE CASCADE)
            await SqlAsync($"DELETE FROM {bib}.DRTUTI WHERE UNOM LIKE ? AND UORIG IS NULL", false, "Essai TESTSADM%");
            await SqlAsync($"DELETE FROM {bib}.DRTHIS WHERE HACTION = 'M' AND HAUTEUR = ?", false, auteur);
        }

        await NettoyerAsync();                                             // restes d'un essai interrompu
        var avant = await tables.LireAsync();
        var administreAvant = await tables.AdministreDepuisAsync();
        var societe = avant.Presences.Select(p => p.Societe).First();
        try
        {
            var uid = await tables.CreerUtilisateurAsync(new IdentiteUtilisateur(nom, "ZZ", false, "", ""), auteur, 0, _ => { });
            var cree = (await tables.LireAsync()).Utilisateurs.Single(u => u.Id == uid);
            Assert.Equal((nom, true, "", "ZZ"), (cree.Nom, cree.Actif, cree.Origine, cree.Initiales));

            // Ajouté à une société, avec un représentant
            Assert.Equal(1, await tables.EcrireChangementsAsync(uid, societe, auteur, 0, m => AdministrationDroitsService.AjouterSociete(m, uid, societe, code, 7).Changements));
            Assert.Equal(new PresenceSociete(uid, societe, code, 7), (await tables.LireAsync()).Presences.Single(p => p.Utilisateur == uid));

            // Code changé, représentant retiré, une exception donnée
            var droit = catalogue[0].Code;
            var voulu = new ReglageSociete(PorteeReglee.ParDefaut, [], [new(droit, true)], code + "2", new(null));
            Assert.Equal(3, await tables.EcrireChangementsAsync(uid, societe, auteur, 0, m => AdministrationDroitsService.Appliquer(m, uid, societe, voulu, catalogue).Changements));
            var regle = await tables.LireAsync();
            Assert.Equal(new PresenceSociete(uid, societe, code + "2", null), regle.Presences.Single(p => p.Utilisateur == uid));
            Assert.True(new SourceDroitsNouvelle(regle).Peut(societe, code + "2", droit));

            // Identité modifiée et désactivation
            var identite = AdministrationDroitsService.Identite(regle.Utilisateurs.Single(u => u.Id == uid)) with { Nom = nom + " 2", Fabricant = true, Mel = "essai@exemple.fr", Actif = false };
            Assert.Equal(4, await tables.EcrireChangementsUtilisateurAsync(uid, auteur, 0, m => AdministrationDroitsService.AppliquerIdentite(m, uid, identite).Changements));
            var desactive = await tables.LireAsync();
            var u2 = desactive.Utilisateurs.Single(u => u.Id == uid);
            Assert.Equal((nom + " 2", false, true, "essai@exemple.fr"), (u2.Nom, u2.Actif, u2.Fabricant, u2.Mel));
            Assert.False(new SourceDroitsNouvelle(desactive).Peut(societe, code + "2", droit));

            // Retiré de la société : présence et exception parties
            Assert.Equal(1, await tables.EcrireChangementsAsync(uid, societe, auteur, 0, m => AdministrationDroitsService.RetirerSociete(m, uid, societe).Changements));
            var retire = await tables.LireAsync();
            Assert.DoesNotContain(retire.Presences, p => p.Utilisateur == uid);
            Assert.DoesNotContain(retire.Exceptions, e => e.Utilisateur == uid);
            Assert.Equal(10, await SqlAsync($"SELECT COUNT(*) FROM {bib}.DRTHIS WHERE HACTION = 'M' AND HAUTEUR = ? AND HUID = ?", true, auteur, uid));   // création + 9 changements
        }
        finally
        {
            await NettoyerAsync();
        }

        var apres = await tables.LireAsync();
        Assert.Equal(avant.Utilisateurs.Count, apres.Utilisateurs.Count);
        Assert.Equal(avant.Presences.Count, apres.Presences.Count);
        Assert.Equal(administreAvant, await tables.AdministreDepuisAsync());
    }

    // Les droits d'un utilisateur repris copiés sur un utilisateur créé pour l'essai : une seule transaction sur toutes ses
    // sociétés, relue et tracée société par société, puis l'utilisateur d'essai est RETIRÉ avec son historique.
    [FactDb2Ecriture]
    public async Task Les_droits_sont_copies_sur_un_utilisateur_d_essai_puis_retires()
    {
        const string auteur = "TESTSADM";
        const string nom = "Essai TESTSADM copie (à retirer)";
        const string code = "ZZTESTCOP";
        var configuration = BaseDeTest.Configuration;
        var tables = new ModeleNouveauDb2(configuration);
        var catalogue = new CatalogueDroits([]).Tous;
        var bib = NetPrint.Socle.Donnees.BaseDb2.Bibliotheque(configuration);

        async Task<int> SqlAsync(string sql, bool scalaire, params object[] valeurs)
        {
            await using var cnx = NetPrint.Socle.Donnees.BaseDb2.Connexion(configuration);
            await cnx.OpenAsync();
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = sql;
            foreach (var v in valeurs) cmd.Parameters.Add(new System.Data.Odbc.OdbcParameter { Value = v });
            return scalaire ? Convert.ToInt32(await cmd.ExecuteScalarAsync()) : await cmd.ExecuteNonQueryAsync();
        }
        async Task NettoyerAsync()
        {
            await SqlAsync($"DELETE FROM {bib}.DRTUTI WHERE UNOM LIKE ? AND UORIG IS NULL", false, "Essai TESTSADM%");
            await SqlAsync($"DELETE FROM {bib}.DRTHIS WHERE HACTION = 'M' AND HAUTEUR = ?", false, auteur);
        }

        await NettoyerAsync();
        var avant = await tables.LireAsync();
        var administreAvant = await tables.AdministreDepuisAsync();
        // La source : l'utilisateur repris qui a le plus de sociétés
        var source = avant.Presences.GroupBy(p => p.Utilisateur).OrderByDescending(g => g.Count()).First().Key;
        var societes = avant.Presences.Where(p => p.Utilisateur == source).Select(p => p.Societe).Order().ToList();
        try
        {
            var uid = await tables.CreerUtilisateurAsync(new IdentiteUtilisateur(nom, "", false, "", ""), auteur, 0, _ => { });
            var ecrits = await tables.EcrireChangementsUtilisateurAsync(uid, auteur, 0, m => AdministrationDroitsService.CopierDroits(m, uid, source, code, null, catalogue).Changements);

            var relu = await tables.LireAsync();
            Assert.Equal(societes, relu.Presences.Where(p => p.Utilisateur == uid).Select(p => p.Societe).Order());
            Assert.All(relu.Presences.Where(p => p.Utilisateur == uid), p => Assert.Equal((code, (int?)null), (p.Code, p.Representant)));
            Assert.Equal(relu.Affectations.Where(a => a.Utilisateur == source).Select(a => (a.Societe, a.Service, a.Niveau)).Order(),
                relu.Affectations.Where(a => a.Utilisateur == uid).Select(a => (a.Societe, a.Service, a.Niveau)).Order());
            // Mêmes réponses que la source, société par société, pour les droits du catalogue de l'essai
            var s = new SourceDroitsNouvelle(relu);
            foreach (var p in relu.Presences.Where(p => p.Utilisateur == source))
                foreach (var d in catalogue)
                    Assert.Equal(s.Peut(p.Societe, p.Code, d.Code), s.Peut(p.Societe, code, d.Code));
            // Une ligne d'historique par changement, chacune avec sa société
            Assert.Equal(ecrits, await SqlAsync($"SELECT COUNT(*) FROM {bib}.DRTHIS WHERE HACTION = 'M' AND HAUTEUR = ? AND HUID = ? AND HRSOC IS NOT NULL", true, auteur, uid));
            Assert.Equal(societes.Count, await SqlAsync($"SELECT COUNT(DISTINCT HRSOC) FROM {bib}.DRTHIS WHERE HACTION = 'M' AND HAUTEUR = ? AND HUID = ?", true, auteur, uid));
            Assert.Equal(0, await tables.EcrireChangementsUtilisateurAsync(uid, auteur, 0, m => AdministrationDroitsService.CopierDroits(m, uid, source, code, null, catalogue).Changements));
        }
        finally
        {
            await NettoyerAsync();
        }

        var apres = await tables.LireAsync();
        Assert.Equal((avant.Utilisateurs.Count, avant.Presences.Count, avant.Affectations.Count, avant.Exceptions.Count),
            (apres.Utilisateurs.Count, apres.Presences.Count, apres.Affectations.Count, apres.Exceptions.Count));
        Assert.Equal(administreAvant, await tables.AdministreDepuisAsync());
    }

    // Un service créé, copié (mêmes droits, même option, aucun membre), la copie donnée à un utilisateur d'essai puis
    // SUPPRIMÉE en réaffectant son membre au premier service, lui-même supprimé ensuite avec son affectation ; tout est
    // tracé ; le service et l'utilisateur de l'essai sont retirés avec leur historique.
    [FactDb2Ecriture]
    public async Task Un_service_est_duplique_puis_supprime_avec_ses_membres()
    {
        const string auteur = "TESTSADM";
        const string nom = "Essai TESTSADM (à retirer)";
        const string code = "ZZTESTSRV";
        var configuration = BaseDeTest.Configuration;
        var tables = new ModeleNouveauDb2(configuration);
        var catalogue = new CatalogueDroits([]).Tous;
        var bib = NetPrint.Socle.Donnees.BaseDb2.Bibliotheque(configuration);

        async Task<int> SqlAsync(string sql, bool scalaire, params object[] valeurs)
        {
            await using var cnx = NetPrint.Socle.Donnees.BaseDb2.Connexion(configuration);
            await cnx.OpenAsync();
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = sql;
            foreach (var v in valeurs) cmd.Parameters.Add(new System.Data.Odbc.OdbcParameter { Value = v });
            return scalaire ? Convert.ToInt32(await cmd.ExecuteScalarAsync()) : await cmd.ExecuteNonQueryAsync();
        }
        async Task NettoyerAsync()
        {
            // L'utilisateur d'abord : ses affectations partent avec lui, et un service qui a des membres ne se supprime pas
            await SqlAsync($"DELETE FROM {bib}.DRTUTI WHERE UNOM LIKE ? AND UORIG IS NULL", false, "Essai TESTSADM%");
            await SqlAsync($"DELETE FROM {bib}.DRTSRV WHERE SNOM LIKE ? AND SORIG IS NULL", false, "Essai TESTSADM%");
            await SqlAsync($"DELETE FROM {bib}.DRTHIS WHERE HACTION = 'M' AND HAUTEUR = ?", false, auteur);
        }

        await NettoyerAsync();
        var avant = await tables.LireAsync();
        var administreAvant = await tables.AdministreDepuisAsync();
        var societe = avant.Presences.Select(p => p.Societe).Order().First();
        try
        {
            var sid = await tables.CreerServiceAsync(nom, auteur, 0, _ => { });
            var (premier, second) = (catalogue[0].Code, catalogue[1].Code);
            var regle = new ReglageService(nom, true, [new(premier, NiveauService.Membre), new(second, NiveauService.Direction)]);
            await tables.EcrireChangementsServiceAsync(sid, auteur, 0, m => AdministrationDroitsService.AppliquerService(m, sid, regle, catalogue).Changements);

            var copie = await tables.CreerServiceAsync(auteur, 0, m => AdministrationDroitsService.Dupliquer(m, sid, nom + " copie", catalogue));
            var relu = await tables.LireAsync();
            var cree = relu.Services.Single(s => s.Id == copie);
            Assert.Equal((nom + " copie", true, ""), (cree.Nom, cree.MembresLimites, cree.Origine));
            Assert.Equal(relu.DroitsDeService.Where(d => d.Service == sid).Select(d => (d.Droit, d.Niveau)).Order(),
                relu.DroitsDeService.Where(d => d.Service == copie).Select(d => (d.Droit, d.Niveau)).Order());
            Assert.Empty(relu.Affectations.Where(a => a.Service == copie));
            Assert.Equal(1, await SqlAsync($"SELECT COUNT(*) FROM {bib}.DRTHIS WHERE HACTION = 'M' AND HAUTEUR = ? AND HSID = ? AND HAPRES LIKE ?", true,
                auteur, copie, $"%copie de {nom}%{premier}%"));
            // Le même nom ne se donne pas deux fois
            await Assert.ThrowsAsync<NetPrint.Socle.RegleMetierException>(
                () => tables.CreerServiceAsync(auteur, 0, m => AdministrationDroitsService.Dupliquer(m, sid, nom + " copie", catalogue)));

            // Un utilisateur d'essai, membre de la copie sur une société
            var uid = await tables.CreerUtilisateurAsync(new IdentiteUtilisateur(nom, "", false, "", ""), auteur, 0, _ => { });
            await tables.EcrireChangementsAsync(uid, societe, auteur, 0, m => AdministrationDroitsService.AjouterSociete(m, uid, societe, code, null).Changements);
            var membre = new ReglageSociete(PorteeReglee.ParDefaut, [new(copie, NiveauService.ChefDeService)], []);
            await tables.EcrireChangementsAsync(uid, societe, auteur, 0, m => AdministrationDroitsService.Appliquer(m, uid, societe, membre, catalogue).Changements);
            Assert.True(new SourceDroitsNouvelle(await tables.LireAsync()).Peut(societe, code, premier));

            // Un contrôle qui refuse n'écrit rien
            await Assert.ThrowsAsync<NetPrint.Socle.RegleMetierException>(
                () => tables.SupprimerServiceAsync(copie, null, auteur, 0, _ => throw new NetPrint.Socle.RegleMetierException("refus de l'essai")));
            Assert.Contains((await tables.LireAsync()).Services, s => s.Id == copie);

            // La copie supprimée, son membre réaffecté au premier service : même niveau, il garde ses droits
            Assert.Equal(1, await tables.SupprimerServiceAsync(copie, sid, auteur, 0, m => AdministrationDroitsService.Deplacer(m, copie, sid)));
            relu = await tables.LireAsync();
            Assert.DoesNotContain(relu.Services, s => s.Id == copie);
            Assert.Empty(relu.DroitsDeService.Where(d => d.Service == copie));
            Assert.Equal([new Affectation(uid, societe, sid, NiveauService.ChefDeService)], relu.Affectations.Where(a => a.Utilisateur == uid));
            Assert.Empty(relu.Erreurs());
            Assert.True(new SourceDroitsNouvelle(relu).Peut(societe, code, premier));
            // La réaffectation est tracée sur l'utilisateur et sa société (sous le service qui reste), la suppression sur le service
            Assert.Equal(1, await SqlAsync(
                $"SELECT COUNT(*) FROM {bib}.DRTHIS WHERE HACTION = 'M' AND HAUTEUR = ? AND HSID = ? AND HUID = ? AND HRSOC = ? AND HAPRES LIKE ?", true,
                auteur, sid, uid, societe, "service supprimé, réaffecté au service %(chef de service)"));
            Assert.Equal(1, await SqlAsync(
                $"SELECT COUNT(*) FROM {bib}.DRTHIS WHERE HACTION = 'M' AND HAUTEUR = ? AND HSID = ? AND HSUJET = 'Service supprimé' AND HAVANT LIKE ?", true,
                auteur, copie, $"%1 affectation(s) réaffectée(s) au service {nom}%{premier}%"));

            // Le premier service supprimé sans réaffecter : son membre perd ses droits
            Assert.Equal(1, await tables.SupprimerServiceAsync(sid, null, auteur, 0, m => AdministrationDroitsService.Deplacer(m, sid, null)));
            relu = await tables.LireAsync();
            Assert.Empty(relu.Affectations.Where(a => a.Utilisateur == uid));
            Assert.Empty(relu.Erreurs());
            Assert.False(new SourceDroitsNouvelle(relu).Peut(societe, code, premier));
            Assert.Equal(1, await SqlAsync(
                $"SELECT COUNT(*) FROM {bib}.DRTHIS WHERE HACTION = 'M' AND HAUTEUR = ? AND HSID = ? AND HUID = ? AND HRSOC = ? AND HAPRES = 'service supprimé'", true,
                auteur, sid, uid, societe));
        }
        finally
        {
            await NettoyerAsync();
        }

        var apres = await tables.LireAsync();
        Assert.Equal((avant.Utilisateurs.Count, avant.Presences.Count, avant.Services.Count, avant.DroitsDeService.Count, avant.Affectations.Count),
            (apres.Utilisateurs.Count, apres.Presences.Count, apres.Services.Count, apres.DroitsDeService.Count, apres.Affectations.Count));
        Assert.Equal(administreAvant, await tables.AdministreDepuisAsync());
    }

    // Droits résultants publiés pour le serveur MCP (table DRTRES) : chaque écriture d'administration les recalcule dans sa
    // transaction. Données d'essai seulement (service, utilisateur et code d'essai), retirées à la fin.
    [FactDb2Ecriture]
    public async Task Les_droits_MCP_publies_suivent_chaque_changement()
    {
        const string auteur = "TESTSMCP";
        const string nom = "Essai TESTSMCP (à retirer)";
        const string code = "ZZTESTMCP";
        var configuration = BaseDeTest.Configuration;
        // La publication ne se fait qu'en position « Nouveau » de Droits:Modele ; en position « Ancien », la table est tenue vide
        var tables = new ModeleNouveauDb2(new ConfigurationBuilder().AddConfiguration(configuration)
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Droits:Modele"] = "Nouveau" }).Build());
        // Position forcée : le réglage du poste (user-secrets) peut valoir « Nouveau »
        var tablesEnAncien = new ModeleNouveauDb2(new ConfigurationBuilder().AddConfiguration(configuration)
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Droits:Modele"] = "Ancien" }).Build());
        var catalogue = new CatalogueDroits([]).Tous;
        var bib = NetPrint.Socle.Donnees.BaseDb2.Bibliotheque(configuration);

        async Task SqlAsync(string sql, params object[] valeurs)
        {
            await using var cnx = NetPrint.Socle.Donnees.BaseDb2.Connexion(configuration);
            await cnx.OpenAsync();
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = sql;
            foreach (var v in valeurs) cmd.Parameters.Add(new System.Data.Odbc.OdbcParameter { Value = v });
            await cmd.ExecuteNonQueryAsync();
        }
        async Task NettoyerAsync()
        {
            await SqlAsync($"DELETE FROM {bib}.DRTUTI WHERE UNOM LIKE ? AND UORIG IS NULL", "Essai TESTSMCP%");
            await SqlAsync($"DELETE FROM {bib}.DRTSRV WHERE SNOM LIKE ? AND SORIG IS NULL", "Essai TESTSMCP%");
            await SqlAsync($"DELETE FROM {bib}.DRTHIS WHERE HACTION = 'M' AND HAUTEUR = ?", auteur);
        }

        await NettoyerAsync();
        var avant = await tables.LireAsync();
        var publiesAvant = await tables.LireDroitsResultantsAsync();
        var societe = avant.Presences.Select(p => p.Societe).Order().First();
        try
        {
            // Un service d'essai : lecture des devis pour ses membres, écriture à partir de la direction
            var sid = await tables.CreerServiceAsync(nom, auteur, 0, _ => { });
            var regle = new ReglageService(nom, false, [new(DroitsMcp.DevisLire, NiveauService.Membre), new(DroitsMcp.DevisEcrire, NiveauService.Direction)]);
            await tables.EcrireChangementsServiceAsync(sid, auteur, 0, m => AdministrationDroitsService.AppliquerService(m, sid, regle, catalogue).Changements);
            Assert.Equal(publiesAvant.Order(), (await tables.LireDroitsResultantsAsync()).Order());   // personne n'en est membre

            // Un utilisateur d'essai, simple membre : la lecture seule est publiée
            var uid = await tables.CreerUtilisateurAsync(new IdentiteUtilisateur(nom, "", false, "", ""), auteur, 0, _ => { });
            await tables.EcrireChangementsAsync(uid, societe, auteur, 0, m => AdministrationDroitsService.AjouterSociete(m, uid, societe, code, null).Changements);
            async Task<IEnumerable<string>> PubliesAsync() =>
                (await tables.LireDroitsResultantsAsync()).Where(l => l.Utilisateur == uid).Select(l => $"{l.Societe}/{l.Droit}").Order();
            Assert.Empty(await PubliesAsync());
            var membre = new ReglageSociete(PorteeReglee.ParDefaut, [new(sid, NiveauService.Membre)], []);
            await tables.EcrireChangementsAsync(uid, societe, auteur, 0, m => AdministrationDroitsService.Appliquer(m, uid, societe, membre, catalogue).Changements);
            Assert.Equal([$"{societe}/{DroitsMcp.DevisLire}"], await PubliesAsync());

            // Direction : l'écriture s'ajoute
            var direction = new ReglageSociete(PorteeReglee.ParDefaut, [new(sid, NiveauService.Direction)], []);
            await tables.EcrireChangementsAsync(uid, societe, auteur, 0, m => AdministrationDroitsService.Appliquer(m, uid, societe, direction, catalogue).Changements);
            Assert.Equal([$"{societe}/{DroitsMcp.DevisEcrire}", $"{societe}/{DroitsMcp.DevisLire}"], await PubliesAsync());

            // Une écriture faite en position « Ancien » vide la table : rien ne s'applique avant la bascule
            var chef = new ReglageSociete(PorteeReglee.ParDefaut, [new(sid, NiveauService.ChefDeService)], []);
            await tablesEnAncien.EcrireChangementsAsync(uid, societe, auteur, 0, m => AdministrationDroitsService.Appliquer(m, uid, societe, chef, catalogue).Changements);
            Assert.Empty(await tables.LireDroitsResultantsAsync());
            await tables.EcrireChangementsAsync(uid, societe, auteur, 0, m => AdministrationDroitsService.Appliquer(m, uid, societe, direction, catalogue).Changements);
            Assert.Equal([$"{societe}/{DroitsMcp.DevisEcrire}", $"{societe}/{DroitsMcp.DevisLire}"], await PubliesAsync());

            // Une exception en moins retire la lecture ; un droit hors MCP n'est jamais publié
            var sansLecture = new ReglageSociete(PorteeReglee.ParDefaut, [new(sid, NiveauService.Direction)],
                [new(DroitsMcp.DevisLire, false), new(DroitsNoyau.ModifierArticles, true)]);
            await tables.EcrireChangementsAsync(uid, societe, auteur, 0, m => AdministrationDroitsService.Appliquer(m, uid, societe, sansLecture, catalogue).Changements);
            Assert.Equal([$"{societe}/{DroitsMcp.DevisEcrire}"], await PubliesAsync());

            // La table publiée est exactement le calcul du modèle relu
            var relu = await tables.LireAsync();
            Assert.Equal(new SourceDroitsNouvelle(relu).Resultants(DroitsMcp.Publies).Order(), (await tables.LireDroitsResultantsAsync()).Order());

            // Le service supprimé sans réaffecter : plus rien de publié pour lui (l'exception en moins ne donne rien)
            await tables.SupprimerServiceAsync(sid, null, auteur, 0, m => AdministrationDroitsService.Deplacer(m, sid, null));
            Assert.Empty(await PubliesAsync());
        }
        finally
        {
            await NettoyerAsync();
        }

        Assert.Equal(publiesAvant.Order(), (await tables.LireDroitsResultantsAsync()).Order());
    }
}
