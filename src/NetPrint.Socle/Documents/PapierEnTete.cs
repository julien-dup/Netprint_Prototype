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
    // de la hauteur de la page. Repli quand l'image ne se lit pas (PNG, JPEG) : un quart de page en haut, pas de pied.
    internal static readonly PapierEnTete ParDefaut = new(0.25f, 1f);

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
        return BlocsBmp(image) ?? ParDefaut;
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

    // BMP 24 ou 32 bits non compressé : lignes non blanches → bloc du haut (commencé dans les 40 % du haut) et bloc du bas
    // (fini dans le dernier quart) ; deux blocs sont séparés par au moins 3 % de hauteur blanche
    internal static PapierEnTete? BlocsBmp(byte[] b)
    {
        if (b.Length < 54 || b[0] != 'B' || b[1] != 'M') return null;
        int debut = BitConverter.ToInt32(b, 10), largeur = BitConverter.ToInt32(b, 18), h = BitConverter.ToInt32(b, 22);
        int bits = BitConverter.ToInt16(b, 28), compression = BitConverter.ToInt32(b, 30);
        if (bits is not (24 or 32) || compression is not (0 or 3) || largeur <= 0 || h == 0) return null;
        var hauteur = Math.Abs(h);
        var octets = bits / 8;
        var pas = (largeur * bits + 31) / 32 * 4;
        if (debut + (long)pas * hauteur > b.Length) return null;

        var imprimee = new bool[hauteur];   // ligne y comptée depuis le haut de l'image
        for (var y = 0; y < hauteur; y++)
        {
            var ligne = debut + (h > 0 ? hauteur - 1 - y : y) * pas;
            for (var x = 0; x < largeur && !imprimee[y]; x++)
            {
                var p = ligne + x * octets;
                imprimee[y] = b[p] < 230 || b[p + 1] < 230 || b[p + 2] < 230;
            }
        }

        var ecart = Math.Max(1, hauteur * 3 / 100);
        float haut = 0, bas = 1;
        var premiere = Array.IndexOf(imprimee, true);
        if (premiere >= 0 && premiere < hauteur * 0.4)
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
