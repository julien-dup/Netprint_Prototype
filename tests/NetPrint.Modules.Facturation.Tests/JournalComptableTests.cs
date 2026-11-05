using NetPrint.Modules.Facturation.Contrats;
using NetPrint.Modules.Facturation.Donnees;
using NetPrint.Modules.Facturation.Impressions;
using NetPrint.Modules.Facturation.Services;
using NetPrint.Socle.Documents;
using NetPrint.Socle.Donnees;
using Xunit.Abstractions;

namespace NetPrint.Modules.Facturation.Tests;

public class JournalComptableTests
{
    private static readonly ParametresComptabilisation P = new("02", "03", PrefixeAnnee: true);
    private static readonly CompteComptable Ventes = new(701002, 0), Tva = new(445712, 0);

    private static (EnteteEcritures, PieceComptable, int) F(int numero, DateOnly date, decimal ht, bool avoir = false, int client = 1116,
        int societe = 8)
    {
        var f = new EnteteEcritures(numero, date, avoir, new CompteComptable(411100, client), "CLIENT", ht, 0, 0, 0, ht * 0.2m, date, "", "", 0,
            Tva, "0", null);
        return (f, EcrituresFacture.Calculer(f, [new LigneEcritures(1, "2", "V", "0", ht, 0, Ventes, Tva, 20)], P), societe);
    }

    [Fact]
    public void Sections_par_mois_factures_puis_avoirs_et_recapitulatif_des_comptes()
    {
        var j = JournalComptable.Construire([
            F(3, new DateOnly(2023, 2, 1), 50m),
            F(2, new DateOnly(2023, 1, 20), 30m, avoir: true),
            F(1, new DateOnly(2023, 1, 10), 100m),
            F(4, new DateOnly(2023, 1, 5), 10m, client: 20),
        ], 8, "PRINTOR", regeneration: false, tronque: false);

        Assert.Equal(["2023-1 F", "2023-1 A", "2023-2 F"], j.Sections.Select(s => $"{s.Annee}-{s.Mois} {(s.Avoirs ? "A" : "F")}"));
        var janvier = j.Sections[0];
        Assert.Equal([4, 1], janvier.Lignes.Select(l => l.Numero));      // par date
        Assert.Equal((2, 110m, 22m, 132m), (janvier.Totaux.Nombre, janvier.Totaux.Ht, janvier.Totaux.Tva, janvier.Totaux.Ttc));
        Assert.Equal(["411100 (2 comptes)", "445712", "701002"], janvier.Comptes.Select(c => c.Compte));
        Assert.Equal("Janvier 2023 — factures", janvier.Libelle);
        Assert.Equal("411100 1116", j.Sections[2].Comptes[0].Compte);   // un seul client : son compte

        // Récapitulatif général : débit et crédit cumulés, non compensés (l'avoir crédite le client et débite les ventes)
        var ventes = Assert.Single(j.Comptes, c => c.Compte == "701002");
        Assert.Equal((30m, 160m), (ventes.Debit, ventes.Credit));
        Assert.Equal(j.Comptes.Sum(c => c.Debit), j.Comptes.Sum(c => c.Credit));
        Assert.Equal((4, 0), (j.NombreFactures, j.NombreAnomalies));
        Assert.Equal("23000001", janvier.Lignes[1].Piece);
    }

    [Fact]
    public void Comptes_sans_les_factures_non_comptabilisables_et_par_societe_comptable()
    {
        var (f, _, _) = F(9, new DateOnly(2023, 1, 3), 40m);
        var sansCompte = EcrituresFacture.Calculer(f, [new LigneEcritures(1, "Z", "", "", 40m, 0, null, null, 0)], P);
        var j = JournalComptable.Construire([F(1, new DateOnly(2023, 1, 2), 100m), (f, sansCompte, 8), F(2, new DateOnly(2023, 1, 4), 10m, societe: 31)],
            8, "PRINTOR", false, false);
        Assert.Equal(1, j.NombreAnomalies);
        Assert.Equal([8, 31], j.Sections.Select(s => s.SocieteComptable));
        Assert.Equal("Janvier 2023 — factures (société comptable 31)", j.Sections[1].Libelle);
        Assert.Equal(120m, j.Sections[0].Comptes.Sum(c => c.Debit));     // la facture 9 (anomalie) n'est pas cumulée
        Assert.Equal("Société 31 · 411100 1116", j.Comptes.First(c => c.Compte.StartsWith("Société 31")).Compte);
        Assert.Equal(j.Comptes.Sum(c => c.Debit), j.Comptes.Sum(c => c.Credit));
    }

    [Fact]
    public void Criteres_controles()
    {
        Assert.NotNull(ComptabilisationService.Controler(new CriteresComptabilisation()));
        Assert.NotNull(ComptabilisationService.Controler(new CriteresComptabilisation { Du = new(2023, 2, 1), Au = new(2023, 1, 1) }));
        Assert.NotNull(ComptabilisationService.Controler(new CriteresComptabilisation { NumeroDu = 5, NumeroAu = 1 }));
        Assert.NotNull(ComptabilisationService.Controler(new CriteresComptabilisation { NumeroDu = 1, ComptabiliseesLe = new(2023, 1, 1) }));
        Assert.Null(ComptabilisationService.Controler(new CriteresComptabilisation { Regeneration = true, ComptabiliseesLe = new(2023, 1, 26) }));
        Assert.Null(ComptabilisationService.Controler(new CriteresComptabilisation { NumeroDu = 100 }));
        Assert.Equal("du 01/01/2023 au 31/01/2023, utilisateur DLP",
            ComptabilisationService.Periode(new CriteresComptabilisation { Du = new(2023, 1, 1), Au = new(2023, 1, 31), Profil = " dlp" }));
    }

    [Fact]
    public void Pdf_du_journal_meme_vide()
    {
        var vide = JournalComptable.Construire([], 8, "PRINTOR", false, false);
        Assert.NotEmpty(DocumentsPdf.Generer("j.pdf", new DocumentJournalPartiel(vide, "", DateTime.Now)).Contenu);
    }
}

// Journal partiel des factures réelles de janvier 2023 de la société 8 (lecture seule) : équilibré, PDF produit
public class JournalComptableBaseTests(ITestOutputHelper sortie)
{
    [FactDb2]
    public async Task Journal_de_janvier_2023_equilibre()
    {
        var lu = await new ComptabilisationDb2(BaseDeTest.Configuration).LireAsync(8,
            new SelectionComptabilisation(new DateOnly(2023, 1, 1), new DateOnly(2023, 1, 31), Comptabilisees: true), 2000, default);
        Assert.NotNull(lu);
        var pieces = lu.Value.Factures.Select(f => (f.Entete, EcrituresFacture.Calculer(f.Entete, f.Lignes, lu.Value.Societe.Parametres),
            f.SocieteComptable)).ToList();
        var j = JournalComptable.Construire(pieces, 8, "PRINTOR", regeneration: true, lu.Value.Tronque);
        Assert.Equal(j.Comptes.Sum(c => c.Debit), j.Comptes.Sum(c => c.Credit));
        var pdf = DocumentsPdf.Generer("journal.pdf", new DocumentJournalPartiel(j, "du 01/01/2023 au 31/01/2023", DateTime.Now));
        sortie.WriteLine($"{j.NombreFactures} factures, {j.Sections.Count} sections, {j.Comptes.Count} comptes, PDF {pdf.Contenu.Length / 1024} Ko");
        await File.WriteAllBytesAsync(Path.Combine(Path.GetTempPath(), "journal-partiel-test.pdf"), pdf.Contenu);
    }
}
