using Microsoft.Extensions.Logging.Abstractions;
using NetPrint.Modules.Facturation.Contrats;
using NetPrint.Modules.Facturation.Donnees;
using NetPrint.Modules.Facturation.Services;
using NetPrint.Noyau.Droits;
using NetPrint.Noyau.Messagerie;
using NetPrint.Noyau.Societes;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Droits;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Facturation.Tests;

// Représentant limité de la facturation, lu par la portée du droit d'accès (IDroits) : null = pas de restriction, sinon le
// représentant (0 pour un profil limité sans représentant : seulement les factures sans représentant, jamais tout). Tests sur
// NP11F en lecture seule (société 8) : une facture réelle et son représentant (FDREP) lus par requête, portée simulée.
public class PorteeFacturesTests
{
    private const int Soc = 8;
    private static readonly UtilisateurConnecte Utilisateur = new("NP11", Soc, "TEST", 411100);
    private static readonly IUtilisateurCourant Courant = new DroitsSimules.UtilisateurFactice(Utilisateur);

    private static DroitsSimules Droits(int? representant) => new(Courant) { RepresentantImpose = representant };

    [Fact]
    public async Task Representant_impose_lu_sur_la_portee()
    {
        var tout = Droits(null);
        Assert.Null(await tout.RepresentantImposeAsync());
        var limite = Droits(12);
        Assert.Equal(12, await limite.RepresentantImposeAsync());
        var sansRepresentant = Droits(0);
        Assert.Equal(0, await sansRepresentant.RepresentantImposeAsync());
        Assert.Equal([1, 1, 1], new[] { tout.LecturesPortee, limite.LecturesPortee, sansRepresentant.LecturesPortee });
        // Portée limitée sans représentant renseigné : 0, jamais « tout »
        Assert.Equal(0, RepresentantImpose.Depuis(new Portee(true, null)));
    }

    // Facture réelle de la société de test avec un représentant (FDREP > 0), pas supprimée
    private static async Task<(int Numero, DateOnly Date, int Representant)> FactureAvecRepresentantAsync()
    {
        var config = BaseDeTest.Configuration;
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync();
        await using var rd = await Lecteur.ExecuterAsync(cnx, $"""
            SELECT RNFAC, FDANNE, FDMOIS, FDJOUR, FDREP FROM {BaseDb2.Bibliotheque(config)}.FAC080
            WHERE RSOC = ? AND FDEDIT <> 'S' AND FDREP > 0 AND FDANNE > 0
            ORDER BY FDANNE DESC, FDMOIS DESC, FDJOUR DESC, RNFAC DESC FETCH FIRST 1 ROW ONLY
            """, default, Soc);
        Assert.True(await rd.ReadAsync(default), "Aucune facture avec représentant dans la société de test.");
        return (rd.Entier(0), new DateOnly(rd.Entier(1), rd.Entier(2), rd.Entier(3)), rd.Entier(4));
    }

