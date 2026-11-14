using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P7e : fiche de composition (AFC010)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class FicheCompositionTests
{
    [Fact]
    public void Controles_de_la_fiche()
    {
        var s = new SaisieFicheComposition { CompteGeneral = 411100, Statut = "", FicheReference = 77, Observation = [new string('x', 41)] };
        Assert.Equal(["Client", "Statut", "FicheReference", "Observation"],
            FicheCompositionService.Controler(FicheCompositionService.Normaliser(s), new ReferencesFiche(true, true, false)).Select(e => e.Zone));
        var bonne = new SaisieFicheComposition { CompteGeneral = 411100, CompteClient = 20, Statut = "a1" };
        Assert.Equal("A1", FicheCompositionService.Normaliser(bonne).Statut);
        Assert.Empty(FicheCompositionService.Controler(FicheCompositionService.Normaliser(bonne), new ReferencesFiche(true, true, true)));
        Assert.Equal(["Client", "Statut"], FicheCompositionService.Controler(FicheCompositionService.Normaliser(bonne), new ReferencesFiche(false, false, true))
            .Select(e => e.Zone));
    }

    [Fact]
    public void Fiche_pas_sa_propre_reference()
    {
        var s = new SaisieFicheComposition { CompteGeneral = 411100, CompteClient = 20, Statut = "A1", FicheReference = 1234 };
        Assert.Equal(["FicheReference"], FicheCompositionService.Controler(s, new ReferencesFiche(true, true, true), 1234).Select(e => e.Zone));
    }

    [Fact]
    public void Noms_de_ctp_proposes()
    {
        Assert.Equal(("001234_48040A_R", "001234_48040A_V"), FicheCompositionService.NomsCtp(1234, 48040, "A"));
    }

    // Article d'un dossier avec une fiche existante : relue, observation modifiée, enregistrée ; refus sur empreinte périmée ;
    // transaction annulée
    [FactDb2Ecriture]
    public async Task Enregistrement_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int societe, numero; string cle, article, indice;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT l.RSOC, l.RDOSS, l.LADCLE, TRIM(l.LAART), TRIM(l.LAIND) FROM {b}.AB0020 l
            JOIN {b}.SPF010 s ON s.RSOC = l.RSOC AND s.AARTIC = l.LAART AND s.AINDIC = l.LAIND AND s.ANFICO <> 0
            JOIN {b}.AFC010 f ON f.RSOC = s.RSOC AND f.RNFICO = s.ANFICO
            JOIN {b}.AB001 a ON a.RSOC = l.RSOC AND a.RDOSS = l.RDOSS AND a.CCDCLE = l.LADCLE AND a.CCTYPC IN ('1', '2')
            WHERE l.RSOC IN (8, 11) ORDER BY l.RDOSS DESC FETCH FIRST 1 ROW ONLY
            """, default))
        {
            Assert.True(await rd.ReadAsync());
            (societe, numero, cle, article, indice) = (rd.Entier(0), rd.Entier(1), rd.Texte(2), rd.Texte(3), rd.Texte(4));
        }
        var lu = await new FicheCompositionDb2(BaseDeTest.Configuration).LireAsync(societe, numero, cle, article, indice, null, default);
        Assert.NotNull(lu);
        Assert.True(lu.Existe);
        var empreinte = FicheCompositionService.Empreinte(lu.Saisie, true);
        var s = FicheCompositionService.Normaliser(lu.Saisie);
        s.Observation[5] = "Essai prototype";

        async Task<string> Observation(OdbcTransaction? tx)
        {
            await using var rd = await Db2Production.Lire(cnx, tx, $"SELECT TRIM(FOBS6) FROM {b}.AFC010 WHERE RSOC = ? AND RNFICO = ?", default, societe, lu.Fiche);
            return await rd.ReadAsync() ? rd.Texte(0) : "?";
        }
        var avant = await Observation(null);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await FicheCompositionDb2.EnregistrerDansAsync(cnx, tx, b, societe, lu.Fiche, s, lu.CtpFichiers, empreinte,
                x => FicheCompositionService.Empreinte(x.Saisie, x.Existe), default);
            Assert.Equal("Essai prototype", await Observation(tx));
            await Assert.ThrowsAsync<RegleMetierException>(() => FicheCompositionDb2.EnregistrerDansAsync(cnx, tx, b, societe, lu.Fiche, s, lu.CtpFichiers,
                empreinte, x => FicheCompositionService.Empreinte(x.Saisie, x.Existe), default));
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(avant, await Observation(null));
    }
}
