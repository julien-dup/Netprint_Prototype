using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.Edi;

// Actions du tableau de bord EDI (lot 5) : Rafraîchir (règles du WinDev), lignes proposées, écritures sur NP11F
public class ActionsEdiTests
{
    // Faits d'une ligne sans anomalie : client, adresse (jours du lundi au vendredi), fournisseur, article actif
    private static FaitsRafraichissement Ok => new(true, (411100, 20), 3, [true, true, true, true, true, false], true,
        ("398688", "", "N"), false, false, false);

    // Ligne d'essai : appel « nouvelle commande », en attente, livraison le jeudi 02/04/2026
    private static LigneEdi L(string statut = "AT", string type = "1", string contrat = "C1") =>
        TableauBordEdiTests.Ligne(statut: statut, contrat: contrat) with { TypeMessage = type };

    [Fact]
    public void Rafraichir_sans_anomalie_remet_en_attente()
    {
        Assert.Equal(("AT", ""), RegleActionsEdi.Conclure(L("AN"), Ok));
        Assert.Equal(("AT", ""), RegleActionsEdi.Conclure(L("NR"), Ok));
    }

    [Fact]
    public void Anomalies_bloquantes_et_simples_avertissements_dans_l_ordre_du_WinDev()
    {
        // Jour non travaillé, jour non autorisé et réf. remplacée : texte seulement, le statut reste « en attente »
        Assert.Equal(("AT", "Jour non travaillé, Jour non autorisé, Réf remplacée"), RegleActionsEdi.Conclure(L(),
            Ok with { JourTravaille = false, JoursAutorises = [true, true, true, false, true, false], Article = ("398688", "", "O") }));
        // Dimanche : toujours non autorisé quand le client a des jours de livraison
        Assert.Equal("Jour non autorisé", RegleActionsEdi.Conclure(L() with { DateLivraison = new DateOnly(2026, 4, 5) }, Ok).Anomalie);
        Assert.Equal("", RegleActionsEdi.Conclure(L() with { DateLivraison = new DateOnly(2026, 4, 5) }, Ok with { JoursAutorises = null }).Anomalie);

        Assert.Equal(("AN", "Client non trouvé"), RegleActionsEdi.Conclure(L(), Ok with { Client = null, Adresse = null }));
        Assert.Equal(("AN", "Erreur adresse"), RegleActionsEdi.Conclure(L(), Ok with { Adresse = null }));
        Assert.Equal(("AN", "Erreur ref fournisseur"), RegleActionsEdi.Conclure(L(), Ok with { FournisseurConnu = false }));
        Assert.Equal(("AN", "Réf clôturée"), RegleActionsEdi.Conclure(L(), Ok with { Article = ("398688", "", "C") }));
    }

    [Fact]
    public void Reference_inconnue_nouvelle_reference_sauf_autre_anomalie()
    {
        Assert.Equal(("NR", ""), RegleActionsEdi.Conclure(L(), Ok with { Article = null }));
        Assert.Equal(("AN", "Client non trouvé"), RegleActionsEdi.Conclure(L(), Ok with { Article = null, Client = null, Adresse = null }));
        Assert.Equal("AN", RegleActionsEdi.Conclure(L(), Ok with { Article = null, JourTravaille = false }).Statut);
    }

    [Fact]
    public void Controles_de_l_appel_et_du_doublon()
    {
        Assert.Equal(("AN", "Appel non trouvé"), RegleActionsEdi.Conclure(L(type: "2"), Ok));
        Assert.Equal(("AT", ""), RegleActionsEdi.Conclure(L(type: "2"), Ok with { AppelExiste = true }));
        // Nouvelle commande déjà traitée : un appel au même n° non rattaché est un doublon ; en attente, non
        Assert.Equal(("AN", "Ligne de commande déjà créée"), RegleActionsEdi.Conclure(L("NC"), Ok with { AppelNonRattache = true, AppelExiste = true }));
        Assert.Equal(("AT", ""), RegleActionsEdi.Conclure(L("NC"), Ok with { AppelExiste = true }));
        Assert.Equal(("AT", ""), RegleActionsEdi.Conclure(L("AT"), Ok with { AppelNonRattache = true, AppelExiste = true }));
        // Commande ferme : pas de contrôle d'appel
        Assert.Equal(("AT", ""), RegleActionsEdi.Conclure(L(type: "2", contrat: ""), Ok));
        Assert.Equal(("AN", "Ligne de commande existe déjà dans le tableau de bord."), RegleActionsEdi.Conclure(L(), Ok with { Doublon = true }));
        Assert.Equal(("AT", ""), RegleActionsEdi.Conclure(L(type: "2"), Ok with { AppelExiste = true, Doublon = true }));
    }

