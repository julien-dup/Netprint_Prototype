using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle;

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis;

// Paramétrage des offres, lot O5 : règles de la clé d'un modèle et de sa présentation, sans base
public class ParametrageOffresTests
{
    [Fact]
    public void Cle_mise_au_propre()
    {
        var cle = ParametrageOffresService.Normaliser(new CleModeleOffre(" 6 ", "01", "", "c", "EN"));
        Assert.Equal(new CleModeleOffre("6", "01", "", "C", "en"), cle);
    }

    [Fact]
    public void Parties_trop_longues_coupees_et_langue_par_defaut()
    {
        var cle = ParametrageOffresService.Normaliser(new CleModeleOffre("62", "0123", "AB", "E", "portugais"));
        Assert.Equal(new CleModeleOffre("6", "01", "AB", "E", "fr"), cle);
    }

    [Theory]
    [InlineData("X")]
    [InlineData("")]
    [InlineData("corps")]
    public void Chapitre_inconnu_refuse(string chapitre) =>
        Assert.Throws<RegleMetierException>(() => ParametrageOffresService.Normaliser(new CleModeleOffre("", "", "", chapitre, "fr")));

    [Fact]
    public void Sous_categorie_sans_categorie_refusee() =>
        Assert.Throws<RegleMetierException>(() => ParametrageOffresService.Normaliser(new CleModeleOffre("6", "", "D", "C", "fr")));

    [Theory]
    [InlineData("C", "b", "B")]
    [InlineData("C", "L", "L")]
    [InlineData("P", "h", "H")]
    [InlineData("P", "V", "V")]
    [InlineData("E", "B", "")]      // l'entête et le pied n'ont pas de présentation
    [InlineData("I", "", "")]
    public void Presentation_selon_le_chapitre(string chapitre, string saisie, string attendue) =>
        Assert.Equal(attendue, ParametrageOffresService.Presentation(chapitre, saisie));

    [Theory]
    [InlineData("C", "H")]          // horizontale ne vaut que pour le prix
    [InlineData("P", "B")]
    [InlineData("C", "")]
    public void Presentation_impossible_refusee(string chapitre, string saisie) =>
        Assert.Throws<RegleMetierException>(() => ParametrageOffresService.Presentation(chapitre, saisie));

    [Fact]
    public void Nom_du_fichier_telecharge()
    {
        Assert.Equal("Modèle corps 6 01 fr.docx",
            ParametrageOffresService.NomFichier(new CleModeleOffre("6", "01", "", "C", "fr")));
        Assert.Equal("Modèle entête tous en.docx",
            ParametrageOffresService.NomFichier(new CleModeleOffre("", "", "", "E", "en")));
    }
}
