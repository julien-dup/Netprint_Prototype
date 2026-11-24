using NetPrint.Modules.Facturation.Donnees;
using NetPrint.Modules.Facturation.Services;
using NetPrint.Socle;
using Xunit.Abstractions;

namespace NetPrint.Modules.Facturation.Tests;

// Fichiers d'import Sage ligne 500 (FAC217 / FAC217CLI, PTYPEC 18)
public class ComptabilisationSage500Tests
{
    private static readonly ParametresComptabilisation P = new("VT", "AV", PrefixeAnnee: false);

    private static readonly ReferencesSage References = new(
        new Dictionary<CompteComptable, string> { [new CompteComptable(411000, 1)] = "CGUERL" },
        new Dictionary<int, string> { [213] = "MAUD FLEURET DIEULOT" },
        new Dictionary<string, string> { ["2"] = "CD55" },
        new Dictionary<string, int> { ["VR"] = 9 },
        new Dictionary<string, TauxTvaDate> { ["2"] = new(19.6m, 20m, 20140101) });

    private static PieceAEcrire Piece(int numero, bool avoir = false, int client = 411000, int auxiliaire = 1, string reglement = "VR",
        int representant = 213, string nom = "GUERLAIN")
    {
        var f = new EnteteEcritures(numero, new DateOnly(2023, 7, 21), avoir, new CompteComptable(client, auxiliaire), nom, 100m, 0, 0, 0, 20m,
            new DateOnly(2023, 8, 31), reglement, "N", representant, new CompteComptable(445710, 0), "2", null);
        var lignes = new[] { new LigneEcritures(1, "2", "V", "2", 100m, 0, new CompteComptable(706000, 0), null, 20) };
        return new PieceAEcrire(f, 1, EcrituresFacture.Calculer(f, lignes, P));
    }

    private static string[][] Lignes(string contenu, string fin) =>
        [.. contenu.Split(fin, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(';'))];

    [Fact]
    public void Ecritures_au_format_de_FAC217()
    {
        var contenu = FichierSage500.ContenuEcritures([Piece(70003)], 1, References);
        Assert.EndsWith(";\r\n", contenu);
        var l = Lignes(contenu, "\r\n");
        Assert.Equal(3, l.Length);                                   // client, TVA, ventes
        Assert.All(l, x => Assert.Equal(23, x.Length));              // 22 champs, chacun suivi de « ; »

        // Client : société comptable, journal, dates, pièce, compte, tiers Sage, libellé, montants, sens, sans TVA
        Assert.Equal(["00000001", "VT", "210723", "210723", "070003", "EUR", "411000", "X", "CGUERL", "EUR", "Fac GUERLAIN",
            "120,00", "120,00", "D", "", "", "", "", "09", "310823", "213", "MAUD FLEURET DIEULOT", ""], l[0]);
        // Ventes : compte général « G », sans tiers, code taxe Sage et taux daté du code TVA de la ligne (20 % depuis 2014)
        var ventes = l.Single(x => x[6] == "706000");
        Assert.Equal(("G", "", "100,00", "C", "CD55", "20,00"), (ventes[7], ventes[8], ventes[11], ventes[13], ventes[14], ventes[15]));
        Assert.Equal(("", ""), (l.Single(x => x[6] == "445710")[14], l.Single(x => x[6] == "445710")[15]));   // TVA : pas de code
    }

    [Fact]
    public void Avoir_au_journal_des_avoirs_et_client_411003()
    {
        var avoir = Lignes(FichierSage500.ContenuEcritures([Piece(70005, avoir: true)], 1, References), "\r\n");
        Assert.All(avoir, x => Assert.Equal("AV", x[1]));             // PJALA (David, 24/11)
        Assert.Equal("C", avoir[0][13]);

        // Client 411003 : les autres écritures de la pièce ont leur compte suffixé de « N » (FAC217 *IN14)
        var speciale = Lignes(FichierSage500.ContenuEcritures([Piece(70006, client: 411003, auxiliaire: 5)], 1, References), "\r\n");
        Assert.Equal(["411003", "445710N", "706000N"], speciale.Select(x => x[6]));

        // Mode de règlement absent de FRGEQU : le code ; représentant inconnu : nom vide ; « ; » d'un nom remplacé
        var autre = Lignes(FichierSage500.ContenuEcritures([Piece(70007, reglement: "TP", representant: 0, nom: "A;B")], 1, References), "\r\n")[0];
        Assert.Equal(("Fac A,B", "TP", "000", ""), (autre[10], autre[18], autre[20], autre[21]));
    }

    [Fact]
    public void Taux_date_et_montants()
    {
        var taux = new TauxTvaDate(19.6m, 20m, 20140101);
        Assert.Equal(19.6m, taux.Au(new DateOnly(2013, 12, 31)));
        Assert.Equal(20m, taux.Au(new DateOnly(2014, 1, 1)));
        Assert.Equal(5.5m, new TauxTvaDate(5.5m, 0, 0).Au(new DateOnly(2026, 1, 1)));
        Assert.Equal(("0,00", "5,50", "12345678,90"), (FichierSage500.Montant(0), FichierSage500.Montant(5.5m), FichierSage500.Montant(12345678.9m)));
    }

    private static ClientSage500 Client(string tiers = "CGUERL", string telex = "", string pays = "", string codePostal = "76100",
        string ville = "ROUEN", int banque = 30004, int? reglement = 9) =>
        new(new CompteComptable(411000, 1), tiers, telex, "GUERLAIN", "SA", "2042Z", "FR12345678901", "123456789", "00012", pays, "BELGIQUE",
            "1 RUE D'ELBEUF", "BP 12", codePostal, ville, "02.35-12 34 56", "", "compta@guerlain.fr", banque, 1234, "00012345678", 7,
            "BNP ROUEN", "VR", reglement, 213, "MAUD FLEURET", 150);

