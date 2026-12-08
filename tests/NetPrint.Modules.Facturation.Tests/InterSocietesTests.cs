using System.Data.Odbc;
using NetPrint.Modules.Facturation.Contrats;
using NetPrint.Modules.Facturation.Donnees;
using NetPrint.Modules.Facturation.Services;
using NetPrint.Noyau.Societes;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Session;
using Xunit.Abstractions;

namespace NetPrint.Modules.Facturation.Tests;

// Factures inter-sociétés (FAC450) : écritures d'achat chez la société acheteuse, CSV au format d'ANA230
public class InterSocietesTests
{
    private static readonly ParametresComptabilisation P = new("02", "02", PrefixeAnnee: true);
    private static readonly CompteComptable Client = new(411031, 122);
    private static readonly ClientInterSocietes Acheteuse = new(8, new CompteComptable(401031, 31), "ACH", "VR", "compta@exemple.invalid", "");

    private static ParametresInterSocietes Parametres(bool avecTva = true)
    {
        var charges = new Dictionary<(CompteComptable, int), CompteComptable> { [(new CompteComptable(701009, 0), 8)] = new(601031, 0) };
        if (avecTva) charges[(new CompteComptable(445719, 0), 8)] = new(445660, 0);
        return new(new Dictionary<CompteComptable, ClientInterSocietes> { [Client] = Acheteuse }, charges, "PETREL");
    }

    private static PieceComptable Piece(bool avoir = false)
    {
        var f = new EnteteEcritures(300024, new DateOnly(2026, 9, 24), avoir, Client, "CLIENT", 100m, 0, 0, 0, 20m,
            new DateOnly(2026, 10, 31), "56", "N", 13, new CompteComptable(445719, 0), "0", null);
        var lignes = new[] { new LigneEcritures(1, "2", "V", "0", 100m, 0, new CompteComptable(701009, 0), null, 20) };
        return EcrituresFacture.Calculer(f, lignes, P);
    }

    [Fact]
    public void Ecritures_d_achat_sens_inverse_fournisseur_puis_charges()
    {
        var lignes = InterSocietes.Lignes(Piece(), 260924101500L, Acheteuse, Parametres());
        Assert.Equal(
        [
            (1, new CompteComptable(401031, 31), 'C', 120m, default(CompteComptable)),
            (2, new CompteComptable(445660, 0), 'D', 20m, new CompteComptable(401031, 31)),
            (3, new CompteComptable(601031, 0), 'D', 100m, new CompteComptable(401031, 31)),
        ], lignes.Select(l => (l.Ligne, l.Compte, l.Sens, l.Montant, l.Contrepartie)));
        Assert.All(lignes, l => Assert.Equal((8, "AC", "VR", 260924101500L, "26300024"), (l.Societe, l.Journal, l.Mode, l.NumeroInterne, l.Piece)));
        Assert.StartsWith(Piece().Libelle[..4], lignes[0].Libelle);
        Assert.EndsWith("PETREL", lignes[0].Libelle);

        // Avoir : fournisseur au débit, charges au crédit
        Assert.Equal(['D', 'C', 'C'], InterSocietes.Lignes(Piece(avoir: true), 1, Acheteuse, Parametres()).Select(l => l.Sens));
    }

    [Fact]
    public void Compte_d_achat_absent_de_FACCI2_anomalie()
    {
        Assert.Empty(InterSocietes.Anomalies(Piece(), Parametres()));
        Assert.Contains("445719", Assert.Single(InterSocietes.Anomalies(Piece(), Parametres(avecTva: false))));
        Assert.Empty(InterSocietes.Anomalies(Piece(), ParametresInterSocietes.Aucun));   // client hors groupe
    }