    [FactDb2]
    public async Task Profil_limite_ne_voit_que_ses_factures()
    {
        var (numero, date, rep) = await FactureAvecRepresentantAsync();
        var autre = rep + 1;
        ConsultationFacturesService Service(int? representant) => new(new ConsultationFacturesDb2(BaseDeTest.Configuration), Droits(representant), Courant);
        CriteresFactures Criteres(int? representant = null) => new() { Numero = numero, Du = date, Au = date, Representant = representant };

        // Son représentant : la facture est vue, même si l'écran demande un autre représentant (critère ignoré)
        Assert.Contains((await Service(rep).RechercherAsync(Criteres(autre))).Lignes, f => f.Numero == numero);
        Assert.NotNull(await Service(rep).LireAsync(numero, date));

        // Un autre représentant : ni dans la liste (même en demandant le bon représentant), ni en fiche
        Assert.DoesNotContain((await Service(autre).RechercherAsync(Criteres(rep))).Lignes, f => f.Numero == numero);
        Assert.Null(await Service(autre).LireAsync(numero, date));

        // Profil limité sans représentant (0) : seulement les factures sans représentant
        Assert.DoesNotContain((await Service(0).RechercherAsync(Criteres())).Lignes, f => f.Numero == numero);
        Assert.Null(await Service(0).LireAsync(numero, date));

        // Pas de restriction : vue, et le critère « représentant » de l'écran s'applique
        Assert.Contains((await Service(null).RechercherAsync(Criteres(rep))).Lignes, f => f.Numero == numero);
        Assert.DoesNotContain((await Service(null).RechercherAsync(Criteres(autre))).Lignes, f => f.Numero == numero);

        // Accès pour la saisie : facture d'un autre représentant refusée ; facture introuvable : accessible (comportement conservé)
        var donnees = new ConsultationFacturesDb2(BaseDeTest.Configuration);
        Assert.True(await donnees.AccessibleAsync(Soc, rep, numero, date, default));
        Assert.False(await donnees.AccessibleAsync(Soc, autre, numero, date, default));
        Assert.False(await donnees.AccessibleAsync(Soc, 0, numero, date, default));
        Assert.True(await donnees.AccessibleAsync(Soc, null, numero, date, default));
        Assert.True(await donnees.AccessibleAsync(Soc, autre, numero, date.AddDays(1), default));
    }

    // Client facturé (société de test) pris en charge par l'envoi (mail PDF), avec au moins deux factures envoyables d'un même
    // représentant : ses deux plus récentes
    private static async Task<(int General, int Client, int Representant, List<FactureAEnvoyer> Factures)?> EnvoiDeDeuxFacturesAsync()
    {
        var config = BaseDeTest.Configuration;
        var b = BaseDb2.Bibliotheque(config);
        await using var cnx = BaseDb2.Connexion(config);
        await cnx.OpenAsync();
        const string Envoyables = "a.FDEDT = 'O' AND a.FDEDIT <> 'S' AND a.FDNONE <> 'O' AND a.FDCLIF <> 0 AND a.FDANNE > 0";
        int gen, cli, rep;
        await using (var rd = await Lecteur.ExecuterAsync(cnx, $"""
            SELECT a.FDGENF, a.FDCLIF, a.FDREP, COUNT(*) FROM {b}.FAC080 a
            JOIN {b}.AA0003 c ON c.RSOC = a.RSOC AND c.RGEN = a.FDGENF AND c.RCLI = a.FDCLIF
            LEFT OUTER JOIN {b}.PRT057F p ON p.RSOC = a.RSOC AND p.RGEN = a.FDGENF AND p.RCLI = a.FDCLIF
            WHERE a.RSOC = ? AND {Envoyables}
              AND (p.RSOC IS NULL OR (TRIM(p.PFFTP) IN ('', 'N') AND TRIM(p.PFFMT) IN ('', 'PDF', 'PDF1')))
            GROUP BY a.FDGENF, a.FDCLIF, a.FDREP HAVING COUNT(*) >= 2
            ORDER BY MAX(a.FDANNE * 10000 + a.FDMOIS * 100 + a.FDJOUR) DESC FETCH FIRST 1 ROW ONLY
            """, default, Soc))
        {
            if (!await rd.ReadAsync(default)) return null;
            (gen, cli, rep) = (rd.Entier(0), rd.Entier(1), rd.Entier(2));
        }
        var factures = new List<FactureAEnvoyer>();
        await using (var rd = await Lecteur.ExecuterAsync(cnx, $"""
            SELECT a.RNFAC, a.FDANNE, a.FDMOIS, a.FDJOUR FROM {b}.FAC080 a
            WHERE a.RSOC = ? AND a.FDGENF = ? AND a.FDCLIF = ? AND a.FDREP = ? AND {Envoyables}
            ORDER BY a.FDANNE DESC, a.FDMOIS DESC, a.FDJOUR DESC, a.RNFAC DESC FETCH FIRST 2 ROWS ONLY
            """, default, Soc, gen, cli, rep))
            while (await rd.ReadAsync(default))
                factures.Add(new FactureAEnvoyer(rd.Entier(0), new DateOnly(rd.Entier(1), rd.Entier(2), rd.Entier(3)), false, "", 0, ""));
        return (gen, cli, rep, factures);
    }

