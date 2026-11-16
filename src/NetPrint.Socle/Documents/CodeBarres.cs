using System.Text;
using ZXing;
using ZXing.OneD;

namespace NetPrint.Socle.Documents;

// Codes-barres des éditions, dessinés en SVG (vectoriel, net à l'impression). Code 39 : n° de lot du BL (David, 31/10/2026 ;
// le DDS d'EXP035P2 déclare du CODE128), n° de dossier et articles des éditions d'OF (DOS514). Encodage par ZXing.Net.
public static class CodeBarres
{
    private const string JeuCode39 = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";

    public static string Code39Svg(string valeur) =>
        Svg(new Code39Writer().encode(valeur.ToUpperInvariant(), BarcodeFormat.CODE_39, 0, 1));

    // Valeur codable en Code 39 (codes article saisis librement : « _ », « * », accents… ne le sont pas)
    public static bool EstCodable39(string valeur) => valeur != "" && valeur.ToUpperInvariant().All(JeuCode39.Contains);

    private static string Svg(ZXing.Common.BitMatrix matrice)
    {
        var largeur = matrice.Width;
        var svg = new StringBuilder($"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {largeur} 40" preserveAspectRatio="none">""");
        for (var x = 0; x < largeur;)
        {
            if (!matrice[x, 0]) { x++; continue; }
            var debut = x;
            while (x < largeur && matrice[x, 0]) x++;
            svg.Append($"""<rect x="{debut}" y="0" width="{x - debut}" height="40" fill="#000"/>""");
        }
        return svg.Append("</svg>").ToString();
    }
}