    [Fact]
    public void Csv_aux_60_colonnes_d_ANA230()
    {
        var texte = InterSocietes.Texte(InterSocietes.Lignes(Piece(), 260924101500L, Acheteuse, Parametres()));
        var lignes = texte.Split("\r\n");
        Assert.Equal(4, lignes.Length);
        var c = lignes[0].Split(';').Select(x => x.Trim()).ToArray();
        Assert.Equal(60, c.Length);
        Assert.Equal(("8", "2026", "9", "", "ACH", "AC", "1", "1", "24"), (c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7], c[8]));
        Assert.Equal(("26300024", "401031", "31", ",00", "C", "20261031", "24092026"), (c[11], c[12], c[13], c[15], c[17], c[19], c[23]));
        Assert.Equal(("VR", "N", ",00000", "AC", "260924101500", "120,00", "E"), (c[27], c[28], c[31], c[42], c[43], c[56], c[57]));
        var vente = lignes[2].Split(';').Select(x => x.Trim()).ToArray();
        Assert.Equal(("601031", "401031", "31", "0", "100,00"), (vente[12], vente[24], vente[25], vente[36], vente[56]));
    }
    // Fichier réel produit par FAC450 (ana2300008GOUZY-2026-100196-100216.csv, facture 100196 de GOUZY à la société 8) : les trois
    // lignes refaites à l'identique, caractère par caractère
    private const string Gouzy100196 =
        "8     ;2026  ;10  ; ;ACH;02;1      ;1      ;23  ;0       ;0        ;26100196;401100  ;265      ;Fac GOUZY                ;,00          ;,00          ;C;0      ;20261215  ;  ;   ;        ;23102026  ;0       ;0        ;0   ;56;N;0    ;   ;,00000   ; ;   ;,00        ;,00        ; ; ; ;0        ;        ;0   ;AC;261023094950  ;0      ;0      ;           ;0   ;                              ;               ; ; ; ; ; ; ;769,20       ;E;           ;                                  " + "\r\n"
        + "8     ;2026  ;10  ; ;ACH;02;2      ;2      ;23  ;0       ;0        ;26100196;445608  ;0        ;Fac GOUZY                ;,00          ;,00          ;D;0      ;20261215  ;  ;   ;        ;23102026  ;401100  ;265      ;0   ;56;N;0    ;   ;,00000   ; ;   ;,00        ;,00        ;0; ; ;0        ;        ;0   ;AC;261023094950  ;0      ;0      ;           ;0   ;                              ;               ; ; ; ; ; ; ;128,20       ;E;           ;                                  " + "\r\n"
        + "8     ;2026  ;10  ; ;ACH;02;3      ;3      ;23  ;0       ;0        ;26100196;604158  ;0        ;Fac GOUZY                ;,00          ;,00          ;D;0      ;20261215  ;  ;   ;        ;23102026  ;401100  ;265      ;0   ;56;N;0    ;   ;,00000   ; ;   ;,00        ;,00        ;0; ; ;0        ;        ;0   ;AC;261023094950  ;0      ;0      ;           ;0   ;                              ;               ; ; ; ; ; ; ;641,00       ;E;           ;                                  " + "\r\n";

    [Fact]
    public void Csv_identique_au_fichier_reel_de_FAC450()
    {
        var (date, echeance, f) = (new DateOnly(2026, 10, 23), new DateOnly(2026, 12, 15), new CompteComptable(401100, 265));
        LigneAchat Ligne(int n, CompteComptable compte, char sens, decimal montant, CompteComptable contrepartie, string tva) =>
            new(8, date, "02", n, "26100196", compte, "Fac GOUZY", montant, sens, echeance, contrepartie, "56", tva, 261023094950L);
        var texte = InterSocietes.Texte(
        [
            Ligne(1, f, 'C', 769.20m, default, ""),
            Ligne(2, new CompteComptable(445608, 0), 'D', 128.20m, f, "0"),
            Ligne(3, new CompteComptable(604158, 0), 'D', 641.00m, f, "0"),
        ]);
        Assert.Equal(Gouzy100196, texte);
    }
}

// Lecture réelle des paramètres inter-sociétés : lignes d'essai FACCI1 / FACCI2 (société 31 vend à la 8, autorisé par David le
// 03/11), créées puis supprimées par le test, sur les factures d'essai 300023 / 300024 de la société 31
[Collection(FacturesEssai31.Nom)]
public class InterSocietesBaseTests(ITestOutputHelper sortie)
{
    private const int Soc = 31;
    private const int Acheteuse = 8;

