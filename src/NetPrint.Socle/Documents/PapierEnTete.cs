using System.Runtime.CompilerServices;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace NetPrint.Socle.Documents;

// =====================================================================
// Logo de la société sur les éditions. Les « logos » des éditions WinDev (Logo0022.bmp…) sont souvent un papier à
// en-tête entier : image au format A4 (794 × 1123), logo et adresse en haut, le reste blanc ; réduit à la taille d'un
// logo, il devient invisible. Un tel fichier est posé en fond de page (comme Offre.exe), la zone qu'il imprime en haut
// est réservée dans l'en-tête et l'identité de la société n'est pas réécrite. Un logo ordinaire garde sa place.
// =====================================================================
public sealed record PapierEnTete(float Haut, float Bas)
{
    // Haut : fin du bloc imprimé en haut de la feuille ; Bas : début du bloc imprimé en bas (1 sans pied) ; en fraction
    // de la hauteur de la page. Repli quand l'image ne se lit pas : un quart de page en haut, pas de pied.
    internal static readonly PapierEnTete ParDefaut = new(0.25f, 1f);

    // Le papier imprime un pied : le document n'y écrit pas ses mentions légales (elles y sont déjà)
    public bool AvecPied => Bas < 1;

    private sealed record Analyse(PapierEnTete? Papier);
    private static readonly ConditionalWeakTable<byte[], Analyse> Analyses = new();

    // Papier à en-tête si l'image a le format d'une page A4 portrait, sinon null (logo ordinaire)
    public static PapierEnTete? De(byte[]? image) =>
        image is null ? null : Analyses.GetValue(image, i => new Analyse(Analyser(i))).Papier;

    internal static PapierEnTete? Analyser(byte[] image)
    {
        if (Dimensions(image) is not var (largeur, hauteur) || largeur < 400) return null;
        var rapport = hauteur / (double)largeur;
        if (rapport is < 1.35 or > 1.48) return null;
        try
        {
            return Blocs(Imprimees(image, rapport)) ?? ParDefaut;
        }
        catch (Exception)
        {
            return ParDefaut;   // image illisible : QuestPDF la refusera de toute façon à l'édition
        }
    }

    // Largeur et hauteur en pixels (BMP, PNG, JPEG), null si le format n'est pas reconnu
    internal static (int Largeur, int Hauteur)? Dimensions(byte[] b)
    {
        if (b.Length > 26 && b[0] == 'B' && b[1] == 'M')
            return (BitConverter.ToInt32(b, 18), Math.Abs(BitConverter.ToInt32(b, 22)));
        if (b.Length > 24 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G')
            return (GrandBoutiste(b, 16), GrandBoutiste(b, 20));
        if (b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8)
            for (var i = 2; i + 9 < b.Length;)
            {
                if (b[i] != 0xFF) return null;
                var marqueur = b[i + 1];
                var longueur = (b[i + 2] << 8) | b[i + 3];
                if (marqueur is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                    return ((b[i + 7] << 8) | b[i + 8], (b[i + 5] << 8) | b[i + 6]);
                i += 2 + longueur;
            }
        return null;
    }

    private static int GrandBoutiste(byte[] b, int i) => (b[i] << 24) | (b[i + 1] << 16) | (b[i + 2] << 8) | b[i + 3];

    // Lignes imprimées (non blanches), de haut en bas : l'image, quel que soit son format (BMP en couleurs indexées, PNG,
    // JPEG…), est rendue par QuestPDF en PNG de 300 pixels de large, puis lue
    internal static bool[] Imprimees(byte[] image, double rapport)
    {
        DocumentsPdf.Initialiser();
        const float largeur = 300;
        var png = Document.Create(d => d.Page(p =>
        {
            p.Size(largeur, (float)(largeur * rapport));
            p.Margin(0);
            p.PageColor(Colors.White);
            p.Content().Image(image).FitArea();
        })).GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = 72 }).First();
        var (l, h, pixels, octets) = PngLu.Lire(png);
        var imprimee = new bool[h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < l && !imprimee[y]; x++)
            {
                var p = (y * l + x) * octets;
                imprimee[y] = (octets < 4 || pixels[p + 3] > 0) && (pixels[p] < 230 || pixels[p + 1] < 230 || pixels[p + 2] < 230);
            }
        return imprimee;
    }

    // Bloc du haut (commencé dans les 40 % du haut) et bloc du bas (fini dans le dernier quart), séparés du reste par au
    // moins 3 % de hauteur blanche ; null pour une page blanche
    internal static PapierEnTete? Blocs(bool[] imprimee)
    {
        var hauteur = imprimee.Length;
        if (hauteur == 0) return null;
        var premiere = Array.IndexOf(imprimee, true);
        if (premiere < 0) return null;
        var ecart = Math.Max(1, hauteur * 3 / 100);
        float haut = 0, bas = 1;
        if (premiere < hauteur * 0.4)
            haut = (FinDeBloc(imprimee, premiere, 1, ecart) + 1) / (float)hauteur;
        var derniere = Array.LastIndexOf(imprimee, true);
        if (derniere >= hauteur * 0.75 && derniere / (float)hauteur > haut)
            bas = FinDeBloc(imprimee, derniere, -1, ecart) / (float)hauteur;
        return new PapierEnTete(haut, Math.Max(bas, haut));
    }

