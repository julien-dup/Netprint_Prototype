using Microsoft.Extensions.Configuration;
using NetPrint.Modules.Facturation.Donnees;
using NetPrint.Modules.Facturation.Services;
using NetPrint.Socle.Donnees;
using Xunit.Abstractions;

namespace NetPrint.Modules.Facturation.Tests;

// Copie des données de production d'une société sur l'AS400 de test (NP11F<soc> et ANA11F<soc>, faite par David le 04/11/2026) :
// lancée à la demande (NETPRINT_COMPARAISON_PRODUCTION=1), lecture seule
public sealed class FactProductionAttribute : FactAttribute
{
    public FactProductionAttribute()
    {
        if (!BaseDeTest.Disponible) Skip = "Pas de connexion DB2 de test (ConnectionStrings:Db2) sur ce poste.";
        else if (Environment.GetEnvironmentVariable("NETPRINT_COMPARAISON_PRODUCTION") != "1")
            Skip = "Comparaison avec la copie de production : lancer avec NETPRINT_COMPARAISON_PRODUCTION=1.";
    }
}

// Écritures calculées par la comptabilisation comparées, pièce par pièce, à celles que FAC212 a réellement passées en production
// (historique ANA200 et sas ANA230 de la copie, folio PRT) : compte, auxiliaire, sens, montant en euros, code TVA, échéance,
// règlement, journal et libellé
public class ComparaisonProductionTests(ITestOutputHelper sortie)
{
    private sealed record Ligne(int General, int Auxiliaire, char Sens, decimal Montant, string CodeTva, int Echeance, string Reglement,
        string Journal, string Libelle)
    {
        public override string ToString() =>
            $"{General} {Auxiliaire} {Sens} {Montant:0.00} tva '{CodeTva}' éch {Echeance} rglt '{Reglement}' jal '{Journal}' '{Libelle}'";
    }

    // Écarts connus de la copie de GOUZY (04/11/2026), à faire confirmer par David : client renommé depuis la facture (libellé) ;
    // code vente « Q » dont le compte de TVA est aujourd'hui 999999 dans FAC030 (445712 en production) ; code ligne « 4 » dont le
    // compte est aujourd'hui 701022 dans FAC030 (701002 en production)
    private static readonly HashSet<int> EcartsGouzy = [40291, 70118, 70120, 50217, 50219, 70215, 80027, 90069, 90143, 100141, 100173];

    [FactProduction]
    public async Task Ecritures_de_GOUZY_2026_identiques_a_la_production() =>
        await ComparerAsync(9, "NP11F9", "ANA11F9", new DateOnly(2026, 1, 1), new DateOnly(2026, 10, 31), EcartsGouzy);

    // Écarts connus de SMIC : client renommé depuis la facture (20006, 40032, 30001) ; pièce retouchée en comptabilité après
    // l'intégration (une seule ligne change de compte ou de libellé : 20052, 30104, 70055, 10087, 30070, 30071, 90077) ; avoir 30033
    // sans code vente, donc sans compte de TVA : anomalie (FAC212 reprenait le compte de la facture précédente, A5)
    private static readonly HashSet<int> EcartsSmic = [20006, 40032, 30001, 20052, 30104, 70055, 10087, 30070, 30071, 90077, 30033];

    // Société 11 (SMIC, sans gestion code barre des produits finis) copiée par David dans NP11F / ANA11F le 04/11/2026
    [FactProduction]
    public async Task Ecritures_de_SMIC_2025_2026_identiques_a_la_production() =>
        await ComparerAsync(11, "NP11F", "ANA11F", new DateOnly(2025, 1, 1), new DateOnly(2026, 12, 31), EcartsSmic);

    // Fichier réel de FAC450 (factures 100196 à 100216 de GOUZY à la société 8, fourni par David le 03/11) : refait depuis les factures
    // de la copie, avec les paramètres FACCI1 / FACCI2 de production (absents de la copie) déduits du fichier (compte fournisseur,
    // journal, mode, et compte d'achat de chaque compte de la vente, qui doit être le même pour toutes les factures). N° interne
    // ignoré : FAC450 prenait celui de FAC212, nous celui de la pièce de vente
    [FactProduction]
    public async Task Csv_inter_societes_de_GOUZY_identique_au_fichier_reel()
    {
        var chemin = Environment.GetEnvironmentVariable("NETPRINT_CSV_GOUZY") is { Length: > 0 } c ? c
            : @"t:\home\anaeuro\batch\ana2300008GOUZY-2026-100196-100216.csv.BACK";
        Assert.True(File.Exists(chemin), $"Fichier réel introuvable : {chemin} (NETPRINT_CSV_GOUZY).");
        var reel = FichierSage.Encodage.GetString(await File.ReadAllBytesAsync(chemin))
            .Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(';')).ToList();
        string Champ(string[] l, int i) => l[i].Trim();

