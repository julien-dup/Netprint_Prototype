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
//   - clé, réglée PAR SOCIÉTÉ (Production:CleOf:<société>) : « Calculee » (défaut) = celle de GETDOSSIER, sinon la lettre
//     de GETCLE (PRTCLEF : modulo 26 du n° et du client) ; « ParCategorie » = le programme spécifique RAUCLEF des sociétés
//     du serveur 192.168.8.10 (NEG510 l. 2193, après PRTCLEF) : catégorie 01 → « 3 », 02 → « 4 », autres catégories → clé
//     calculée (David, 20/11). Si la clé est prise (AB001 ou AB001T) : chiffres 1 à 9 puis 0 (DEBLEC). Mesuré sur NP11F :
//     société 9, catégorie 02 → « 4 » sur les derniers OF ; sociétés 8, 11, 22, 29, 31 : lettre calculée.
//     « PremierChiffreLibre » (ancien nom du réglage RAUCLEF) est lu comme « ParCategorie ». Un réglage simple
//     « Production:CleOf: <valeur> » (ancienne forme) vaut pour toutes les sociétés.
// =====================================================================
internal enum ModeCleOf { Calculee, ParCategorie }

internal static class NumerotationDossiersDb2
{
    public static ModeCleOf Mode(IConfiguration config, int societe) =>
        (config[$"Production:CleOf:{societe}"] ?? config["Production:CleOf"])?.Trim().ToUpperInvariant() switch
        {
            "PARCATEGORIE" or "PREMIERCHIFFRELIBRE" => ModeCleOf.ParCategorie,
            _ => ModeCleOf.Calculee,
        };

    // Clé préférée pour ce n° : celle de la catégorie (RAUCLEF), sinon celle du compteur, sinon la lettre calculée
    public static string Preferee(ModeCleOf mode, int numero, string? cleCompteur, int compteClient, string categorie) =>
        mode == ModeCleOf.ParCategorie && CleDeCategorie(categorie) is { } fixe ? fixe
        : cleCompteur is { Length: 1 } ? cleCompteur : Noyau.Compteurs.NumerosDossier.CleCalculee(numero, compteClient);

    // RAUCLEF : clé fixe des catégories 01 et 02
    public static string? CleDeCategorie(string categorie) => categorie.Trim() switch
    {
        "01" => "3",
        "02" => "4",
        _ => null,
    };

    // Nouveau dossier : n° du compteur et clé libre
    public static async Task<NumeroOf> AttribuerAsync(OdbcConnection cnx, OdbcTransaction tx, string b, int societe, string enseigne, string categorie,
        int compteGeneral, int compteClient, ModeCleOf modeCle, CancellationToken ct)
    {
        var (numero, cleCompteur) = await GetDossierAsync(cnx, tx, b, societe, enseigne, categorie, compteGeneral, compteClient, ct);
        var cle = await CleLibreAsync(cnx, tx, b, societe, numero, Preferee(modeCle, numero, cleCompteur, compteClient, categorie), ct)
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
