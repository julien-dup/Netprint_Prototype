using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P7d : sous-traitances d'un dossier (DOS540 ; AB006)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class SousTraitancesDossierTests
{
    private static List<string> Zones(IReadOnlyList<LigneSousTraitanceDossier> lignes, params ReferencesSousTraitance[] refs) =>
        [.. SousTraitancesDossierService.Controler([.. lignes.Select(SousTraitancesDossierService.Normaliser)], refs).Select(e => $"{e.Index}:{e.Zone}")];

    [Fact]
    public void Controles_des_lignes()
    {
        LigneSousTraitanceDossier[] l =
        [
            new() { Fournisseur = 999, Operation = 999, Quantite = 5 },                           // libellés non codés manquants
            new() { Fournisseur = 12, Operation = 7, Quantite = 0 },                              // fournisseur inconnu, quantité 0
            new() { Fournisseur = 12, Operation = 7, Quantite = 1 },                              // lien fournisseur-opération absent
            new() { Fournisseur = 999, LibelleFournisseur = "Doreur", Operation = 7, Quantite = 1 },   // non codé + codée : pas de lien exigé
            new() { Texte = true },                                                               // texte vide
        ];
        Assert.Equal(["0:LibelleFournisseur", "0:LibelleOperation", "1:Fournisseur", "1:Quantite", "2:Operation", "4:Commentaire"], Zones(l,
            new(null, null, false), new(null, "Dorure", false), new("ATELIER", "Dorure", false), new(null, "Dorure", false), new(null, null, false)));
    }

    [Fact]
    public void Texte_normalise()
    {
        var l = SousTraitancesDossierService.Normaliser(new LigneSousTraitanceDossier { Texte = true, Fournisseur = 3, Quantite = 4, Commentaire = "  à voir  " });
        Assert.Equal((null, null, "à voir"), (l.Fournisseur, l.Quantite, l.Commentaire));
    }

    // Dossier de la société 8 avec des sous-traitances : une ligne non codée ajoutée, la 1re ligne modifiée ; n° gardés, libellés
    // écrits, historique « ST » ; refus sur empreinte périmée ; transaction annulée
    [FactDb2Ecriture]
    public async Task Enregistrement_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        int numero; string cle;
        await using (var rd = await Db2Production.Lire(cnx, null, $"""
            SELECT s.RDOSS, s.F6DCLE FROM {b}.AB006 s JOIN {b}.AB001 a ON a.RSOC = s.RSOC AND a.RDOSS = s.RDOSS AND a.CCDCLE = s.F6DCLE AND a.CCTAGS = ' '
            WHERE s.RSOC = 8 AND s.F6LTXT <> 'O' ORDER BY s.RDOSS DESC FETCH FIRST 1 ROW ONLY
            """, default))
        {
            Assert.True(await rd.ReadAsync());
            (numero, cle) = (rd.Entier(0), rd.Texte(1));
        }
        var lu = await new SousTraitancesDossierDb2(BaseDeTest.Configuration).LireAsync(8, numero, cle, null, default);
        Assert.NotNull(lu);
        var empreinte = SousTraitancesDossierService.Empreinte(lu.Lignes);
        var lignes = lu.Lignes.Select(SousTraitancesDossierService.Normaliser).ToList();
        var premiere = lignes.First(l => !l.Texte);
        premiere.Quantite = (premiere.Quantite ?? 0) + 1;
        lignes.Add(new LigneSousTraitanceDossier { Fournisseur = 999, LibelleFournisseur = "Essai", Operation = 999, LibelleOperation = "Pelliculage", Quantite = 250 });

        async Task<int> Nombre(OdbcTransaction? tx)
        {
            await using var rd = await Db2Production.Lire(cnx, tx, $"SELECT COUNT(*) FROM {b}.AB006 WHERE RSOC = 8 AND RDOSS = ? AND F6DCLE = ?", default, numero, cle);
            return await rd.ReadAsync() ? rd.Entier(0) : -1;
        }
        var avant = await Nombre(null);
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await SousTraitancesDossierDb2.EnregistrerDansAsync(cnx, tx, b, 8, "NP11", numero, cle, lignes, empreinte, SousTraitancesDossierService.Empreinte,
                new DateTime(2026, 11, 14, 10, 0, 0), null, default);
            Assert.Equal(avant + 1, await Nombre(tx));
            await using (var rd = await Db2Production.Lire(cnx, tx, $"""
                SELECT F6QTE FROM {b}.AB006 WHERE RSOC = 8 AND RDOSS = ? AND F6DCLE = ? AND F6LIG = ?
                """, default, numero, cle, premiere.Ligne))
            {
                Assert.True(await rd.ReadAsync());
                Assert.Equal(premiere.Quantite, (long)rd.Nombre(0));
            }
            await Assert.ThrowsAsync<RegleMetierException>(() => SousTraitancesDossierDb2.EnregistrerDansAsync(cnx, tx, b, 8, "NP11", numero, cle, lignes,
                empreinte, SousTraitancesDossierService.Empreinte, new DateTime(2026, 11, 14, 10, 0, 1), null, default));
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(avant, await Nombre(null));
    }
}