        var config = ConfigurationCopie("NP11F9", "ANA11F9");
        var lu = await new ComptabilisationDb2(config).LireAsync(9, new SelectionComptabilisation(new DateOnly(2026, 10, 23),
            new DateOnly(2026, 10, 23), 100196, 100216, Comptabilisees: true), 100, default);
        Assert.NotNull(lu);
        var pieces = lu.Value.Factures.Select(f => EcrituresFacture.Calculer(f.Entete, f.Lignes, lu.Value.Societe.Parametres)).ToList();
        Assert.Equal(21, pieces.Count);

        var premiere = reel[0];
        var client = new ClientInterSocietes(int.Parse(Champ(premiere, 0)),
            new CompteComptable(int.Parse(Champ(premiere, 12)), int.Parse(Champ(premiere, 13))), Champ(premiere, 5), Champ(premiere, 27), "", "");
        var charges = new Dictionary<(CompteComptable, int), CompteComptable>();
        foreach (var p in pieces)
        {
            var lignes = reel.Where(l => Champ(l, 11) == p.Piece).ToList();
            var autres = p.Ecritures.Where(e => e.Nature != NatureEcriture.Client).ToList();
            Assert.Equal(autres.Count + 1, lignes.Count);
            for (var i = 0; i < autres.Count; i++)
            {
                var achat = new CompteComptable(int.Parse(Champ(lignes[i + 1], 12)), int.Parse(Champ(lignes[i + 1], 13)));
                Assert.Equal(achat, charges.GetValueOrDefault((autres[i].Compte, client.SocieteAcheteuse), achat));
                charges[(autres[i].Compte, client.SocieteAcheteuse)] = achat;
            }
        }
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync();
        string raisonSociale;
        await using (var rd = await Lecteur.ExecuterAsync(cnx, "SELECT SRS FROM NP11F9.AA0007 WHERE RSOC = 9", default))
            raisonSociale = await rd.ReadAsync(default) ? rd.Texte(0) : "";
        var parametres = new ParametresInterSocietes(new Dictionary<CompteComptable, ClientInterSocietes> { [pieces[0].Client] = client },
            charges, raisonSociale);