    // Dernière ligne imprimée du bloc qui part de « depart » dans le sens donné, avant un blanc d'au moins « ecart » lignes
    private static int FinDeBloc(bool[] imprimee, int depart, int sens, int ecart)
    {
        var fin = depart;
        for (int y = depart, blanc = 0; y >= 0 && y < imprimee.Length && blanc < ecart; y += sens)
            if (imprimee[y]) { fin = y; blanc = 0; }
            else blanc++;
        return fin;
    }
}

// Lecture du PNG produit par QuestPDF : 8 bits par canal, RVB ou RVBA, non entrelacé (filtres PNG 0 à 4)
internal static class PngLu
{
    public static (int Largeur, int Hauteur, byte[] Pixels, int Octets) Lire(byte[] png)
    {
        int largeur = 0, hauteur = 0, octets = 0;
        using var idat = new MemoryStream();
        for (var i = 8; i + 8 <= png.Length;)
        {
            var longueur = (png[i] << 24) | (png[i + 1] << 16) | (png[i + 2] << 8) | png[i + 3];
            var type = System.Text.Encoding.ASCII.GetString(png, i + 4, 4);
            if (type == "IHDR")
            {
                largeur = (png[i + 8] << 24) | (png[i + 9] << 16) | (png[i + 10] << 8) | png[i + 11];
                hauteur = (png[i + 12] << 24) | (png[i + 13] << 16) | (png[i + 14] << 8) | png[i + 15];
                var (profondeur, couleur, entrelace) = (png[i + 16], png[i + 17], png[i + 20]);
                octets = couleur switch { 2 => 3, 6 => 4, _ => 0 };
                if (profondeur != 8 || octets == 0 || entrelace != 0)
                    throw new NotSupportedException($"PNG non lu (profondeur {profondeur}, couleur {couleur}, entrelacé {entrelace}).");
            }
            else if (type == "IDAT") idat.Write(png, i + 8, longueur);
            i += 12 + longueur;
        }

        idat.Position = 0;
        using var z = new System.IO.Compression.ZLibStream(idat, System.IO.Compression.CompressionMode.Decompress);
        using var brut = new MemoryStream();
        z.CopyTo(brut);
        var donnees = brut.GetBuffer();
        var pas = largeur * octets;
        var pixels = new byte[pas * hauteur];
        for (var y = 0; y < hauteur; y++)
        {
            var filtre = donnees[y * (pas + 1)];
            var source = y * (pas + 1) + 1;
            var ligne = y * pas;
            for (var x = 0; x < pas; x++)
            {
                int a = x >= octets ? pixels[ligne + x - octets] : 0;
                int b = y > 0 ? pixels[ligne - pas + x] : 0;
                int c = x >= octets && y > 0 ? pixels[ligne - pas + x - octets] : 0;
                var v = donnees[source + x];
                pixels[ligne + x] = (byte)(filtre switch
                {
                    1 => v + a,
                    2 => v + b,
                    3 => v + (a + b) / 2,
                    4 => v + Paeth(a, b, c),
                    _ => v,
                });
            }
        }
        return (largeur, hauteur, pixels, octets);
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}

public static class LogosEdition
{
    private static readonly float HauteurPage = PageSizes.A4.Height;

    // Papier à en-tête en fond de page ; marge du bas agrandie quand il imprime un pied (appelé après PageStandard)
    public static void FondSociete(this PageDescriptor page, byte[]? logo, float margeBas = 12 * 72 / 25.4f)
    {
        if (PapierEnTete.De(logo) is not { } papier) return;
        page.Background().Image(logo!).FitArea();
        if (papier.Bas < 1) page.MarginBottom(Math.Max(margeBas, (1 - papier.Bas) * HauteurPage + 6));
    }

    // Logo en tête de la colonne de l'émetteur (taille maximale donnée). Rend true pour un papier à en-tête : la colonne
    // réserve alors la hauteur imprimée en haut de la feuille, et l'identité de la société, déjà sur le fond, n'est pas
    // réécrite par le document.
    public static bool LogoSociete(this ColumnDescriptor col, byte[]? logo, float hauteur, float largeur, float margeHaut = 12 * 72 / 25.4f)
    {
        if (logo is null) return false;
        if (PapierEnTete.De(logo) is { } papier)
        {
            col.Item().Height(Math.Max(0, papier.Haut * HauteurPage - margeHaut + 6));
            return true;
        }
        col.Item().MaxHeight(hauteur).MaxWidth(largeur).Image(logo).FitArea();
        return false;
    }
}
