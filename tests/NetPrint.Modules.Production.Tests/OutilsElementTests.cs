using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Production.Services;
using NetPrint.Noyau.Parametres;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Tests;

// Lot P3d : outil ou forme de découpe d'un élément, schéma de l'outil, PDF depuis le répertoire paramétré
public sealed class OutilsElementTests
{
    private static FicheOutil Outil(string forme = "R", int posesLaize = 3, int posesDev = 2, decimal rayon = 0) =>
        new(1, "P", forme, 50, 30, posesLaize, posesDev, 55, 33, 170, 66, rayon, "", "", false, "", "", "", false);

    [Fact]
    public void Developpe_a_plat_par_le_pas_et_cylindrique_par_les_dents() =>
        Assert.Equal(((66m, 33m), (317.5m, 158.75m), (66m, 33m), (96m, 48m)), (
            OutilsElementService.Developpe("P", 2, 33, 0, "", null),
            OutilsElementService.Developpe("C", 2, 33, 100, "08", 3.175m),
            OutilsElementService.Developpe("S", 2, 33, 100, "", null),       // semi-rotatif sans pignon : par le pas
            OutilsElementService.Developpe("S", 2, 33, 96, "12", null)));    // pignon absent de la table : taille 1, comme GestionOutils

    [Theory]
    [InlineData("230055.pdf", true)]
    [InlineData(@"sous\230055.pdf", true)]
    [InlineData(@"..\secret.pdf", false)]
    [InlineData(@"C:\Windows\win.ini", false)]
    [InlineData("../secret.pdf", false)]
    [InlineData(@"sous/..\..\secret.pdf", false)]
    public void Fichier_garde_dans_le_repertoire(string fichier, bool accepte) =>
        Assert.Equal(accepte, OutilsElementService.CheminSur(@"C:\Formes", fichier) is not null);

    [Fact]
    public void Schema_poses_et_cotes()
    {
        var s = SchemaOutil.Construire(Outil())!;
        Assert.Equal(6, s.Poses.Count);
        Assert.Equal((170m, 66m), (s.LaizeUtile, s.Developpe));
        // première pose : ((170 − 3 × 55) / 2 + (55 − 50) / 2, (33 − 30) / 2)
        Assert.Equal((5m, 1.5m), (s.Poses[0].X, s.Poses[0].Y));
        Assert.Equal((60m, 34.5m), (s.Poses[1].X, s.Poses[4].Y));
        Assert.Equal(["E", "A", "B", "F", "C", "D"], s.Cotes.Select(c => c.Lettre));
    }

    [Fact]
    public void Schema_forme_et_rayon()
    {
        Assert.Equal(SchemaOutil.FormePose.Ellipse, SchemaOutil.Construire(Outil("D"))!.Forme);
        Assert.Equal(SchemaOutil.FormePose.Triangle, SchemaOutil.Construire(Outil("T"))!.Forme);
        var arrondi = SchemaOutil.Construire(Outil("R", 1, 1, 3))!;
        Assert.Equal(3m, arrondi.Rayon);
        Assert.Contains(arrondi.Cotes, c => c.Lettre == "G");
        Assert.DoesNotContain(arrondi.Cotes, c => c.Lettre is "C" or "D");   // une seule pose
        Assert.Null(SchemaOutil.Construire(Outil() with { Laize = 0 }));
        Assert.Null(SchemaOutil.Construire(Outil(posesLaize: 99, posesDev: 99)));   // données fausses : pas de schéma
    }

    private sealed class Parametres(string? valeur) : IParametresSaas
    {
        public Task<string?> LireAsync(string domaine, string cle, CancellationToken ct = default) => Task.FromResult(valeur);
        public Task EcrireAsync(string domaine, string cle, string valeur, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() => Task.FromResult(new UtilisateurConnecte("DLP", 22, "TEST", 0));
    }