        Assert.All(pieces, p => Assert.Empty(InterSocietes.Anomalies(p, parametres)));
        var texte = InterSocietes.Texte(pieces.SelectMany(p => InterSocietes.Lignes(p, 0, client, parametres)));
        // N° interne ignoré, et code TVA des lignes de TVA (FAC212 ne le met que sur la première facture de la série, voir plus haut)
        static string SansNumeroInterne(string[] l) =>
            string.Join(";", l.Select((v, i) => i == 43 || i == 36 && l[12].StartsWith("445") ? "" : v));
        var refait = texte.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(';')).ToList();
        Assert.Equal(reel.Count, refait.Count);
        for (var i = 0; i < reel.Count; i++) Assert.Equal(SansNumeroInterne(reel[i]), SansNumeroInterne(refait[i]));
        sortie.WriteLine($"{refait.Count} lignes identiques au fichier réel ({pieces.Count} factures, {charges.Count} comptes d'achat)");
    }

    private static IConfiguration ConfigurationCopie(string bibliotheque, string bibliothequeCompta) =>
        new ConfigurationBuilder().AddConfiguration(BaseDeTest.Configuration)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Db2:Bibliotheque"] = bibliotheque,
                ["Db2:BibliothequeCompta"] = bibliothequeCompta,
            }).Build();

    private async Task ComparerAsync(int societe, string bibliotheque, string bibliothequeCompta, DateOnly du, DateOnly au, HashSet<int> ecartsConnus)
    {
        var config = ConfigurationCopie(bibliotheque, bibliothequeCompta);
        var lu = await new ComptabilisationDb2(config).LireAsync(societe, new SelectionComptabilisation(du, au, Comptabilisees: true), 10000, default);
        Assert.NotNull(lu);
        Assert.False(lu.Value.Tronque);
        var calculees = lu.Value.Factures.Select(f => (f.Entete, f.SocieteComptable,
            Piece: EcrituresFacture.Calculer(f.Entete, f.Lignes, lu.Value.Societe.Parametres))).ToList();

        var reelles = new Dictionary<(int Societe, string Piece, int Date), List<Ligne>>();
        await using (var cnx = BaseDb2.Connexion(config))
        {
            await cnx.OpenAsync();
            foreach (var g in calculees.GroupBy(c => c.SocieteComptable))
                foreach (var paquet in g.Select(c => c.Piece.Piece).Distinct().Chunk(200))
                {
                    var dans = string.Join(", ", paquet.Select(_ => "?"));
                    await using var rd = await Lecteur.ExecuterAsync(cnx, $"""
                        SELECT MPIEC, MDATO, MGEN, MAUX, MSENS, MMEUR, MTVA, MECH, MRGLT, MJAL, MLIB FROM {bibliothequeCompta}.ANA200
                        WHERE RSOC = ? AND MFOLIO = 'PRT' AND MECR = 'EB' AND MPIEC IN ({dans})
                        UNION ALL
                        SELECT RPIECE, RDATA * 10000 + RDATM * 100 + RDATJ, RGEN, RAUX, RSENS, RMEUR, RTVA, RDECH, RRGLT, RJAL, RLIB
                        FROM {bibliothequeCompta}.ANA230 WHERE RSOC = ? AND RFOLIO = 'PRT' AND RWS = 'EB' AND RPIECE IN ({dans})
                        """, default, [g.Key, .. paquet, g.Key, .. paquet]);
                    while (await rd.ReadAsync(default))
                    {
                        var cle = (g.Key, rd.Texte(0), rd.Entier(1));
                        if (!reelles.TryGetValue(cle, out var lignes)) reelles[cle] = lignes = [];
                        lignes.Add(new Ligne(rd.Entier(2), rd.Entier(3), rd.Texte(4)[0], rd.Nombre(5), rd.Texte(6), rd.Entier(7), rd.Texte(8),
                            rd.Texte(9), rd.Texte(10)));
                    }
                }
        }

        // Lignes comparées par compte (FAC212 sépare parfois deux ventes d'un même compte, selon la façon dont l'auxiliaire vide est
        // écrit : même montant au total) ; code TVA des lignes de TVA ignoré (FAC212 y laisse celui du code vente de la première
        // facture d'une série, puis rien : reste d'état du programme, pas une règle)
        static List<Ligne> Tri(IEnumerable<Ligne> l, ISet<int> comptesTva) => l
            .Select(x => comptesTva.Contains(x.General) ? x with { CodeTva = "" } : x)
            .GroupBy(x => x with { Montant = 0 }).Select(g => g.Key with { Montant = g.Sum(x => x.Montant) })
            .OrderBy(x => x.General).ThenBy(x => x.Auxiliaire).ThenBy(x => x.Sens).ThenBy(x => x.Montant).ThenBy(x => x.CodeTva).ToList();
        int identiques = 0, absentes = 0, anomalies = 0, connus = 0;
        var differentes = new List<string>();
        foreach (var (f, soc, p) in calculees)
        {
            if (!p.Comptabilisable)
            {
                if (ecartsConnus.Contains(f.Numero)) { connus++; continue; }
                anomalies++;
                differentes.Add($"{f.Numero} du {f.Date:dd/MM/yyyy} : anomalies {string.Join(" ; ", p.Anomalies)}");
                continue;
            }
            if (!reelles.TryGetValue((soc, p.Piece, BaseDb2.AAAAMMJJ(p.Date)), out var reel)) { absentes++; continue; }
            var comptesTva = p.Ecritures.Where(e => e.Nature == NatureEcriture.Tva).Select(e => e.Compte.General).ToHashSet();
            var attendu = Tri(reel, comptesTva);
            var calcule = Tri(p.Ecritures.Select(e => new Ligne(e.Compte.General, e.Compte.Auxiliaire, e.Sens, e.Montant, e.CodeTva,
                BaseDb2.AAAAMMJJ(p.Echeance), f.Reglement, p.Journal, p.Libelle)), comptesTva);
            if (attendu.SequenceEqual(calcule)) { identiques++; continue; }
            if (ecartsConnus.Contains(f.Numero)) { connus++; continue; }
            differentes.Add($"{f.Numero} du {f.Date:dd/MM/yyyy} pièce {p.Piece} :\n    production : {string.Join("\n                 ", attendu)}"
                + $"\n    calculé    : {string.Join("\n                 ", calcule)}");
        }
        sortie.WriteLine($"{calculees.Count} factures : {identiques} identiques, {differentes.Count - anomalies} différentes, {connus} écarts connus, "
            + $"{anomalies} en anomalie, {absentes} absentes de la comptabilité de la copie");
        foreach (var d in differentes.Take(40)) sortie.WriteLine(d);
        var fichier = Path.Combine(Path.GetTempPath(), $"comparaison-production-{societe}.txt");
        await File.WriteAllLinesAsync(fichier, differentes);
        sortie.WriteLine($"Détail : {fichier}");
        Assert.Empty(differentes);
    }
}
