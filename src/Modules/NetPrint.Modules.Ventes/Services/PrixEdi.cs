namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// « Prix incorrect » (EDI100.EDERRPX, lot 7) : prix reçu par EDI comparé à celui de la ligne NetPrint (prix net DNPUS et unité
// DNUV de la ligne « à la demande » pour un appel, de la ligne rattachée pour une commande ferme), comme ComparePrix du WinDev
// (ProcéduresGlobales) ; la mention « Prix incorrect » est ajoutée à la réponse au client (une ligne à part, comme le [RC] du
// WinDev, transmise dans l'ORDRSP). Sauts de ligne enregistrés en LF, comme la zone de saisie du navigateur (l'ORDRSP les
// remplace tous par « . »).
// =====================================================================
public static class PrixEdi
{
    public const string Mention = "Prix incorrect";
    private const int LongueurReponse = 200;   // EDI100.EDREPONSE

    // ComparePrix : même prix et même unité ; sinon prix EDI ramené à l'unité NetPrint par les TNUM des unités (AA00083 « UV »),
    // 0 si l'unité EDI n'a pas de TNUM (« PC » sur NP11F) : le prix est alors différent, sauf un prix NetPrint nul. Un prix EDI
    // absent (0) est différent d'un prix NetPrint, comme le WinDev. Prix converti arrondi aux 2 décimales des prix (DNPUS, EDPU) :
    // 12,35 le mille vaut 1,24 le cent (le WinDev comparait des réels et signalait à jamais un prix impossible à saisir)
    public static bool Different(decimal prixEdi, string uniteEdi, long tnumEdi, decimal prixNetPrint, string uniteNetPrint, long tnumNetPrint)
    {
        if (prixEdi == prixNetPrint && uniteEdi.Trim() == uniteNetPrint.Trim()) return false;
        var converti = tnumEdi != 0 ? prixEdi / tnumEdi * tnumNetPrint : 0m;
        return Math.Round(converti, 2, MidpointRounding.AwayFromZero) != Math.Round(prixNetPrint, 2, MidpointRounding.AwayFromZero);
    }

    // Réponse au client avec la mention en dernière ligne si le prix est incorrect, sans elle sinon (le WinDev ne la retirait
    // jamais ; une mention au milieu d'une ligne, écrite par le WinDev, est aussi retirée) ; la place de la mention est gardée
    // dans les 200 caractères (texte trop long coupé : les saisies sont refusées avant par TropLongue)
    public static string Reponse(string reponse, bool erreur)
    {
        var texte = Texte(reponse);
        if (!erreur) return texte.Length <= LongueurReponse ? texte : texte[..LongueurReponse];
        var place = LongueurReponse - Mention.Length - 1;
        if (texte.Length > place) texte = texte[..place].TrimEnd();
        return texte == "" ? Mention : texte + "\n" + Mention;
    }

    // Réponse saisie qui ne tient pas dans les 200 caractères avec la mention éventuelle
    public static bool TropLongue(string reponse, bool erreur)
    {
        var texte = Texte(reponse);
        return (erreur ? (texte == "" ? Mention.Length : texte.Length + 1 + Mention.Length) : texte.Length) > LongueurReponse;
    }

    public static string MessageTropLongue(bool erreur) => erreur
        ? $"La réponse fait {LongueurReponse - Mention.Length - 1} caractères au plus : la mention « {Mention} » y est ajoutée."
        : $"La réponse fait {LongueurReponse} caractères au plus.";

    // Texte sans la mention : une ligne qui n'était que la mention disparaît, le reste d'une ligne qui la contenait est gardé
    private static string Texte(string reponse)
    {
        var lignes = new List<string>();
        foreach (var x in reponse.ReplaceLineEndings("\n").Split('\n'))
            if (!x.Contains(Mention)) lignes.Add(x);
            else if (x.Replace(Mention, "").Trim() is { Length: > 0 } reste) lignes.Add(reste);
        return string.Join("\n", lignes).Trim();
    }

    // Réponse telle que saisie par l'assistante (sans la mention, que le traitement remet ou retire)
    public static string SansMention(string reponse) => Reponse(reponse, false);
}
