using NetPrint.Modules.Facturation.Donnees;
using NetPrint.Modules.Facturation.Services;
using NetPrint.Socle.Donnees;
using Xunit.Abstractions;

namespace NetPrint.Modules.Facturation.Tests;

public class EcrituresFactureTests
{
    private static readonly ParametresComptabilisation P = new("02", "03", PrefixeAnnee: true);
    private static readonly CompteComptable Client = new(411100, 1116), Ventes = new(701002, 0), Tva = new(445712, 0), Escompte = new(665002, 0);

    private static EnteteEcritures F(decimal ht, decimal tva, decimal escompte = 0, decimal portTaxable = 0, bool avoir = false) =>
        new(11316, new DateOnly(2023, 1, 25), avoir, Client, "SERTIP", ht, portTaxable, 0, escompte, tva, new DateOnly(2023, 2, 28), "56", "",
            4, Tva, "0", Escompte);

    private static LigneEcritures L(string type, decimal montant, int element = 1, string code = "2", CompteComptable? compte = null,
        decimal taux = 20) => new(element, code, type, "0", montant, 0, compte ?? Ventes, Tva, taux);

    private static string Texte(PieceComptable p) =>
        string.Join(" | ", p.Ecritures.Select(e => FormattableString.Invariant($"{e.Compte} {e.Sens} {e.Montant:0.00}")));

    [Fact]
    public void Facture_avec_escompte_comme_en_comptabilite()
    {
        // Facture 11316 de la société 8 (janvier 2023) : écritures relevées dans ANA200
        var p = EcrituresFacture.Calculer(F(1218.00m, 238.73m, escompte: 24.36m), [L("V", 1218.00m)], P);
        Assert.Equal("411100 1116 D 1432.37 | 665002 D 24.36 | 445712 C 238.73 | 701002 C 1218.00", Texte(p));
        Assert.True(p.Comptabilisable);
        Assert.Equal((p.Debit, "02", "23011316", "Fac SERTIP"), (p.Credit, p.Journal, p.Piece, p.Libelle));
        Assert.Equal(new DateOnly(2023, 2, 28), p.Echeance);
    }

    [Fact]
    public void Avoir_sens_inverses_et_echeance_a_sa_date()
    {
        var p = EcrituresFacture.Calculer(F(100m, 20m, avoir: true), [L("V", 100m)], P);
        Assert.Equal("411100 1116 C 120.00 | 445712 D 20.00 | 701002 D 100.00", Texte(p));
        Assert.Equal(("03", "Av. SERTIP", new DateOnly(2023, 1, 25)), (p.Journal, p.Libelle, p.Echeance));
    }

    [Fact]
    public void Facture_negative_client_au_credit_en_positif()
    {
        // Remise plus forte que la vente : HT −50, TVA −10 ⇒ client 60 au crédit, ventes et TVA au débit
        var p = EcrituresFacture.Calculer(F(-50m, -10m), [L("V", 100m), L("R", 150m)], P);
        Assert.Equal("411100 1116 C 60.00 | 445712 D 10.00 | 701002 D 50.00", Texte(p));
        Assert.True(p.Comptabilisable);
    }

    [Fact]
    public void Ventes_cumulees_par_compte_remise_sur_la_derniere_vente_de_l_element()
    {
        var autre = new CompteComptable(701182, 0);
        var p = EcrituresFacture.Calculer(F(250m, 50m), [
            L("V", 100m), L("V", 50m, compte: autre), L("R", 10m),       // remise sur 701182
            L("V", 110m, element: 2), L("T", 0m, element: 2, code: "9"),
        ], P);
        Assert.Equal("411100 1116 D 300.00 | 445712 C 50.00 | 701002 C 210.00 | 701182 C 40.00", Texte(p));
        Assert.True(p.Comptabilisable);
    }

