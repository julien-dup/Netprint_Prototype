using System.Data;
using System.Data.Odbc;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Tests;

// Lot P3a : éléments d'un dossier (DOS520)
[Collection(BaseDeTest.EcrituresNp11f)]
public sealed class ElementsDossierTests
{
    private static readonly ReferencesElement Tout = new(true, true, true, true, true);

    private static List<string> Zones(params ElementSaisi[] elements)
    {
        var normalises = elements.Select(ElementsDossierService.Normaliser).ToList();
        return ElementsDossierService.Controler(normalises, [.. normalises.Select(_ => Tout)]).Select(e => $"{e.Index}:{e.Zone}").ToList();
    }

    [Fact]
    public void Element_vide_refuse() =>
        Assert.Equal(["0:Sorte"], Zones(new ElementSaisi { Designation = "Couverture" }));

    [Fact]
    public void Normalisation_codes_idem_pages_et_feuille_ou_bobine()
    {
        var e = ElementsDossierService.Normaliser(new ElementSaisi { Sorte = " cb ", Machine = "h01", HauteurPapier = 700, Idem = 0 });
        Assert.Equal(("CB", "H01", 1, 1, "F"), (e.Sorte, e.Machine, e.Idem!.Value, e.Pages!.Value, e.FeuilleOuBobine));
        Assert.Equal("B", ElementsDossierService.Normaliser(new ElementSaisi { Sorte = "CB" }).FeuilleOuBobine);
    }

    [Fact]
    public void References_inconnues_signalees()
    {
        var e = ElementsDossierService.Normaliser(new ElementSaisi { Sorte = "XX", SousSorte = "Y", Papier = 123, Coloris = "Z", Machine = "M99" });
        var erreurs = ElementsDossierService.Controler([e], [new ReferencesElement(false, false, false, false, false)]);
        Assert.Equal(["Sorte", "SousSorte", "Papier", "Coloris", "Machine"], erreurs.Select(x => x.Zone));
    }

    [Fact]
    public void Papier_non_code_et_sans_impression_acceptes() =>
        Assert.Empty(ElementsDossierService.Controler([ElementsDossierService.Normaliser(new ElementSaisi { Sorte = "CB", Papier = 999999, Machine = "***" })],
            [new ReferencesElement(true, true, false, true, false)]));

    [Fact]
    public void Valeurs_hors_limites_refusees() =>
        Assert.Equal(["0:Papier", "0:LargeurFini", "0:HauteurPapier", "0:Idem", "0:Plaques"], Zones(new ElementSaisi
        {
            Sorte = "CB", Papier = -5, LargeurFini = 12000, LargeurPapier = 700, HauteurPapier = 10000, Idem = 1000, Plaques = 120,
        }));

    [Fact]
    public void Empreinte_change_avec_un_element() =>
        Assert.NotEqual(ElementsDossierService.Empreinte([new ElementSaisi { Ligne = 1, Poses = 4 }]),
            ElementsDossierService.Empreinte([new ElementSaisi { Ligne = 1, Poses = 6 }]));

    // Dossier complexe 26160/A (société 29, client 411029/1) : élément 1 modifié, un élément ajouté, le dernier supprimé, dans une
    // transaction annulée
    [FactDb2Ecriture]
    public async Task Enregistrement_des_elements_transaction_annulee()
    {
        var b = BaseDb2.Bibliotheque(BaseDeTest.Configuration);
        var lus = await new ElementsDossierDb2(BaseDeTest.Configuration).LireAsync(29, 26160, "A", null, default);
        Assert.NotNull(lus);
        Assert.True(lus.Elements.Count >= 3);
        var empreinte = ElementsDossierService.Empreinte(lus.Elements);
        var dernier = lus.Elements[^1].Ligne;
        var maximum = lus.Elements.Max(e => e.Ligne);

        var saisis = lus.Elements.Take(lus.Elements.Count - 1).Select(e => e.Copier()).ToList();
        saisis[0].Poses = (saisis[0].Poses ?? 1) + 1;
        saisis[0].Designation = "ESSAI P3A";
        saisis.Add(new ElementSaisi { Designation = "AJOUT", Sorte = saisis[0].Sorte, Machine = saisis[0].Machine, Grammage = 90 });
        saisis = [.. saisis.Select(ElementsDossierService.Normaliser)];

        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        async Task<int> Compter(OdbcTransaction? tx, string sql)
        {
            await using var cmd = Db2Production.Commande(cnx, tx, sql, []);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }
        const string dossier = "RSOC = 29 AND RDOSS = 26160 AND F3DCLE = 'A'";
        await using var tx = (OdbcTransaction)await cnx.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        try
        {
            await ElementsDossierDb2.EnregistrerDansAsync(cnx, tx, b, 29, "ESSAI", 26160, "A", saisis, empreinte, ElementsDossierService.Empreinte,
                DateTime.Now, default);

            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {dossier} AND F3LIG = {saisis[0].Ligne} AND F3DESI = 'ESSAI P3A' AND F3POSE = {saisis[0].Poses}"));
            Assert.Equal(0, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {dossier} AND F3LIG = {dernier}"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {dossier} AND F3LIG = {maximum + 1} AND F3DESI = 'AJOUT' AND F3NTR > 0"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003C WHERE {dossier} AND F3LIG = {maximum + 1}"));
            Assert.Equal(lus.Elements.Count, await Compter(tx, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {dossier}"));
            Assert.Equal(1, await Compter(tx, $"SELECT COUNT(*) FROM {b}.DOS040 WHERE RSOC = 29 AND RDOSS = 26160 AND HICLE = 'A' AND HITYPM = 'PA' AND HIINAM = 'ESS'"));

            // Une seconde saisie sur l'ancienne lecture est refusée (modification concurrente)
            var ex = await Assert.ThrowsAsync<RegleMetierException>(() => ElementsDossierDb2.EnregistrerDansAsync(cnx, tx, b, 29, "ESSAI", 26160, "A",
                saisis, empreinte, ElementsDossierService.Empreinte, DateTime.Now, default));
            Assert.Contains("modifiés par un autre utilisateur", ex.Message);
        }
        finally
        {
            await tx.RollbackAsync();
        }
        Assert.Equal(1, await Compter(null, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {dossier} AND F3LIG = {dernier}"));
        Assert.Equal(0, await Compter(null, $"SELECT COUNT(*) FROM {b}.AB003 WHERE {dossier} AND F3DESI = 'ESSAI P3A'"));
    }
}