    // Envoi manuel de deux factures préparé jusqu'aux PDF (brouillon : rien n'est envoyé ; journal des envois factice : rien
    // n'est écrit) : la portée est lue une fois pour l'action, pas une fois par facture
    [FactDb2]
    public async Task Un_envoi_de_plusieurs_factures_ne_lit_la_portee_qu_une_fois()
    {
        var lot = await EnvoiDeDeuxFacturesAsync();
        Assert.True(lot is not null, "Aucun client de la société de test avec deux factures envoyables d'un même représentant.");
        var (gen, cli, rep, factures) = lot.Value;
        var config = BaseDeTest.Configuration;
        var droits = Droits(rep);
        var edition = Edition(droits);
        var journal = new JournalFactice();
        var envoi = new EnvoiFacturesService(new EnvoiFacturesDb2(config), droits, edition, null!, null!, journal, null!, new SansSociete(),
            Courant, NullLogger<EnvoiFacturesService>.Instance);

        var message = await envoi.PreparerMessageAsync(new EnvoiFactures(gen, cli, factures, ["essai@exemple.invalid"], []));

        Assert.NotEmpty(message.Contenu);
        Assert.Equal(2, journal.Pdf);   // un PDF par facture, tracé (sans écriture)
        Assert.Equal(1, droits.LecturesPortee);

        // L'édition seule : la méthode publique lit la portée une fois ; la variante interne, appelée dans les boucles, jamais
        var seule = Droits(rep);
        var pdf = await Edition(seule).EditerAsync(factures[0].Numero, factures[0].Date);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf.Contenu, 0, 4));
        Assert.Equal(1, seule.LecturesPortee);
        var boucle = Droits(rep);
        foreach (var f in factures) await Edition(boucle).EditerAsync(f.Numero, f.Date, rep, default);
        Assert.Equal(0, boucle.LecturesPortee);

        // Variante interne avec un autre représentant déjà lu : même refus que la méthode publique
        var e = await Assert.ThrowsAsync<NetPrint.Socle.RegleMetierException>(() => Edition(boucle).EditerAsync(factures[0].Numero, factures[0].Date, rep + 1, default));
        Assert.Contains("n'existe pas ou ne vous est pas accessible", e.Message);
    }

    private static EditionFacturesService Edition(IDroits droits)
    {
        var config = BaseDeTest.Configuration;
        return new EditionFacturesService(new ConsultationFacturesService(new ConsultationFacturesDb2(config), droits, Courant),
            new ConsultationFacturesDb2(config), new CalculFacturesDb2(config), new EditionFacturesDb2(config),
            new EditionDefinitiveDb2(config, new CalculFacturesDb2(config)), droits, new SansSociete(), Courant);
    }

    private sealed class SansSociete : ISocietes
    {
        public Task<string?> LireNomAsync(int societe, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<IReadOnlyList<(int Societe, string Nom)>> ListerAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<(int Societe, string Nom)>>([]);
        public Task<IdentiteSociete?> LireIdentiteAsync(int societe, string enseigne = "", string typeLogo = "", CancellationToken ct = default) =>
            Task.FromResult<IdentiteSociete?>(null);
    }

    // Journal des envois sans écriture : compte les PDF tracés
    private sealed class JournalFactice : IJournalEnvois
    {
        public int Pdf { get; private set; }

        public Task EcrireAsync(IReadOnlyList<EnvoiDocument> envois, CancellationToken ct = default)
        {
            Pdf += envois.Count;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<EnvoiJournalise>> LireAsync(int societe, string type, int dossier, string cle, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<(string Nom, byte[] Contenu)?> LirePdfAsync(int societe, long id, string type, int dossier, string cle, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<EnvoiJournalise>> LireDocumentAsync(int societe, string type, int document, CancellationToken ct = default) =>
            throw new NotSupportedException();
        public Task<(string Nom, byte[] Contenu)?> LirePdfDocumentAsync(int societe, long id, string type, int document, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }
}
