using NetPrint.Socle.Documents;

namespace NetPrint.Socle.Tests;

public class PapierEnTeteTests
{
    // BMP 24 bits blanc, bandes noires sur les lignes données (comptées depuis le haut)
    private static byte[] Bmp(int largeur, int hauteur, params (int De, int A)[] bandes)
    {
        var pas = (largeur * 24 + 31) / 32 * 4;
        var b = new byte[54 + pas * hauteur];
        b[0] = (byte)'B'; b[1] = (byte)'M';
        BitConverter.GetBytes(b.Length).CopyTo(b, 2);
        BitConverter.GetBytes(54).CopyTo(b, 10);
        BitConverter.GetBytes(40).CopyTo(b, 14);
        BitConverter.GetBytes(largeur).CopyTo(b, 18);
        BitConverter.GetBytes(hauteur).CopyTo(b, 22);
        b[26] = 1; b[28] = 24;
        Array.Fill(b, (byte)255, 54, pas * hauteur);
        foreach (var (de, a) in bandes)
            for (var y = de; y <= a; y++)
                Array.Fill(b, (byte)0, 54 + (hauteur - 1 - y) * pas + 30, 60);   // stockée de bas en haut
        return b;
    }

    [Fact]
    public void Logo_ordinaire_n_est_pas_un_papier_a_en_tete()
    {
        Assert.Null(PapierEnTete.De(Bmp(300, 100, (10, 50))));
        Assert.Null(PapierEnTete.De(null));
    }

    [Fact]
    public void Papier_A4_logo_et_adresse_en_haut()
    {
        // Comme Logo0008.bmp des éditions WinDev : 794 × 1123, logo puis adresse séparés de quelques lignes
        var papier = PapierEnTete.De(Bmp(794, 1123, (40, 120), (130, 230)));
        Assert.NotNull(papier);
        Assert.InRange(papier.Haut, 231 / 1123f - 0.01f, 231 / 1123f + 0.01f);
        Assert.Equal(1f, papier.Bas);
        Assert.False(papier.AvecPied);
    }

    [Fact]
    public void Papier_avec_pied_imprime()
    {
        var papier = PapierEnTete.De(Bmp(794, 1123, (40, 200), (1050, 1100)));
        Assert.NotNull(papier);
        Assert.InRange(papier.Haut, 201 / 1123f - 0.01f, 201 / 1123f + 0.01f);
        Assert.InRange(papier.Bas, 1050 / 1123f - 0.01f, 1050 / 1123f + 0.01f);
        Assert.True(papier.AvecPied);
    }

    [Fact]
    public void Papier_en_couleurs_indexees_mesure_aussi()
    {
        // Logo0022.bmp de la recette : BMP 8 bits (palette), pied imprimé
        var papier = PapierEnTete.De(Bmp8(794, 1123, (40, 200), (1050, 1100)));
        Assert.NotNull(papier);
        Assert.InRange(papier.Haut, 201 / 1123f - 0.01f, 201 / 1123f + 0.01f);
        Assert.InRange(papier.Bas, 1050 / 1123f - 0.01f, 1050 / 1123f + 0.01f);
    }

    // BMP 8 bits à palette (0 = blanc, 1 = noir), bandes noires comme Bmp
    private static byte[] Bmp8(int largeur, int hauteur, params (int De, int A)[] bandes)
    {
        var pas = (largeur * 8 + 31) / 32 * 4;
        const int debut = 54 + 256 * 4;
        var b = new byte[debut + pas * hauteur];
        b[0] = (byte)'B'; b[1] = (byte)'M';
        BitConverter.GetBytes(b.Length).CopyTo(b, 2);
        BitConverter.GetBytes(debut).CopyTo(b, 10);
        BitConverter.GetBytes(40).CopyTo(b, 14);
        BitConverter.GetBytes(largeur).CopyTo(b, 18);
        BitConverter.GetBytes(hauteur).CopyTo(b, 22);
        b[26] = 1; b[28] = 8;
        BitConverter.GetBytes(256).CopyTo(b, 46);
        b[54] = b[55] = b[56] = 255;   // couleur 0 : blanc ; couleur 1 : noir (déjà à 0)
        foreach (var (de, a) in bandes)
            for (var y = de; y <= a; y++)
                Array.Fill(b, (byte)1, debut + (hauteur - 1 - y) * pas + 10, 20);
        return b;
    }

    [Fact]
    public void Dimensions_png_et_jpeg_reconnues()
    {
        // PNG : en-tête et IHDR (794 × 1123) ; JPEG : SOI, APP0 vide puis SOF0 (hauteur 1123, largeur 794)
        byte[] png = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
            0, 0, 3, 0x1A, 0, 0, 4, 0x63, 8, 2, 0, 0, 0];
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 2, 0xFF, 0xC0, 0, 17, 8, 4, 0x63, 3, 0x1A, 3, 0, 0, 0, 0];
        Assert.Equal(PapierEnTete.De(png), new PapierEnTete(0.25f, 1f));
        Assert.Equal(PapierEnTete.De(jpeg), new PapierEnTete(0.25f, 1f));
    }
}