    [FactDb2Ecriture]
    public async Task Parametres_lus_et_comptes_d_achat_manquants_signales()
    {
        var donnees = new ComptabilisationDb2(BaseDeTest.Configuration);
        var lu = await donnees.LireAsync(Soc, new SelectionComptabilisation(NumeroDu: 300023, NumeroAu: 300024), 10, default);
        Assert.NotNull(lu);
        var pieces = lu.Value.Factures.Select(f => EcrituresFacture.Calculer(f.Entete, f.Lignes, lu.Value.Societe.Parametres)).ToList();
        Assert.Equal(2, pieces.Count);
        var client = pieces[0].Client;
        var ventes = pieces.SelectMany(p => p.Ecritures).Where(e => e.Nature != NatureEcriture.Client).Select(e => e.Compte).Distinct().ToList();

        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        Assert.Equal(0, await CompterAsync(cnx, "SELECT COUNT(*) FROM NP11F.FACCI1 WHERE SOCQV = ?", Soc));
        Assert.Equal(0, await CompterAsync(cnx, "SELECT COUNT(*) FROM NP11F.FACCI2 WHERE SOCQV = ?", Soc));
        try
        {
            Assert.Equal(ParametresInterSocietes.Aucun, await donnees.InterSocietesAsync(Soc, [client], default));

            await ExecuterAsync(cnx, """
                INSERT INTO NP11F.FACCI1 (SOCQV, FGENC, FAUXC, SOCQA, FGENF, FAUXF, FEMAIL1, FEMAIL2, FIP, FJALA, FMODE)
                VALUES (?, ?, ?, ?, 401031, 31, 'compta-test@exemple.invalid', ' ', '999.999.999.999', 'AC', 'VR')
                """, Soc, client.General, client.Auxiliaire, Acheteuse);
            foreach (var v in ventes.Skip(1))   // le premier compte reste sans correspondance
                await ExecuterAsync(cnx, "INSERT INTO NP11F.FACCI2 (SOCQV, FGENPR, FAUXPR, SOCQA, FGENCH, FAUXCH) VALUES (?, ?, ?, ?, 601999, 0)",
                    Soc, v.General, v.Auxiliaire, Acheteuse);

            var inter = await donnees.InterSocietesAsync(Soc, [client], default);
            var c = Assert.Single(inter.Clients).Value;
            Assert.Equal((Acheteuse, new CompteComptable(401031, 31), "AC", "VR", "compta-test@exemple.invalid", ""),
                (c.SocieteAcheteuse, c.Fournisseur, c.Journal, c.Mode, c.Destinataire, c.Copie));
            Assert.False(string.IsNullOrEmpty(inter.RaisonSociale));
            var anomalies = pieces.SelectMany(p => InterSocietes.Anomalies(p, inter)).Distinct().ToList();
            sortie.WriteLine(string.Join("\n", anomalies));
            Assert.Contains(anomalies, a => a.Contains(ventes[0].ToString()));

            await ExecuterAsync(cnx, "INSERT INTO NP11F.FACCI2 (SOCQV, FGENPR, FAUXPR, SOCQA, FGENCH, FAUXCH) VALUES (?, ?, ?, ?, 601999, 0)",
                Soc, ventes[0].General, ventes[0].Auxiliaire, Acheteuse);
            inter = await donnees.InterSocietesAsync(Soc, [client], default);
            Assert.All(pieces, p => Assert.Empty(InterSocietes.Anomalies(p, inter)));
            var csv = InterSocietes.Texte(pieces.SelectMany(p => InterSocietes.Lignes(p, 1, c, inter)));
            sortie.WriteLine(csv);
            Assert.Equal(pieces.Sum(p => p.Ecritures.Count), csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        }
        finally
        {
            await ExecuterAsync(cnx, "DELETE FROM NP11F.FACCI2 WHERE SOCQV = ? AND SOCQA = ? AND FGENCH = 601999", Soc, Acheteuse);
            await ExecuterAsync(cnx, "DELETE FROM NP11F.FACCI1 WHERE SOCQV = ? AND SOCQA = ? AND FGENF = 401031 AND FAUXF = 31", Soc, Acheteuse);
        }
        Assert.Equal(0, await CompterAsync(cnx, "SELECT COUNT(*) FROM NP11F.FACCI1 WHERE SOCQV = ?", Soc));
        Assert.Equal(0, await CompterAsync(cnx, "SELECT COUNT(*) FROM NP11F.FACCI2 WHERE SOCQV = ?", Soc));
    }

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() => Task.FromResult(new UtilisateurConnecte("NP11", Soc, "TEST", 411031));
    }

