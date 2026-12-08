using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Utilisateurs;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;
using NetPrint.Tests.Droits;
using NSubstitute;
using Xunit.Abstractions;

namespace NetPrint.Modules.Ventes.Tests.Commandes;

// Preuve, sur NP11F (lecture seule), que les droits des commandes rendent la même réponse que les anciennes tables :
// PRT000P1 (+ AI00F pour le groupe) et B000F (représentant imposé). Les réponses de référence sont calculées en mémoire par
// EquivalenceAncienne, sans réutiliser le code testé. Un écart est un défaut de la traduction, pas du test.
public class EquivalenceCommandesTests(ITestOutputHelper sortie)
{
    private static readonly int[] SocietesPortee = [1, 8, 25];
    private static readonly string[] ProgrammesComptes = ["DOS500C", "DOS901", "DOS500", "DOSMEN", "PCTABBORDE"];

    private static IReadOnlyList<Droit> Droits => DroitsCommandesCatalogue.Commandes.Concat(DroitsCommandesCatalogue.Edi).ToList();

    private static SourceDroitsAncienne Source()
    {
        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName.Returns("Production");
        return new SourceDroitsAncienne(new DroitsProgrammesDb2(BaseDeTest.Configuration, env), new PorteeAncienneDb2(BaseDeTest.Configuration));
    }

    private sealed record ResultatDroits(EquivalenceAncienne Eq, IReadOnlyList<string> Profils, List<string> Ecarts, List<string> Ignores, int Compares, double Secondes);

    private async Task<ResultatDroits> ComparerDroitsAsync()
    {
        var programmes = Droits.SelectMany(EquivalenceAncienne.ProgrammesDuDroit).Concat(ProgrammesComptes).Distinct().ToArray();
        var eq = await EquivalenceAncienne.ChargerAsync(BaseDeTest.Configuration, programmes);
        var profils = await eq.ProfilsAsync();
        var source = Source();

        // Comptages à rapporter (pas des échecs)
        sortie.WriteLine("Lignes PRT000P1 avec AUSR et AGROUP renseignés : " + string.Join(", ",
            ProgrammesComptes.Select(p => $"{p} = {eq.LignesPersonnelleEtGroupe().GetValueOrDefault(p)}")));
        var exposes = eq.ProfilsExposesALAncienneLecture("DOS500C", "DOS901");
        sortie.WriteLine($"Profils sans ligne personnelle dont le groupe porte une ligne avec AUSR renseigné (DOS500C ou DOS901) : {exposes.Count}"
                         + (exposes.Count < 30 ? " : " + string.Join(", ", exposes) : ""));

        // Tous les profils d'AI00F ; les comparaisons indéterminées (plusieurs lignes aux réponses différentes) sont exclues et listées
        var ecarts = new List<string>();
        var ignores = new List<string>();
        int compares = 0;
        var chrono = Stopwatch.StartNew();
        foreach (var profil in profils)
        {
            var utilisateur = new UtilisateurConnecte(profil, 8, "Société 8", 0);
            foreach (var droit in Droits)
            {
                if (eq.Ambigu(droit, profil)) { ignores.Add($"{profil}/{droit.Code}"); continue; }
                var attendu = eq.Permis(droit, profil);
                var obtenu = await source.PeutAsync(utilisateur, droit, default);
                compares++;
                if (attendu != obtenu) ecarts.Add($"{profil}, {droit.Code}, attendu {attendu}, obtenu {obtenu}");
            }
        }
        sortie.WriteLine($"Profils d'AI00F comparés : {profils.Count} (x {Droits.Count} droits = {compares} comparaisons) en {chrono.Elapsed.TotalSeconds:F0} s");
        if (ignores.Count > 0) sortie.WriteLine($"Comparaisons exclues (lecture d'origine indéterminée, {ignores.Count}) : {string.Join(", ", ignores)}");
        return new(eq, profils, ecarts, ignores, compares, chrono.Elapsed.TotalSeconds);
    }

    [FactDb2]
    public async Task Les_droits_des_commandes_repondent_comme_PRT000P1()
    {
        var r = await ComparerDroitsAsync();
        Assert.True(r.Ecarts.Count == 0, $"{r.Ecarts.Count} écart(s) (profil, droit, attendu, obtenu) :\n" + string.Join("\n", r.Ecarts));
    }