    [Fact]
    public void Port_taxable_a_un_autre_taux_deux_ecritures_de_tva()
    {
        // HT 100 à 20 % (20,00), port 10 à 5,5 % (0,55) : TVA de la facture 20,55
        var port = new CompteComptable(708500, 0);
        var tvaPort = new CompteComptable(445711, 0);
        var p = EcrituresFacture.Calculer(F(100m, 20.55m, portTaxable: 10m), [
            L("V", 100m), new LigneEcritures(1, "P", "P", "2", 10m, 0, port, tvaPort, 5.5m),
        ], P);
        Assert.Equal("411100 1116 D 130.55 | 445712 C 20.00 | 701002 C 100.00 | 708500 C 10.00 | 445711 C 0.55", Texte(p));
        Assert.True(p.Comptabilisable);
    }

    [Fact]
    public void Anomalies_au_lieu_de_lignes_ignorees()
    {
        var p = EcrituresFacture.Calculer(F(100m, 20m), [new LigneEcritures(1, "Z", "", "", 100m, 0, null, null, 0)], P);
        Assert.False(p.Comptabilisable);
        Assert.Contains(p.Anomalies, a => a.Contains("« Z » inconnu"));

        var sansCompte = EcrituresFacture.Calculer(F(100m, 20m), [L("V", 100m) with { CompteCodeVente = null }], P);
        Assert.Contains(sansCompte.Anomalies, a => a.Contains("Pas de compte de vente"));

        var remiseSeule = EcrituresFacture.Calculer(F(-10m, -2m), [L("R", 10m)], P);
        Assert.Contains(remiseSeule.Anomalies, a => a.Contains("sans ligne de vente"));
    }

    [Fact]
    public void Compte_a_zero_refuse_et_ligne_negative_dans_l_autre_sens()
    {
        var zero = EcrituresFacture.Calculer(F(100m, 20m), [L("V", 100m, compte: new CompteComptable(0, 0))], P);
        Assert.Contains(zero.Anomalies, a => a.Contains("Pas de compte de vente"));

        // Frais négatif (type autre que V, R, T) : écrit au débit d'une facture
        var frais = new CompteComptable(708800, 0);
        var p = EcrituresFacture.Calculer(F(100m, 20m) with { PortExonere = -15m }, [L("V", 100m), L("E", -15m, code: "E", compte: frais)], P);
        Assert.Equal("411100 1116 D 105.00 | 445712 C 20.00 | 701002 C 100.00 | 708800 D 15.00", Texte(p));
        Assert.True(p.Comptabilisable);
    }

    [Fact]
    public void Compte_de_l_article_prioritaire()
    {
        var p = EcrituresFacture.Calculer(F(100m, 20m), [L("V", 100m) with { CompteArticle = 701999 }], P);
        Assert.Contains(p.Ecritures, e => e.Compte == new CompteComptable(701999, 0) && e.Montant == 100m);
    }
}

// Écritures recalculées et comparées à celles intégrées en comptabilité (ANA200), en lecture seule :
//   - société 8, factures 2023 comptabilisées par l'AS400 : bibliothèque ANA11FPPG (exercice 2023) ;
//   - société 31, factures 2025-2026 (non marquées comptabilisées dans NP11F de test) : bibliothèque ANA11FPET.
public class EcrituresFactureBaseTests(ITestOutputHelper sortie)
{
    [FactDb2]
    public async Task Societe_8_identique_a_la_comptabilite()
    {
        // Quatre mois de 2023 : factures et avoirs, avec et sans escompte
        var selections = new[] { 1, 4, 7, 11 }.Select(m => new DateOnly(2023, m, 1))
            .Select(d => new SelectionComptabilisation(d, d.AddMonths(1).AddDays(-1), Comptabilisees: true)).ToList();
        await ComparerAsync(8, "ANA11FPPG", selections, 300);
    }

    [FactDb2]
    public async Task Societe_31_identique_a_la_comptabilite() =>
        await ComparerAsync(31, "ANA11FPET", [new SelectionComptabilisation(new DateOnly(2025, 1, 1), new DateOnly(2026, 12, 31))], 500);

