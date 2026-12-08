using Microsoft.Extensions.Hosting;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Donnees;
using NSubstitute;
using Xunit.Abstractions;

namespace NetPrint.Noyau.Tests;

// Lecture PRT000P1 « ligne explicite » (droits nouveaux à refus par défaut : PRTENTRA, familles MCP). Lecture seule.
public class DroitsProgrammesDb2Tests(ITestOutputHelper sortie)
{
    private static DroitsProgrammesDb2 Lecteur()
    {
        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName.Returns("Production");
        return new DroitsProgrammesDb2(BaseDeTest.Configuration, env);
    }

    [FactDb2]
    public async Task Profil_sans_ligne_ni_groupe_donne_null()
    {
        var droits = Lecteur();
        // Profil inventé : absent d'AI00F (donc sans groupe) et sans ligne PRT000P1
        Assert.Null(await droits.LireExplicitesAsync(FamillesMcp.ProgrammeAdministration, "ZZESSAIENT"));
        Assert.Same(OptionsProgramme.Aucune, await droits.LireAsync(FamillesMcp.ProgrammeAdministration, "ZZESSAIENT"));
    }

    // Préséance : la ligne du profil (AUSR = profil) remplace la ligne de son groupe (AUSR à blanc, AGROUP = groupe AI00F du profil).
    // Cas cherchés dans tout PRT000P1, tous programmes confondus ; seuls les cas déterminés sont gardés (profil en majuscules, un
    // seul groupe dans AI00F, lignes personnelles toutes identiques). Aucun cas : constaté dans la sortie, sans échec (non prouvé).
    [FactDb2]
    public async Task La_ligne_du_profil_remplace_celle_de_son_groupe()
    {
        var config = BaseDeTest.Configuration;
        var bib = BaseDb2.Bibliotheque(config);
        var personnelles = new Dictionary<(string Programme, string Profil), List<string>>();
        var groupes = new Dictionary<(string Programme, string Groupe), List<string>>();
        var groupesDuProfil = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        await using (var cnx = BaseDb2.Connexion(config))
        {
            await cnx.OuvrirAsync();
            await using (var cmd = cnx.CreateCommand())
            {
                cmd.CommandText = $"SELECT APGM, AUSR, AGROUP, AOPT01, AOPT02, AOPT03, AOPT04, AOPT05, AOPT06, AOPT07, AOPT08 FROM {bib}.PRT000P1";
                await using var rd = await cmd.ExecuteReaderAsync();
                while (await rd.ReadAsync())
                {
                    var options = string.Join("|", Enumerable.Range(3, 8).Select(i => rd.Texte(i)));
                    var (programme, utilisateur, groupe) = (rd.Texte(0), rd.Texte(1), rd.Texte(2));
                    if (utilisateur != "") Ajouter(personnelles, (programme, utilisateur), options);
                    else if (groupe != "") Ajouter(groupes, (programme, groupe), options);
                }
            }
            await using (var cmd = cnx.CreateCommand())
            {
                cmd.CommandText = $"SELECT RPRF, AGROUP FROM {bib}.AI00F";
                await using var rd = await cmd.ExecuteReaderAsync();
                while (await rd.ReadAsync())
                {
                    var profil = rd.Texte(0).ToUpperInvariant();
                    if (profil == "") continue;
                    if (!groupesDuProfil.TryGetValue(profil, out var g)) groupesDuProfil[profil] = g = [];
                    g.Add(rd.Texte(1));
                }
            }
        }

        var cas = new List<(string Programme, string Profil, string Personnelle, string DuGroupe)>();
        foreach (var ((programme, profil), lignes) in personnelles)
        {
            if (profil != profil.ToUpperInvariant() || lignes.Distinct().Count() > 1) continue;
            if (!groupesDuProfil.TryGetValue(profil, out var g) || g.Count != 1 || g.Single() == "") continue;
            if (!groupes.TryGetValue((programme, g.Single()), out var duGroupe)) continue;
            cas.Add((programme, profil, lignes[0], duGroupe[0]));
        }
        var differents = cas.Count(c => c.Personnelle != c.DuGroupe);
        sortie.WriteLine($"Profils à ligne personnelle dont le groupe a une ligne pour le même programme : {cas.Count} cas, "
                         + $"dont {differents} aux options différentes"
                         + (cas.Count is > 0 and < 30 ? " : " + string.Join(", ", cas.Select(c => $"{c.Programme}/{c.Profil}")) : ""));
        if (differents == 0)
            sortie.WriteLine("Préséance de la ligne du profil sur celle du groupe : non prouvée par les données de NP11F "
                             + (cas.Count == 0 ? "(aucun cas)." : "(options identiques, la réponse ne les distingue pas)."));

        var lecteur = Lecteur();
        var ecarts = new List<string>();
        foreach (var c in cas)
        {
            var lu = await lecteur.LireExplicitesAsync(c.Programme, c.Profil);
            var obtenu = lu is null ? "(aucune ligne)" : string.Join("|", lu.Options);
            if (obtenu != c.Personnelle) ecarts.Add($"{c.Programme}/{c.Profil} : attendu {c.Personnelle} (ligne du profil), obtenu {obtenu}"
                                                   + (obtenu == c.DuGroupe ? " (ligne du groupe)" : ""));
        }
        Assert.True(ecarts.Count == 0, $"La ligne du profil ne remplace pas celle du groupe ({ecarts.Count}) :\n" + string.Join("\n", ecarts));
    }

    private static void Ajouter<TCle>(Dictionary<TCle, List<string>> index, TCle cle, string options) where TCle : notnull
    {
        if (!index.TryGetValue(cle, out var liste)) index[cle] = liste = [];
        liste.Add(options);
    }
}