    private sealed class SansSociete : ISocietes
    {
        public Task<string?> LireNomAsync(int societe, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<IReadOnlyList<(int Societe, string Nom)>> ListerAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<(int Societe, string Nom)>>([]);
        public Task<IdentiteSociete?> LireIdentiteAsync(int societe, string enseigne = "", string typeLogo = "", CancellationToken ct = default) =>
            Task.FromResult<IdentiteSociete?>(null);
    }

    // De bout en bout : comptabilisation réelle des factures d'essai (sas ANA230, FAC080) avec un client déclaré société du groupe,
    // message préparé (CSV des achats + PDF) ; sas, FAC080, FACCI1 et FACCI2 remis à la fin
    [FactDb2Ecriture]
    public async Task Comptabilisation_avec_message_inter_societes()
    {
        var config = BaseDeTest.Configuration;
        var u = new Utilisateur();
        var edition = new EditionFacturesService(new ConsultationFacturesService(new ConsultationFacturesDb2(config), DroitsSimules.Base(u), u),
            new ConsultationFacturesDb2(config), new CalculFacturesDb2(config),
            new EditionFacturesDb2(config), new EditionDefinitiveDb2(config, new CalculFacturesDb2(config)), DroitsSimules.Base(u),
            new SansSociete(), u);
        var donnees = new ComptabilisationDb2(config);
        var service = new ComptabilisationService(donnees, DroitsSimules.Base(u), new SansSociete(), u, edition);
        var criteres = new CriteresComptabilisation { NumeroDu = 300023, NumeroAu = 300024 };

        var lu = await donnees.LireAsync(Soc, new SelectionComptabilisation(NumeroDu: 300023, NumeroAu: 300024), 10, default);
        var pieces = lu!.Value.Factures.Select(f => EcrituresFacture.Calculer(f.Entete, f.Lignes, lu.Value.Societe.Parametres)).ToList();
        Assert.Equal(2, pieces.Count);
        var client = pieces[0].Client;
        var comptes = pieces.SelectMany(p => p.Ecritures).Where(e => e.Nature != NatureEcriture.Client).Select(e => e.Compte).Distinct().ToList();
        var societeComptable = lu.Value.Factures[0].SocieteComptable;

        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync();
        const string Sas = "FROM ANA11F.ANA230 WHERE RSOC = ? AND RFOLIO = 'PRT' AND RWS = 'EB' AND RPIECE IN (?, ?)";
        Assert.Equal(0, await CompterAsync(cnx, $"SELECT COUNT(*) {Sas}", societeComptable, pieces[0].Piece, pieces[1].Piece));
        Assert.Equal(0, await CompterAsync(cnx, "SELECT COUNT(*) FROM NP11F.FACCI1 WHERE SOCQV = ?", Soc));
        try
        {
            await ExecuterAsync(cnx, """
                INSERT INTO NP11F.FACCI1 (SOCQV, FGENC, FAUXC, SOCQA, FGENF, FAUXF, FEMAIL1, FEMAIL2, FIP, FJALA, FMODE)
                VALUES (?, ?, ?, ?, 401031, 31, 'compta-test@exemple.invalid', ' ', '999.999.999.999', 'AC', 'VR')
                """, Soc, client.General, client.Auxiliaire, Acheteuse);
            foreach (var v in comptes)
                await ExecuterAsync(cnx, "INSERT INTO NP11F.FACCI2 (SOCQV, FGENPR, FAUXPR, SOCQA, FGENCH, FAUXCH) VALUES (?, ?, ?, ?, 601999, 0)",
                    Soc, v.General, v.Auxiliaire, Acheteuse);

            var journal = await service.PreparerAsync(criteres);
            Assert.Null(journal.Refus);
            Assert.All(journal.Sections.SelectMany(s => s.Lignes), l => Assert.Equal(Acheteuse, l.SocieteAcheteuse));
            var r = await service.ComptabiliserAsync(criteres, [.. journal.Factures]);
            Assert.Null(r.ErreurEchanges);
            var eml = Assert.Single(r.Echanges!);
            var texte = System.Text.Encoding.UTF8.GetString(eml.Contenu);
            sortie.WriteLine(eml.Nom);
            Assert.Contains("To: compta-test@exemple.invalid", texte);
            Assert.Contains("Content-Type: text/csv", texte);
            Assert.Equal(2, texte.Split("Content-Type: application/pdf").Length - 1);
            Assert.Equal(2, await CompterAsync(cnx, "SELECT COUNT(*) FROM NP11F.FAC080 WHERE RSOC = ? AND RNFAC IN (300023, 300024) AND FDCOMP = 'O'", Soc));

            // Messages refaits sans réécrire : même CSV (n° internes relus dans le sas), sas inchangé
            var sas = await CompterAsync(cnx, $"SELECT COUNT(*) {Sas}", societeComptable, pieces[0].Piece, pieces[1].Piece);
            var refaits = await service.MessagesInterSocietesAsync(new CriteresComptabilisation { NumeroDu = 300023, NumeroAu = 300024, Regeneration = true });
            Assert.Equal(Csv(texte), Csv(System.Text.Encoding.UTF8.GetString(Assert.Single(refaits).Contenu)));
            Assert.Equal(sas, await CompterAsync(cnx, $"SELECT COUNT(*) {Sas}", societeComptable, pieces[0].Piece, pieces[1].Piece));
        }
        finally
        {
            await ExecuterAsync(cnx, $"DELETE {Sas}", societeComptable, pieces[0].Piece, pieces[1].Piece);
            await ExecuterAsync(cnx, "UPDATE NP11F.FAC080 SET FDCOMP = 'N', FDCODA = 0, FDCODM = 0, FDCODJ = 0 WHERE RSOC = ? AND RNFAC IN (300023, 300024) AND FDANNE = 2026", Soc);
            await ExecuterAsync(cnx, "DELETE FROM NP11F.FACCI2 WHERE SOCQV = ? AND SOCQA = ? AND FGENCH = 601999", Soc, Acheteuse);
            await ExecuterAsync(cnx, "DELETE FROM NP11F.FACCI1 WHERE SOCQV = ? AND SOCQA = ? AND FGENF = 401031 AND FAUXF = 31", Soc, Acheteuse);
        }
        Assert.Equal(0, await CompterAsync(cnx, $"SELECT COUNT(*) {Sas}", societeComptable, pieces[0].Piece, pieces[1].Piece));
        Assert.Equal(0, await CompterAsync(cnx, "SELECT COUNT(*) FROM NP11F.FACCI1 WHERE SOCQV = ?", Soc));
        Assert.Equal(0, await CompterAsync(cnx, "SELECT COUNT(*) FROM NP11F.FACCI2 WHERE SOCQV = ?", Soc));
    }

    // Pièce jointe CSV d'un .eml (base64 entre son en-tête et la frontière suivante)
    private static string Csv(string eml)
    {
        var debut = eml.IndexOf("\r\n\r\n", eml.IndexOf("Content-Type: text/csv", StringComparison.Ordinal), StringComparison.Ordinal) + 4;
        var base64 = eml[debut..eml.IndexOf("--", debut, StringComparison.Ordinal)];
        return System.Text.Encoding.Latin1.GetString(Convert.FromBase64String(base64.Replace("\r\n", "")));
    }

    private static async Task<int> CompterAsync(OdbcConnection cnx, string sql, params object[] valeurs)
    {
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task ExecuterAsync(OdbcConnection cnx, string sql, params object[] valeurs)
    {
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = sql;
        foreach (var v in valeurs) cmd.Parameters.Valeur(v);
        await cmd.ExecuteNonQueryAsync();
    }
}

// Tests qui écrivent sur les factures d'essai 300023 / 300024 de la société 31 : jamais en parallèle
[CollectionDefinition(Nom)]
public sealed class FacturesEssai31
{
    public const string Nom = "Factures d'essai 300023 / 300024 de la société 31";
}
