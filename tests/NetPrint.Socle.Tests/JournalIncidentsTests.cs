using NetPrint.Socle.Incidents;

namespace NetPrint.Socle.Tests;

// Journal des incidents : lecture de l'exception (lieu, module), fiche et JSON, écriture puis relecture des fichiers
// du jour, répétitions regroupées dans la fiche lisible, rafales abrégées
public class JournalIncidentsTests
{
    private static Exception Lever()
    {
        try
        {
            string? rien = null;
            _ = rien!.Length;
            return new InvalidOperationException("inatteignable");
        }
        catch (Exception e)
        {
            return e;
        }
    }

    [Fact]
    public void L_analyse_trouve_l_erreur_d_origine_son_lieu_et_son_module()
    {
        var i = AnalyseErreur.Creer(new InvalidOperationException("enveloppe", Lever()), DateTimeOffset.Now, "INC-X", "Écran");

        Assert.Equal("NullReferenceException", i.TypeErreur);
        Assert.StartsWith("JournalIncidentsTests.Lever", i.Lieu);
        Assert.Contains("JournalIncidentsTests.cs:", i.Lieu);
        Assert.Equal("Socle", i.Module);
        Assert.Contains("enveloppe", i.Pile);
        Assert.Equal($"NullReferenceException@{i.Lieu}", i.Empreinte);
    }

    [Theory]
    [InlineData("NetPrint.Modules.Ventes.Moteur", "Ventes")]
    [InlineData("NetPrint.Noyau.Tiers", "Noyau")]
    [InlineData("NetPrint.Web.Commun", "Web")]
    [InlineData("Microsoft.AspNetCore.Server", "")]
    public void Le_module_se_lit_dans_l_espace_de_noms(string espace, string module) =>
        Assert.Equal(module, AnalyseErreur.Module(espace));

    [Fact]
    public void La_fiche_raconte_et_le_rapport_pour_Claude_contient_le_json()
    {
        var le = new DateTimeOffset(2026, 11, 17, 11, 19, 42, TimeSpan.FromHours(1));
        var i = AnalyseErreur.Creer(Lever(), le, "INC-20261117-111942-A3", "Écran");
        i.Societe = 11;
        i.NomSociete = "SMIC";
        i.Utilisateur = "NP11";
        i.Ecran = "Devis";
        i.Adresse = "/ventes/devis/nouveau?cli=13251";
        i.Actions = [new ActionUtilisateur(le.AddSeconds(-12), "clique « Suivant »")];
        i.Anomalies = ["Référentiel des devis : Opération ABC 12 non trouvée"];

        var fiche = FormatIncident.Fiche(i);
        Assert.Contains("société 11 (SMIC)", fiche);
        Assert.Contains("utilisateur NP11", fiche);
        Assert.Contains("Écran : Devis · /ventes/devis/nouveau?cli=13251", fiche);
        Assert.Contains("11:19:30 clique « Suivant »", fiche);
        Assert.Contains("← plantage", fiche);
        Assert.Contains("Opération ABC 12 non trouvée", fiche);

        var rapport = FormatIncident.PourClaude(i, 3);
        Assert.Contains("```json", rapport);
        Assert.Contains("3 fois", rapport);
        Assert.Contains("\"Societe\": 11", rapport);
        Assert.Contains("« Suivant »", rapport);   // accents et guillemets lisibles, pas de «

        var relu = FormatIncident.LireJson(FormatIncident.Json(i));
        Assert.NotNull(relu);
        Assert.Equal(i.Numero, relu.Numero);
        Assert.Equal("clique « Suivant »", Assert.Single(relu.Actions).Texte);
        Assert.Null(FormatIncident.LireJson("{ ligne tronquée"));
    }

    [Fact]
    public async Task Les_incidents_sont_ecrits_puis_relus_et_les_repetitions_regroupees()
    {
        var dossier = Path.Combine(Path.GetTempPath(), "netprint-journal-" + Guid.NewGuid().ToString("N"));
        try
        {
            var journal = new JournalIncidents(new ReglagesJournal(dossier, 90, []));
            await journal.StartAsync(CancellationToken.None);
            var le = DateTimeOffset.Now;
            for (var n = 0; n < 3; n++)
            {
                var i = AnalyseErreur.Creer(Lever(), le.AddSeconds(n), journal.NouveauNumero(le.AddSeconds(n)), "Écran");
                i.Societe = 11;
                journal.Enregistrer(i);
            }
            await journal.StopAsync(CancellationToken.None);

            var jour = DateOnly.FromDateTime(le.LocalDateTime);
            var lus = await journal.LireAsync(jour, jour);
            Assert.Equal(3, lus.Count);
            Assert.All(lus, i => Assert.Equal(11, i.Societe));
            Assert.True(lus[0].Le >= lus[2].Le);   // du plus récent au plus ancien

            var texte = File.ReadAllText(Path.Combine(dossier, $"incidents-{jour:yyyy-MM-dd}.txt"));
            Assert.Equal(2, texte.Split("même erreur que").Length - 1);   // une fiche complète, deux lignes courtes

            Assert.Equal(lus[1].Numero, (await journal.TrouverAsync(lus[1].Numero))?.Numero);
            Assert.Null(journal.DerniereErreurEcriture);
        }
        finally
        {
            if (Directory.Exists(dossier)) Directory.Delete(dossier, true);
        }
    }

    [Fact]
    public async Task Une_rafale_de_la_meme_erreur_est_abregee_au_dela_de_vingt_par_minute()
    {
        var dossier = Path.Combine(Path.GetTempPath(), "netprint-journal-" + Guid.NewGuid().ToString("N"));
        try
        {
            var journal = new JournalIncidents(new ReglagesJournal(dossier, 90, []));
            await journal.StartAsync(CancellationToken.None);
            var le = new DateTimeOffset(DateTime.Now.Date.AddHours(12));
            for (var n = 0; n < 25; n++) journal.Enregistrer(AnalyseErreur.Creer(Lever(), le, journal.NouveauNumero(le), "Écran"));
            await journal.StopAsync(CancellationToken.None);

            var lus = await journal.LireAsync(DateOnly.FromDateTime(le.LocalDateTime), DateOnly.FromDateTime(le.LocalDateTime));
            Assert.Equal(25, lus.Count);
            Assert.Equal(5, lus.Count(i => i.Abrege));
            Assert.All(lus.Where(i => i.Abrege), i => Assert.Equal("", i.Pile));
        }
        finally
        {
            if (Directory.Exists(dossier)) Directory.Delete(dossier, true);
        }
    }

    [Fact]
    public void Sans_profils_listes_tout_le_monde_ouvre_l_ecran_sinon_les_profils_listes()
    {
        Assert.True(new ReglagesJournal("x", 90, []).Autorise("NP11"));
        var reglages = new ReglagesJournal("x", 90, ["NP11"]);
        Assert.True(reglages.Autorise("np11"));
        Assert.False(reglages.Autorise("CLIENT"));
    }
}