    // Outil réel de la société 22 (semi-rotatif, le plus récent) : fiche lue, développé calculé ; PDF : sans répertoire
    // paramétré, refus explicite
    [FactDb2]
    public async Task Outil_reel_lu_et_pdf_sans_parametre_refuse()
    {
        await using var cnx = NetPrint.Socle.Donnees.BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        await using var cmd = Db2Production.Commande(cnx, null, """
            SELECT ONOUT FROM NP11F.FOU001P WHERE RSOC = 22 AND OTYPE = 'S' AND OFMTHA > 0 AND OPOLZE > 0 ORDER BY ODTREC DESC FETCH FIRST 1 ROW ONLY
            """, []);
        var numero = Convert.ToInt32(await cmd.ExecuteScalarAsync());

        var service = new OutilsElementService(new OutilsElementDb2(BaseDeTest.Configuration), new Parametres(null), new Utilisateur());
        var o = await service.OutilAsync(numero);
        Assert.NotNull(o);
        Assert.True(o.Developpe > 0);
        Assert.NotNull(SchemaOutil.Construire(o));
        Assert.False(o.PdfParametre);
        await Assert.ThrowsAsync<RegleMetierException>(() => service.PdfAsync(DocumentOutil.Outil, numero));
    }

    // Outil 8206 de la société 22 (capture de POutil du 14/11) : semi-rotatif sans pignon, 3 × 2 poses, développé 2 × 101 mm,
    // outil à passe (formes 1 et 2)
    [FactDb2]
    public async Task Outil_8206_comme_POutil()
    {
        var service = new OutilsElementService(new OutilsElementDb2(BaseDeTest.Configuration), new Parametres(null), new Utilisateur());
        var o = await service.OutilAsync(8206);
        Assert.NotNull(o);
        Assert.Equal(("S", 75m, 98m, 79m, 101m, 237, 202m, 0.5m), (o.Type, o.Laize, o.Avance, o.CentreACentre, o.Pas, o.LaizeUtile, o.Developpe, o.Rayon));
        Assert.Equal((50m, 98m, 22m, 98m, 3m), (o.Forme1!.Laize, o.Forme1.Hauteur, o.Forme2!.Laize, o.Forme2.Hauteur, o.EcartFormes));
        Assert.StartsWith("411022 81052", o.Client);
        Assert.Equal("219", o.Machine);
        Assert.Equal(("Rectangle", "Rectangle"), (o.Geometrie, o.Forme1.Geometrie));   // table « FG », comme POutil
        Assert.Equal(6, SchemaOutil.Construire(o)!.Poses.Count);
    }

    // PDF lu dans le répertoire paramétré (dossier temporaire), forme de la société 8 avec un PDF
    [FactDb2]
    public async Task Pdf_de_la_forme_lu_dans_le_repertoire_parametre()
    {
        await using var cnx = NetPrint.Socle.Donnees.BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        await using var cmd = Db2Production.Commande(cnx, null, """
            SELECT FDFORME, TRIM(FDCHEPDF) FROM NP11F.FDD010 WHERE RSOC = 8 AND LOWER(TRIM(FDCHEPDF)) LIKE '%.pdf' FETCH FIRST 1 ROW ONLY
            """, []);
        await using var rd = await cmd.ExecuteReaderAsync();
        Assert.True(await rd.ReadAsync());
        var (numero, fichier) = (Convert.ToInt32(rd.GetValue(0)), rd.GetString(1));

        var repertoire = Directory.CreateTempSubdirectory("formes").FullName;
        try
        {
            var chemin = Path.Combine(repertoire, fichier);
            Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
            await File.WriteAllBytesAsync(chemin, "%PDF-1.4 essai"u8.ToArray());
            var service = new OutilsElementService(new OutilsElementDb2(BaseDeTest.Configuration), new Parametres(repertoire), new Utilisateur8());
            var f = await service.FormeAsync(numero);
            Assert.True(f is { PdfParametre: true });
            var pdf = await service.PdfAsync(DocumentOutil.Forme, numero);
            Assert.Equal(Path.GetFileName(fichier), pdf.Nom);
            Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(pdf.Contenu));
        }
        finally { Directory.Delete(repertoire, true); }
    }

    private sealed class Utilisateur8 : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() => Task.FromResult(new UtilisateurConnecte("DLP", 8, "TEST", 0));
    }
}