    [Fact]
    public void Lignes_proposees_pour_chaque_action()
    {
        Assert.True(RegleActionsEdi.Rafraichissable(L("NC")));
        Assert.False(RegleActionsEdi.Rafraichissable(L("VA")));
        Assert.True(RegleActionsEdi.Transformable(L("AN", "2")));
        Assert.False(RegleActionsEdi.Transformable(L("AN", "1")));
        Assert.False(RegleActionsEdi.Transformable(L("VA", "2")));
        Assert.True(RegleActionsEdi.Supprimable(L("NR")));
        Assert.False(RegleActionsEdi.Supprimable(L("CO")));
        Assert.False(RegleActionsEdi.Supprimable(L("SU")));
    }

    // ---------- NP11F ----------

    private static ActionsEdiDb2 Donnees => new(BaseDeTest.Configuration);

    [FactDb2(Skip = "DONNÉES DB2 (03/12) : jeu d'essai de la base de test changé, test à revoir. Échec : Assert.Equal() Failure: Strings differ ")]
    public async Task Faits_relus_pour_une_ligne_Dior()
    {
        // Ligne 8361 : ORDCHG Dior, client 3013489010009, lieu 0002480379, fournisseur 100932, réf. 7424224887 = article 388443
        var f = await Donnees.FaitsAsync(BaseDeTest.Societe, TableauBordEdiTests.Ligne(8361) with { DateLivraison = new DateOnly(2023, 12, 7) }, default);
        Assert.Equal((411100, 20), f.Client);
        Assert.NotNull(f.Adresse);
        Assert.True(f.FournisseurConnu);
        Assert.Equal("388443", f.Article?.Article);
        Assert.NotNull(f.JourTravaille);
    }

    private const long Validee = 999_999_903, Modification = 999_999_904;

    [FactDb2Ecriture]
    public async Task Transformer_rafraichir_supprimer_et_changer_d_assistante()
    {
        await using var cnx = new OdbcConnection(BaseDeTest.Configuration.GetConnectionString("Db2"));
        await cnx.OpenAsync();
        const int s = BaseDeTest.Societe;
        try
        {
            await Nettoyer(cnx);
            // Version validée (type 1, VA) rattachée à une ligne NEG100 existante, puis une modification en anomalie
            var (dossier, cle, ligne) = await LigneNeg100(cnx);
            foreach (var (id, type, st) in new[] { (Validee, "1", "VA"), (Modification, "2", "AN") })
                await Executer(cnx, $"INSERT INTO NP11F.EDI100 (RSOC, ID, EDCOMMANDE, EDPOSTE, EDRFIMP, EDART, EDIND, EDTYPM, EDSTAT, EDIDENTC, EDINIT) VALUES ({s}, {id}, 'TSTACT', '00010', 'REFTSTACT', 'TSTART', '', '{type}', '{st}', 'TSTCLIENT', 'CD')");
            await Executer(cnx, $"INSERT INTO NP11F.EDI105 (RSOC, ID, LEDOSS, LEDCLE, LELIGC, LELIGAD) VALUES ({s}, {Validee}, {dossier}, '{cle}', {ligne}, 0)");
            var l = TableauBordEdiTests.Ligne(Modification, "AN") with { TypeMessage = "2", Commande = "TSTACT", Poste = "00010", Article = "TSTART", Indice = "" };

            // Transformer : type 1, en attente, lien de la version validée repris ; une seconde fois : refusé (déjà transformée)
            Assert.Equal(1, await Donnees.TransformerAsync(s, l, default));
            Assert.Equal(("1", "AT"), await TypeStatut(cnx, Modification));
            Assert.Equal(1, await Scalaire(cnx, $"SELECT COUNT(*) FROM NP11F.EDI105 WHERE RSOC = {s} AND ID = {Modification}"));
            Assert.Null(await Donnees.TransformerAsync(s, l, default));

            // Rafraîchir : client et article inconnus → anomalie ; refusé si le statut a changé entre-temps
            var at = l with { TypeMessage = "1", Statut = "AT" };
            // La version validée partage ses liens avec la ligne transformée : même commande, pas un doublon ; sans lien
            // commun, c'est une « nouvelle commande » reçue avant pour la même commande / poste : doublon
            Assert.Equal((dossier, cle, ligne), Assert.Single(await Donnees.LiensPartagesAsync(s, Modification, default)));
            Assert.False((await Donnees.FaitsAsync(s, at, default)).Doublon);
            Assert.Single(await Donnees.LiensPartagesAsync(s, Validee, default));
            await Executer(cnx, $"DELETE FROM NP11F.EDI105 WHERE RSOC = {s} AND ID = {Modification}");
            Assert.Empty(await Donnees.LiensPartagesAsync(s, Modification, default));
            var f = await Donnees.FaitsAsync(s, at, default);
            Assert.Null(f.Client);
            Assert.True(f.Doublon);
            // La ligne la plus ancienne n'est pas un doublon de la plus récente
            Assert.False((await Donnees.FaitsAsync(s, at with { Id = Validee }, default)).Doublon);
            var (statut, anomalie) = RegleActionsEdi.Conclure(at, f);
            Assert.True(await Donnees.RafraichirAsync(s, at, statut, anomalie, f, default));
            Assert.Equal(("1", "AN"), await TypeStatut(cnx, Modification));
            Assert.False(await Donnees.RafraichirAsync(s, at, statut, anomalie, f, default));

            // Assistante, puis suppression (statut SU, une seule fois)
            Assert.True(await Donnees.AssistanteExisteAsync("CD", default));
            Assert.False(await Donnees.AssistanteExisteAsync("ZZZ", default));
            await Donnees.ChangerAssistanteAsync(s, Modification, "ADR", default);
            Assert.Equal("ADR", await Texte(cnx, $"SELECT EDINIT FROM NP11F.EDI100 WHERE RSOC = {s} AND ID = {Modification}"));
            Assert.True(await Donnees.SupprimerAsync(s, Modification, default));
            Assert.Equal(("1", "SU"), await TypeStatut(cnx, Modification));
            Assert.False(await Donnees.SupprimerAsync(s, Modification, default));
            Assert.False(await Donnees.SupprimerAsync(s, Validee, default));   // validée : jamais supprimée
        }
        finally
        {
            await Nettoyer(cnx);
        }
    }

