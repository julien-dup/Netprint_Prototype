using System.Data.Odbc;
using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Production.Contrats;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;

namespace NetPrint.Modules.Production.Donnees;

// =====================================================================
// Numéro et clé d'un nouveau dossier (demandes d'OF, copie et renouvellement) :
//   - n° : compteur GETDOSSIER 'D' (enseigne ou catégorie), fonction appelée dans la bibliothèque des données ; le compteur est
//     mis à jour hors transaction (un n° peut se perdre si l'écriture échoue ensuite, comme dans le RPG) ;
//   - clé, réglée PAR SOCIÉTÉ (Production:CleOf:<société>, correctif du 20/11 : le réglage unique donnait « 1 » à la société
//     22, dont les OF ont tous la lettre calculée) : « Calculee » (défaut) = celle de GETDOSSIER, sinon la lettre de GETCLE
//     (PRTCLEF : modulo 26 du n° et du client) ; « PremierChiffreLibre » = le programme spécifique RAUCLEF, installé chez
//     certains clients seulement (il remplace la lettre de PRTCLEF, NEG510 spchg2) ; si elle est prise (AB001 ou AB001T) :
//     chiffres 1 à 9 puis 0. Mesuré sur NP11F depuis 2024 : lettre calculée pour 11, 22, 29, 31 (> 99 %), chiffre pour 8 et 9.
//     Un réglage simple « Production:CleOf: <valeur> » (ancienne forme) vaut pour toutes les sociétés.
// =====================================================================
internal static class NumerotationDossiersDb2
{
    public static bool CleCalculee(IConfiguration config, int societe) =>
        !string.Equals(config[$"Production:CleOf:{societe}"] ?? config["Production:CleOf"], "PremierChiffreLibre",
            StringComparison.OrdinalIgnoreCase);

    // Clé préférée pour ce n° (null : premier chiffre libre)
    public static string? Preferee(bool cleCalculee, int numero, string? cleCompteur, int compteClient) =>
        !cleCalculee ? null : cleCompteur is { Length: 1 } ? cleCompteur : Noyau.Compteurs.NumerosDossier.CleCalculee(numero, compteClient);

    // Nouveau dossier : n° du compteur et clé libre
    public static async Task<NumeroOf> AttribuerAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string enseigne, string categorie,
        int compteGeneral, int compteClient, bool cleCalculee, CancellationToken ct)
    {
        var (numero, cleCompteur) = await GetDossierAsync(cnx, tx, b, societe, enseigne, categorie, compteGeneral, compteClient, ct);
        var cle = await CleLibreAsync(cnx, tx, b, societe, numero, Preferee(cleCalculee, numero, cleCompteur, compteClient), ct)
            ?? throw new RegleMetierException($"Toutes les clés du dossier n° {numero} sont déjà utilisées.");
        return new NumeroOf(numero, cle);
    }

    // Clé libre pour ce n° dans les dossiers ouverts et à ouvrir : la préférée si elle est libre, sinon le premier chiffre libre
    public static async Task<string?> CleLibreAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, int numero, string? preferee,
        CancellationToken ct)
    {
        var prises = new HashSet<string>();
        await using (var rd = await Db2Production.Lire(cnx, tx, $"""
            SELECT CCDCLE FROM {b}.AB001 WHERE RSOC = ? AND RDOSS = ?
            UNION SELECT CCDCLE FROM {b}.AB001T WHERE RSOC = ? AND RDOSS = ?
            """, ct, societe, numero, societe, numero))
            while (await rd.ReadAsync(ct)) prises.Add(rd.Texte(0));
        return Noyau.Compteurs.NumerosDossier.PremiereCleLibre(prises, preferee);
    }

    // GETDOSSIER 'D' : « nnnnn c » ; -1 = échec (catégorie ou enseigne inconnue)
    public static async Task<(int Numero, string? Cle)> GetDossierAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string enseigne,
        string categorie, int compteGeneral, int compteClient, CancellationToken ct)
    {
        await using var rd = await Db2Production.Lire(cnx, tx, $"""
            VALUES {b}.GETDOSSIER(CAST(? AS NUMERIC(4, 0)), CAST(? AS CHAR(1)), CAST(? AS CHAR(2)), CAST(? AS NUMERIC(6, 0)),
                                  CAST(? AS NUMERIC(7, 0)), 'D')
            """, ct, societe, enseigne == "" ? " " : enseigne, categorie == "" ? "  " : categorie, compteGeneral, compteClient);
        var retour = await rd.ReadAsync(ct) ? Convert.ToString(rd.GetValue(0)) : null;
        var (numero, cle) = Noyau.Compteurs.NumerosDossier.Decouper(retour)
            ?? throw new RegleMetierException("Aucun n° de dossier n'a pu être attribué (compteur de l'enseigne ou de la catégorie).");
        return (numero, cle);
    }
}
