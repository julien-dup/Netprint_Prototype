using Microsoft.Extensions.Configuration;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Ventes.Donnees;

// =====================================================================
// Outils d'un élément du devis (recette du 27/11, Dennis) : contrôle de DEV100 (FCTR40, écran 4) selon le type de produit
// (AA0002.TPOPT1, 10e car. TPTOUT) :
//   - « 1 » : outil de FOU001P (9059 sinon), utilisable sur la machine de l'élément s'il a des machines (FOU005P, 9060) ;
//   - « 2 » : forme de découpe de FDD010 (999999 : sans forme ; 9059 sinon) ;
//   - autre : pas de contrôle.
// Outils supplémentaires : FOU001P / FOU005P (comme le dossier de fabrication, SPINFS).
// Résultat : 0 correct, 9059 inconnu, 9060 non utilisable sur la machine.
// =====================================================================
internal sealed class OutilsDevisDb2(IConfiguration config)
{
    public const int SansForme = 999999;

    public async Task<int> ControlerAsync(int societe, string controle, int outil, string machine, bool supplementaire, CancellationToken ct)
    {
        if (outil <= 0) return 0;
        var b = BaseDb2.Bibliotheque(config);
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);

        async Task<bool> Existe(string sql, params object[] valeurs)
        {
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = sql;
            foreach (var v in valeurs) cmd.Parameters.Valeur(v);
            return await cmd.ExecuteScalarAsync(ct) is not (null or DBNull);
        }

        var forme = !supplementaire && controle == "2";
        if (forme)
            return outil == SansForme || await Existe($"SELECT 1 FROM {b}.FDD010 WHERE RSOC = ? AND FDFORME = ? FETCH FIRST 1 ROW ONLY", societe, outil)
                ? 0 : 9059;
        if (!supplementaire && controle != "1") return 0;
        if (outil > 99_999) return 9059;   // ONOUT a 5 chiffres (DDNOUT en a 6)
        if (!await Existe($"SELECT 1 FROM {b}.FOU001P WHERE RSOC = ? AND ONOUT = ? FETCH FIRST 1 ROW ONLY", societe, outil)) return 9059;
        machine = machine.Trim();
        if (machine is "" or "***") return 0;
        if (!await Existe($"SELECT 1 FROM {b}.FOU005P WHERE RSOC = ? AND OCOUT = ? FETCH FIRST 1 ROW ONLY", societe, outil)) return 0;
        return await Existe($"SELECT 1 FROM {b}.FOU005P WHERE RSOC = ? AND OCOUT = ? AND OCMACC = ? FETCH FIRST 1 ROW ONLY", societe, outil, machine)
            ? 0 : 9060;
    }

    public static string? Message(int code) => code switch
    {
        9059 => "Outil ou forme de découpe inconnu (9059).",
        9060 => "Outil non utilisable sur la machine de l'élément (9060).",
        _ => null,
    };
}