    // L'équivalence n'est prouvée que si les données contiennent un cas de chaque sorte : sinon ce test le dit
    [FactDb2]
    public async Task Les_donnees_couvrent_les_cas_des_droits_des_commandes()
    {
        var eq = await EquivalenceAncienne.ChargerAsync(BaseDeTest.Configuration, ProgrammesComptes);
        var profils = await eq.ProfilsAsync();
        var manques = new List<string>();
        if (!profils.Any(p => eq.ALignePersonnelle("DOS500C", p) && eq.ALigneDeGroupe("DOS500C", p)))
            manques.Add("profil avec ligne personnelle et ligne de groupe sur DOS500C");
        if (!profils.Any(p => eq.Reference("DOS500C", p) is null)) manques.Add("profil sans aucune ligne DOS500C");
        if (!profils.Any(p => eq.Reference("DOS901", p) is not null)) manques.Add("profil avec une ligne DOS901");
        if (!profils.Any(p => eq.Reference("DOS901", p) is null)) manques.Add("profil sans ligne DOS901");
        Assert.True(manques.Count == 0, "Cas absents des données de NP11F, l'équivalence n'est pas prouvée pour : " + string.Join(" ; ", manques));
    }

    // Lecture directe de B000F, SQL recopié de l'ancienne lecture (TiersDb2) : en une fois, pour toutes les sociétés
    private static async Task<Dictionary<(int, string), List<(bool Limite, int Representant)>>> LireB000FAsync()
    {
        var config = BaseDeTest.Configuration;
        var lignes = new Dictionary<(int, string), List<(bool, int)>>();
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OuvrirAsync();
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = $"SELECT RSOC, IPROF, RREPR, ILIMIT FROM {BaseDb2.Bibliotheque(config)}.B000F WHERE ITAG <> '*'";
        await using var rd = await cmd.ExecuteReaderAsync();
        while (await rd.ReadAsync())
        {
            var profil = rd.Texte(1).ToUpperInvariant();
            if (profil == "") continue;
            var cle = (rd.Entier(0), profil);
            if (!lignes.TryGetValue(cle, out var liste)) lignes[cle] = liste = [];
            liste.Add((rd.Texte(3) == "O", rd.Entier(2)));
        }
        return lignes;
    }

    private sealed record ResultatPortee(List<string> Ecarts, int Compares, int Limites, int Absents);

    private async Task<ResultatPortee> ComparerPorteeAsync()
    {
        var config = BaseDeTest.Configuration;
        var eq = await EquivalenceAncienne.ChargerAsync(config, "DOS500C");
        var b000f = await LireB000FAsync();
        var profils = (await eq.ProfilsAsync()).Concat(b000f.Keys.Select(k => k.Item2)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var source = Source();
        var droit = DroitsCommandesCatalogue.Commandes.Single(d => d.Code == DroitsCommandesCatalogue.Acceder);
        Assert.True(droit.SensiblePortee);

        var ecarts = new List<string>();
        var indetermines = new List<string>();
        int compares = 0, limites = 0, absents = 0;
        var chrono = Stopwatch.StartNew();
        foreach (var societe in SocietesPortee)
            foreach (var profil in profils)
            {
                Portee attendu;
                if (!b000f.TryGetValue((societe, profil), out var lignes)) { attendu = Portee.Tout; absents++; }
                else if (lignes.Distinct().Count() > 1) { indetermines.Add($"{societe}/{profil}"); continue; }
                else
                {
                    attendu = lignes[0].Limite ? new Portee(true, lignes[0].Representant) : Portee.Tout;
                    if (lignes[0].Limite) limites++;
                }
                var obtenu = await source.PorteeAsync(new UtilisateurConnecte(profil, societe, "Société " + societe, 0), droit, default);
                compares++;
                if (attendu != obtenu) ecarts.Add($"société {societe}, profil {profil}, attendu {attendu}, obtenu {obtenu}");
            }
        sortie.WriteLine($"Portée : {profils.Count} profils x {SocietesPortee.Length} sociétés, {compares} comparés ({limites} limités, {absents} absents de B000F) en {chrono.Elapsed.TotalSeconds:F0} s");
        if (indetermines.Count > 0)
            sortie.WriteLine($"Exclus : plusieurs lignes B000F aux réponses différentes (lecture d'origine indéterminée), {indetermines.Count} : {string.Join(", ", indetermines)}");
        return new(ecarts, compares, limites, absents);
    }

    [FactDb2]
    public async Task La_portee_des_commandes_repond_comme_B000F()
    {
        var r = await ComparerPorteeAsync();
        Assert.True(r.Ecarts.Count == 0, $"{r.Ecarts.Count} écart(s) :\n" + string.Join("\n", r.Ecarts));
    }

    // Les données doivent contenir un profil limité (non indéterminé) et un profil absent de B000F, sinon la portée n'est pas prouvée
    [FactDb2]
    public async Task Les_donnees_couvrent_les_cas_de_portee_des_commandes()
    {
        var r = await ComparerPorteeAsync();
        var manques = new List<string>();
        if (r.Limites == 0) manques.Add("profil limité (ILIMIT = 'O', ligne unique ou sans réponses divergentes) pour les sociétés 1, 8 et 25");
        if (r.Absents == 0) manques.Add("profil absent de B000F");
        Assert.True(manques.Count == 0, "Cas absents des données de NP11F, la portée n'est pas prouvée pour : " + string.Join(" ; ", manques));
    }
}
