namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// « Prix incorrect » (EDI100.EDERRPX, lot 7) : prix reçu par EDI comparé à celui de la ligne NetPrint (prix net DNPUS et unité
// DNUV de la ligne « à la demande » pour un appel, de la ligne rattachée pour une commande ferme), comme ComparePrix du WinDev
// (ProcéduresGlobales) ; la mention « Prix incorrect » est ajoutée à la réponse au client (une ligne à part, comme le [RC] du
// WinDev, transmise dans l'ORDRSP).
// =====================================================================
public static class PrixEdi
{
    public const string Mention = "Prix incorrect";
    private const int LongueurReponse = 200;   // EDI100.EDREPONSE

    // ComparePrix : même prix et même unité ; sinon prix EDI ramené à l'unité NetPrint par les TNUM des unités (AA00083 « UV »),
    // 0 si l'unité EDI n'a pas de TNUM (« PC » sur NP11F) : le prix est alors différent, sauf un prix NetPrint nul. Un prix EDI
    // absent (0) est différent d'un prix NetPrint, comme le WinDev.
    public static bool Different(decimal prixEdi, string uniteEdi, long tnumEdi, decimal prixNetPrint, string uniteNetPrint, long tnumNetPrint)
    {
        if (prixEdi == prixNetPrint && uniteEdi.Trim() == uniteNetPrint.Trim()) return false;
        var converti = tnumEdi != 0 ? prixEdi / tnumEdi * tnumNetPrint : 0m;
        return Math.Round(converti, 4) != Math.Round(prixNetPrint, 4);
    }

    // Réponse au client avec la mention en dernière ligne si le prix est incorrect, sans elle sinon (le WinDev ne la retirait
    // jamais) ; la place de la mention est gardée dans les 200 caractères
    public static string Reponse(string reponse, bool erreur)
    {
        var texte = string.Join("\r\n", reponse.ReplaceLineEndings("\n").Split('\n').Where(x => x.Trim() != Mention)).Trim();
        if (!erreur) return texte.Length <= LongueurReponse ? texte : texte[..LongueurReponse];
        var place = LongueurReponse - Mention.Length - 2;
        if (texte.Length > place) texte = texte[..place].TrimEnd();
        return texte == "" ? Mention : texte + "\r\n" + Mention;
    }

    // Réponse telle que saisie par l'assistante (sans la mention, que le traitement remet ou retire)
    public static string SansMention(string reponse) => Reponse(reponse, false);
}