    private static async Task Nettoyer(OdbcConnection cnx)
    {
        await Executer(cnx, $"DELETE FROM NP11F.EDI105 WHERE RSOC = {BaseDeTest.Societe} AND ID IN ({Validee}, {Modification})");
        await Executer(cnx, $"DELETE FROM NP11F.EDI100 WHERE RSOC = {BaseDeTest.Societe} AND ID IN ({Validee}, {Modification})");
    }

    private static async Task<(int, string, int)> LigneNeg100(OdbcConnection cnx)
    {
        await using var cmd = new OdbcCommand($"SELECT RDOSS, DNDCLE, DNNLIG FROM NP11F.NEG100 WHERE RSOC = {BaseDeTest.Societe} AND DNQTEC > 0 FETCH FIRST 1 ROW ONLY", cnx);
        await using var rd = await cmd.ExecuteReaderAsync();
        Assert.True(await rd.ReadAsync());
        return (Convert.ToInt32(rd.GetValue(0)), Convert.ToString(rd.GetValue(1))!.Trim(), Convert.ToInt32(rd.GetValue(2)));
    }

    private static async Task<(string, string)> TypeStatut(OdbcConnection cnx, long id) =>
        ((await Texte(cnx, $"SELECT EDTYPM FROM NP11F.EDI100 WHERE RSOC = {BaseDeTest.Societe} AND ID = {id}")),
         (await Texte(cnx, $"SELECT EDSTAT FROM NP11F.EDI100 WHERE RSOC = {BaseDeTest.Societe} AND ID = {id}")));

    private static async Task<string> Texte(OdbcConnection cnx, string sql)
    {
        await using var cmd = new OdbcCommand(sql, cnx);
        return Convert.ToString(await cmd.ExecuteScalarAsync())!.Trim();
    }

    private static async Task<int> Scalaire(OdbcConnection cnx, string sql)
    {
        await using var cmd = new OdbcCommand(sql, cnx);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task Executer(OdbcConnection cnx, string sql)
    {
        await using var cmd = new OdbcCommand(sql, cnx);
        await cmd.ExecuteNonQueryAsync();
    }
}