    private async Task ComparerAsync(int numeroSociete, string bibCompta, IReadOnlyList<SelectionComptabilisation> selections, int maxi)
    {
        var donnees = new ComptabilisationDb2(BaseDeTest.Configuration);
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        var societe = await donnees.SocieteAsync(cnx, numeroSociete, default);
        Assert.NotNull(societe);
        var factures = new List<FactureAComptabiliser>();
        foreach (var selection in selections)
            factures.AddRange((await donnees.FacturesAsync(cnx, numeroSociete, societe, selection, maxi, default)).Factures);
        Assert.NotEmpty(factures);
        sortie.WriteLine($"Société {numeroSociete} : {factures.Count(f => f.Entete.Avoir)} avoirs, {factures.Count(f => f.Entete.Escompte != 0)} avec escompte, "
            + $"{factures.Count(f => f.Entete.PortTaxable != 0)} avec port taxable, {factures.Count(f => f.Entete.PortExonere != 0)} avec port exonéré");

        // Écritures de la comptabilité sur la période, par n° de pièce (journal compris)
        var (du, au) = (factures.Min(f => f.Entete.Date), factures.Max(f => f.Entete.Date));
        var compta = new Dictionary<string, List<string>>();
        var journaux = new Dictionary<string, string>();
        await using (var cmd = cnx.CreateCommand())
        {
            cmd.CommandText = $"""
                SELECT MPIEC, MGEN, MAUX, MSENS, MMEUR, MJAL FROM {bibCompta}.ANA200
                WHERE RSOC = ? AND MFOLIO = 'PRT' AND MECR = 'EB' AND MDATO BETWEEN ? AND ?
                """;
            foreach (var v in new object[] { factures[0].SocieteComptable, BaseDb2.AAAAMMJJ(du), BaseDb2.AAAAMMJJ(au) }) BaseDb2.Valeur(cmd.Parameters, v);
            await using var rd = await cmd.ExecuteReaderAsync();
            while (await rd.ReadAsync())
            {
                var piece = $"{rd.GetValue(0)}".Trim();
                if (!compta.TryGetValue(piece, out var l)) compta[piece] = l = [];
                journaux[piece] = $"{rd.GetValue(5)}".Trim();
                l.Add($"{new CompteComptable(Convert.ToInt32(rd.GetValue(1)), Convert.ToInt32(rd.GetValue(2)))} {$"{rd.GetValue(3)}".Trim()} {Convert.ToDecimal(rd.GetValue(4)):0.00}");
            }
        }

        int identiques = 0, absentes = 0, anomalies = 0;
        var ecarts = new List<string>();
        var autresJournaux = new List<string>();
        foreach (var f in factures)
        {
            var p = EcrituresFacture.Calculer(f.Entete, f.Lignes, societe.Parametres);
            if (!p.Comptabilisable) { anomalies++; ecarts.Add($"{p.Piece} : {string.Join(" ; ", p.Anomalies)}"); continue; }
            if (!compta.TryGetValue(p.Piece, out var attendu)) { absentes++; continue; }
            var calcule = p.Ecritures.Select(e => $"{e.Compte} {e.Sens} {e.Montant:0.00}").Order().ToList();
            if (journaux[p.Piece] != p.Journal) autresJournaux.Add($"{p.Piece} : journal {p.Journal} ≠ compta {journaux[p.Piece]}");
            if (calcule.SequenceEqual(attendu.Order())) identiques++;
            else ecarts.Add($"{p.Piece} : calculé [{string.Join(" | ", calcule)}] ≠ compta [{string.Join(" | ", attendu.Order())}]");
        }
        sortie.WriteLine($"{factures.Count} factures : {identiques} identiques, {absentes} absentes de la compta, {anomalies} avec anomalie, "
            + $"{ecarts.Count - anomalies} différentes, {autresJournaux.Count} dans un autre journal");
        foreach (var e in autresJournaux.Take(5)) sortie.WriteLine(e);
        foreach (var e in ecarts.Take(30)) sortie.WriteLine(e);
        var comparees = factures.Count - absentes;
        Assert.True(comparees > 0 && identiques >= comparees * 0.95, $"{identiques} identiques sur {comparees} comparées");
        Assert.Empty(autresJournaux);
    }
}
