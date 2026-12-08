using Microsoft.Extensions.Configuration;
using NetPrint.Socle.Donnees;

namespace NetPrint.Noyau.Droits.Reprise;

// =====================================================================
// Photographie de l'ancien système de droits, lue en une fois pour la reprise : profils (AI00F), lignes de droits
// (PRT000P1, dont les « STEssss » des sociétés), représentants des profils (B000F) et sociétés (AA0007).
// La reprise travaille sur cette photographie ; son rapport d'écarts, lui, interroge les vrais lecteurs de l'application.
// =====================================================================
// SocieteParDefaut = AI00F.ACSOC (société proposée au profil à la connexion)
public sealed record ProfilAncien(string Profil, string Nom, string Groupe, int SocieteParDefaut = 0, string Initiales = "",
    bool Fabricant = false, string Mel = "", string MelExterne = "");

// Ligne PRT000P1 : Profil (AUSR) et Groupe (AGROUP) tels que lus, les 8 options (« ** » = interdit)
public sealed record LigneDroitsAncienne(string Profil, string Groupe, string Programme, IReadOnlyList<string> Options)
{
    public bool Interdit(int rang) => Options.Count >= rang && Options[rang - 1] == "**";

    public bool AUneInterdiction => Options.Contains("**");
}

// Ligne B000F d'un profil (lignes non supprimées) : Limite = ILIMIT à « O »
public sealed record RepresentantAncien(int Societe, string Profil, int Representant, bool Limite);

public sealed record SocieteAncienne(int Numero, string Nom);

public sealed class AncienSysteme
{
    public required IReadOnlyList<ProfilAncien> Profils { get; init; }
    public required IReadOnlyList<LigneDroitsAncienne> Lignes { get; init; }
    public required IReadOnlyList<RepresentantAncien> Representants { get; init; }
    public required IReadOnlyList<SocieteAncienne> Societes { get; init; }

    public static string ProgrammeSociete(int societe) => NetPrint.Noyau.Societes.DroitsSocietesDb2.Programme(societe);

    // Règle standard de lecture d'une ligne : celle du profil, sinon celle de son groupe sans profil, sinon aucune
    public LigneDroitsAncienne? Ligne(string programme, string profil, string groupe) =>
        (profil == "" ? null : Lignes.FirstOrDefault(l => l.Programme == programme && l.Profil == profil))
        ?? (groupe == "" ? null : Lignes.FirstOrDefault(l => l.Programme == programme && l.Profil == "" && l.Groupe == groupe));

    // Ligne « STEssss » d'une société : comme DroitsSocietesDb2, la ligne du profil se lit sans groupe (une ligne à profil
    // et groupe remplis est ignorée), sinon celle de son groupe sans profil
    public LigneDroitsAncienne? LigneSociete(int societe, string profil, string groupe)
    {
        var programme = ProgrammeSociete(societe);
        return Lignes.FirstOrDefault(l => l.Programme == programme && l.Profil == profil && l.Groupe == "")
               ?? (groupe == "" ? null : Lignes.FirstOrDefault(l => l.Programme == programme && l.Profil == "" && l.Groupe == groupe));
    }
}

// Lecture de la photographie sur DB2 (lecture seule) ; réservée à la reprise : les modules passent par IDroits
internal sealed class LectureAncienSystemeDb2(IConfiguration config)
{
    public async Task<AncienSysteme> LireAsync(CancellationToken ct = default)
    {
        var b = BaseDb2.Bibliotheque(config);
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync(ct);

        async Task<List<T>> ListeAsync<T>(string sql, Func<System.Data.Common.DbDataReader, T> ligne)
        {
            await using var cmd = cnx.CreateCommand();
            cmd.CommandText = sql;
            await using var rd = await cmd.ExecuteReaderAsync(ct);
            var liste = new List<T>();
            while (await rd.ReadAsync(ct)) liste.Add(ligne(rd));
            return liste;
        }

        var profils = await ListeAsync($"SELECT RPRF, ACNOM, AGROUP, ACSOC, ACINI, ACFAB, ACMEL, ACMELE FROM {b}.AI00F ORDER BY RPRF",
            rd => new ProfilAncien(rd.Texte(0).ToUpperInvariant(), rd.Texte(1), rd.Texte(2).ToUpperInvariant(), rd.Entier(3), rd.Texte(4),
                rd.Texte(5) == "O", rd.Texte(6), rd.Texte(7)));
        var lignes = await ListeAsync(
            $"SELECT AUSR, AGROUP, APGM, AOPT01, AOPT02, AOPT03, AOPT04, AOPT05, AOPT06, AOPT07, AOPT08 FROM {b}.PRT000P1 ORDER BY APGM, AUSR, AGROUP",
            rd => new LigneDroitsAncienne(rd.Texte(0).ToUpperInvariant(), rd.Texte(1).ToUpperInvariant(), rd.Texte(2),
                [.. Enumerable.Range(3, 8).Select(rd.Texte)]));
        var representants = await ListeAsync(
            $"SELECT RSOC, IPROF, RREPR, ILIMIT FROM {b}.B000F WHERE IPROF <> ' ' AND ITAG <> '*' ORDER BY RSOC, IPROF, RREPR",
            rd => new RepresentantAncien(rd.Entier(0), rd.Texte(1).ToUpperInvariant(), rd.Entier(2), rd.Texte(3) == "O"));
        var societes = await ListeAsync($"SELECT RSOC, SRS FROM {b}.AA0007 ORDER BY RSOC", rd => new SocieteAncienne(rd.Entier(0), rd.Texte(1)));

        return new AncienSysteme { Profils = profils, Lignes = lignes, Representants = representants, Societes = societes };
    }
}
