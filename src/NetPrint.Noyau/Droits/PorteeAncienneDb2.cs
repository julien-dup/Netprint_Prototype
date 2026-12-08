using Microsoft.Extensions.Configuration;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Droits;

namespace NetPrint.Noyau.Droits;

// Portée « mes dossiers » lue dans B000F : SQL repris de l'ancienne lecture du représentant imposé (B000F), la même que TiersDb2,
// sans changement (comme InitVarGlobales de HistoriqueDossiers et ConsultationDevis).
// Comportement d'origine conservé à l'identique :
//   - pas de ligne pour le profil dans la société : Portee.Tout ;
//   - ILIMIT = 'O' : limité au représentant RREPR (0 si la zone est vide, comme Entier d'origine : le profil reste limité) ;
//   - ILIMIT autre que 'O' : Portee.Tout (représentant ignoré).
// Le mode démo sans base n'est pas traité ici : la requête d'origine ne le traitait pas non plus.
internal sealed class PorteeAncienneDb2(IConfiguration config) : IPorteeAncienne
{
    public async Task<Portee> LireAsync(int societe, string profil, CancellationToken ct)
    {
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT RREPR, ILIMIT FROM {BaseDb2.Bibliotheque(config)}.B000F WHERE RSOC = ? AND IPROF = ? AND ITAG <> '*' FETCH FIRST 1 ROW ONLY";
        cmd.Parameters.Valeur(societe);
        cmd.Parameters.Valeur(profil.ToUpperInvariant());
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) return Depuis(null, 0);
        return Depuis(rd.Texte(1), rd.Entier(0));
    }

    // Traduction d'une ligne B000F en portée, sans base (testée par PorteeAncienneDb2Tests) : ilimit null = pas de ligne ;
    // rrepr = RREPR lu par Entier (0 si la zone est vide)
    internal static Portee Depuis(string? ilimit, int rrepr) =>
        ilimit == "O" ? new Portee(true, rrepr) : Portee.Tout;
}
