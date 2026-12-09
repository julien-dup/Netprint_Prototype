using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Donnees;
using NSubstitute;
using Xunit.Abstractions;

namespace NetPrint.Noyau.Tests.Droits;

// Preuve, sur NP11F (lecture seule), que le droit d'un profil sur une société rendu par la source des droits (position
// « Ancien ») est celui de l'ancienne lecture (DroitsSocietesDb2, retirée le 09/12/2026). La règle de référence est récrite
// ici d'après ce code, sans réutiliser le code testé : pour le programme « STEssss », la ligne PRT000P1 du profil (AGROUP à
// blanc, AUSR = profil) ; sinon celle de son groupe AI00F.AGROUP (AUSR à blanc) ; interdite quand AOPT01 vaut « ** » ; pas de
// ligne : autorisée. Une ligne à profil et groupe renseignés est ignorée (ce n'est pas la règle standard des programmes) ;
// ces lignes sont comptées dans la sortie.
public class EquivalenceSocietesTests(ITestOutputHelper sortie)
{
    private sealed record Ligne(string Programme, string Utilisateur, string Groupe, string Total);

    [FactDb2]
    public async Task Le_droit_sur_une_societe_repond_comme_l_ancienne_lecture()
    {
        var config = BaseDeTest.Configuration;
        var bib = BaseDb2.Bibliotheque(config);
        var lignes = new List<Ligne>();
        var groupes = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        await using (var cnx = BaseDb2.Connexion(config))
        {
            await cnx.OuvrirAsync();
            await using (var cmd = cnx.CreateCommand())
            {
                cmd.CommandText = $"SELECT APGM, AUSR, AGROUP, AOPT01 FROM {bib}.PRT000P1 WHERE APGM LIKE 'STE%'";
                await using var rd = await cmd.ExecuteReaderAsync();
                while (await rd.ReadAsync())
                    lignes.Add(new(rd.Texte(0), rd.Texte(1).ToUpperInvariant(), rd.Texte(2), rd.Texte(3)));
            }
            await using (var cmd = cnx.CreateCommand())
            {
                cmd.CommandText = $"SELECT RPRF, AGROUP FROM {bib}.AI00F";
                await using var rd = await cmd.ExecuteReaderAsync();
                while (await rd.ReadAsync())
                {
                    var profil = rd.Texte(0).ToUpperInvariant();
                    if (profil == "") continue;
                    if (!groupes.TryGetValue(profil, out var g)) groupes[profil] = g = [];
                    g.Add(rd.Texte(1));
                }
            }
        }

        // Sociétés qui ont au moins une ligne « STEssss », plus deux sans aucune ligne (réponse « pas de ligne »)
        var societes = lignes.Select(l => int.TryParse(l.Programme[3..], out var n) && l.Programme.Length == 7 ? n : 0).Where(n => n > 0).Distinct().Order().ToList();
        var avecLigne = societes.Count;
        societes.AddRange(Enumerable.Range(1, 9999).Where(n => !societes.Contains(n)).Take(2));

        // Réponses candidates de l'ancienne lecture : plusieurs si elle était indéterminée (FETCH FIRST 1 ROW ONLY sans ordre)
        HashSet<bool> Attendu(int societe, string profil)
        {
            var programme = SourceDroitsAncienne.ProgrammeSociete(societe);
            var duProfil = lignes.Where(l => l.Programme == programme && l.Groupe == "" && l.Utilisateur == profil).ToList();
            if (duProfil.Count > 0) return [.. duProfil.Select(l => l.Total != "**")];
            var reponses = new HashSet<bool>();
            foreach (var groupe in groupes[profil])
            {
                var duGroupe = groupe == "" ? [] : lignes.Where(l => l.Programme == programme && l.Groupe == groupe && l.Utilisateur == "").ToList();
                if (duGroupe.Count == 0) reponses.Add(true);
                else foreach (var l in duGroupe) reponses.Add(l.Total != "**");
            }
            return reponses;
        }

        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName.Returns("Production");
        var source = new SourceDroitsAncienne(Substitute.For<IDroitsProgrammes>(), Substitute.For<IPorteeAncienne>(), new SocietesAnciennesDb2(config, env));
        var chrono = Stopwatch.StartNew();
        var ecarts = new List<string>();
        var refusVus = new List<string>();
        int compares = 0, refuses = 0, indetermines = 0;
        foreach (var societe in societes)
            foreach (var profil in groupes.Keys.Order(StringComparer.Ordinal))
            {
                var attendu = Attendu(societe, profil);
                if (attendu.Count > 1) { indetermines++; continue; }
                var obtenu = await source.SocieteAutoriseeAsync(profil, societe, default);
                compares++;
                if (!obtenu) { refuses++; refusVus.Add($"{societe}/{profil}"); }
                if (obtenu != attendu.Single()) ecarts.Add($"société {societe}, profil {profil}, attendu {attendu.Single()}, obtenu {obtenu}");
            }

        var mixtes = lignes.Count(l => l.Utilisateur != "" && l.Groupe != "");
        sortie.WriteLine($"Lignes STE de PRT000P1 : {lignes.Count} ({lignes.Count(l => l.Utilisateur != "" && l.Groupe == "")} de profil, "
                         + $"{lignes.Count(l => l.Utilisateur == "" && l.Groupe != "")} de groupe, {mixtes} à profil et groupe renseignés)");
        sortie.WriteLine($"Sociétés comparées : {societes.Count} (dont {avecLigne} avec une ligne STE) x {groupes.Count} profils = {compares} comparaisons "
                         + $"en {chrono.Elapsed.TotalSeconds:F0} s ; {refuses} refus ; {indetermines} indéterminée(s) dans l'ancienne lecture, non comparée(s)");

        sortie.WriteLine("Refus : " + string.Join(", ", refusVus));

        Assert.True(compares > 0 && refuses > 0, "La preuve ne vaut que si des sociétés sont réellement refusées sur la base.");
        Assert.True(ecarts.Count == 0, "Écarts avec l'ancienne lecture :\n" + string.Join("\n", ecarts.Take(50)));
    }
}