    [Fact]
    public void Clients_au_format_de_FAC217CLI()
    {
        var contenu = FichierSage500.ContenuClients([Client()]);
        Assert.EndsWith(";\n", contenu);
        Assert.DoesNotContain("\r", contenu);
        var c = Lignes(contenu, "\n").Single();
        Assert.Equal(71, c.Length);                                  // 70 champs
        Assert.Equal(["CGUERL", "GUERLAIN", "GUERLAIN", "SA", "2042Z", "", "", "FR12345678901", "12345678900012", "0"], c[..10]);
        Assert.Equal(("FR-France", "001", "GUERLAIN", "Oui"), (c[15], c[17], c[18], c[19]));
        Assert.Equal(("1 RUE D'ELBEUF", "BP 12", "76100", "ROUEN", "FR-France"), (c[22], c[23], c[25], c[26], c[28]));
        Assert.Equal(("023512 34 56", "", "compta@guerlain.fr", "FR"), (c[29], c[31], c[32], c[33]));
        Assert.Equal(["30004", "BNP ROUEN", "300041234", "BNP ROUEN", "", "BNP ROUEN", "00012345678", "07", ""], c[47..56]);
        Assert.Equal(("09", "213-MAUD FLEURET", "CGUERL", "411000", "00000000150000"), (c[59], c[63], c[67], c[68], c[69]));
    }

    [Fact]
    public void Clients_cas_particuliers()
    {
        // Tiers : CTELEX sans CTIERS ; pays étranger : code sur 3 caractères + libellé de la table PY (« GB -Grande-bretagne » des fichiers réels) ; pas de banque : 9 champs vides ;
        // mode de règlement absent de FRGEQU : le code
        var c = Lignes(FichierSage500.ContenuClients([Client(tiers: "", telex: "411GUER", pays: "BE", banque: 0, reglement: null)]), "\n").Single();
        Assert.Equal(("411GUER", "BE -BELGIQUE", "BE -BELGIQUE", "VR", "411GUER"), (c[0], c[15], c[28], c[59], c[67]));
        Assert.All(c[47..56], x => Assert.Equal("", x));

        // Code postal (£CP) : cedex passé devant la ville ; code étranger passé devant la ville, coupé au 5e caractère comme le RPG
        Assert.Equal(("76100", "CEDEX ROUEN"), FichierSage500.CodePostal("76100CEDEX", "ROUEN"));
        Assert.Equal(("", "B-100 0 BRUXELLES"), FichierSage500.CodePostal("B-1000", "BRUXELLES"));
        Assert.Equal(("75008", "PARIS"), FichierSage500.CodePostal(" 75008 ", "PARIS "));
        Assert.Equal("33 1 23", FichierSage500.Telephone("+33 (1) 23"));
    }

    [Fact]
    public void Types_de_comptabilisation_repris()
    {
        Assert.True(ComptabilisationService.VersFichier(18));
        Assert.True(ComptabilisationService.VersFichier(10));
        Assert.False(ComptabilisationService.VersFichier(15));
        var sage500 = new SocieteComptabilisation(P, FichierSage500.Type, 1, false, null);
        Assert.Null(ComptabilisationService.Refus(sage500, [Piece(1)], 0, false));
    }
}

// Lecture réelle sur NP11F (sans écriture) : société 1 (NORTIER, Sage ligne 500), factures comptabilisées en 2026
public class ComptabilisationSage500BaseTests(ITestOutputHelper sortie)
{
    private const int Soc = 1;

    [FactDb2]
    public async Task Fichiers_de_la_societe_1()
    {
        var donnees = new ComptabilisationDb2(BaseDeTest.Configuration);
        var lu = await donnees.LireAsync(Soc, new SelectionComptabilisation(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), Comptabilisees: true),
            500, default);
        Assert.NotNull(lu);
        var societe = lu.Value.Societe;
        Assert.Equal(FichierSage500.Type, societe.Type);
        var pieces = lu.Value.Factures.Select(f => new PieceAEcrire(f.Entete, f.SocieteComptable,
            EcrituresFacture.Calculer(f.Entete, f.Lignes, societe.Parametres))).ToList();
        Assert.NotEmpty(pieces);

        var (references, nomCourt) = await donnees.ReferencesSageAsync(Soc, pieces, default);
        Assert.Equal("NORTIER", nomCourt);
        var ecritures = FichierSage500.ContenuEcritures(pieces, societe.SocieteComptableForcee, references);
        var lignes = ecritures.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(pieces.Sum(p => p.Piece.Ecritures.Count), lignes.Length);
        Assert.All(lignes, l => Assert.Equal(23, l.Split(';').Length));
        Assert.All(lignes, l => Assert.Matches("^0000000[0-9];(VT|AV|[A-Z0-9]{1,3});", l));

        var clients = await donnees.ClientsSage500Async(Soc, pieces, default);
        Assert.NotEmpty(clients);
        var fichierClients = FichierSage500.ContenuClients(clients).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(clients.Count, fichierClients.Length);
        Assert.All(fichierClients, l => Assert.Equal(71, l.Split(';').Length));

        sortie.WriteLine($"{pieces.Count} pièces, {lignes.Length} écritures, {clients.Count} clients");
        foreach (var l in lignes.Take(6)) sortie.WriteLine(l);
        foreach (var l in fichierClients.Take(3)) sortie.WriteLine(l);
    }
}
