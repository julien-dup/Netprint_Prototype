using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Lot P6c : répartition des articles par planche (DOSREP)
public sealed class EcranRepartitionTests : ContexteEcran
{
    private readonly IRepartitionDossier service = Substitute.For<IRepartitionDossier>();

    public EcranRepartitionTests() => Services.AddSingleton(service);

    private void Dossier(int? etude = null, IReadOnlySet<int>? textes = null)
    {
        var s = new SaisieRepartition { Etude = etude };
        s.Planches[0] = new PlancheRepartition { Poses = 3, Code = "1", Forme = 10987, Process = 26 };
        s.Planches[1] = new PlancheRepartition { Poses = 2, Code = "2", Forme = 10987, Process = 27 };
        var a = new LigneRepartition { Ligne = 1, Article = "663177", Quantite = 9_000, Designation = "Étui 50" };
        a.Poses[0] = 2;
        a.Poses[1] = 1;
        var c = new LigneRepartition { Ligne = 3, Article = "663178", Quantite = 3_000, Designation = "Étui 80" };
        c.Poses[0] = 1;
        c.Poses[1] = 1;
        s.Lignes.AddRange([a, c]);
        service.LireAsync(24722, "X", Arg.Any<CancellationToken>()).Returns(new RepartitionLue(24722, "X", "Étuis", false, true,
            new ParametresRepartition(true, false, false), 1701, false, textes ?? new HashSet<int>(), s, "emp"));
    }

    private IRenderedComponent<PageRepartition> Ouvrir()
    {
        var ecran = Render<PageRepartition>(p => p.Add(x => x.Numero, 24722).Add(x => x.Cle, "X"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public void Planches_articles_et_totaux()
    {
        Dossier();
        var ecran = Ouvrir();

        Assert.Equal(5, ecran.FindAll(".grille-repartition thead th.col-planche").Count);   // 5 planches au moins
        Assert.Equal(2, ecran.FindAll(".grille-repartition .lignes-articles tr").Count);
        var exemplaires = ecran.FindAll(".grille-repartition tfoot tr").Single(t => t.TextContent.Contains("Exemplaires"));
        Assert.Contains("7 500", Texte(exemplaires));        // 9 000 × 2/3 + 3 000 × 1/2
        Assert.Contains("étude du devis : 1701", Texte(ecran.Find(".barre-outils")));
        Assert.Equal("api/production/dossiers/24722/X/repartition/pdf", ecran.Find("a[title^='Édition de la répartition']").GetAttribute("href"));
    }

    // Revue du 17/11 : « on ne peut pas ajouter de colonne » (l'AS400 donne les 15 planches par blocs de 5) : « ＋ Planche »
    [Fact]
    public void Ajout_d_une_colonne_de_planche_jusqu_a_15()
    {
        Dossier();
        var ecran = Ouvrir();

        ecran.Find(".bouton-ajout-planche").Click();
        Assert.Equal(6, ecran.FindAll(".grille-repartition thead th.col-planche").Count);
        Assert.Equal(6, ecran.FindAll(".grille-repartition .lignes-articles tr:first-child td").Count);

        for (var i = 0; i < 20 && ecran.FindAll(".bouton-ajout-planche").Count > 0; i++) ecran.Find(".bouton-ajout-planche").Click();
        Assert.Equal(15, ecran.FindAll(".grille-repartition thead th.col-planche").Count);
        Assert.Empty(ecran.FindAll(".bouton-ajout-planche"));
    }

    // Sans le droit « Édition », pas de lien vers le PDF
    [Fact]
    public void Lien_d_edition_masque_sans_le_droit()
    {
        Dossier();
        Services.GetRequiredService<IEditionsDossier>().PeutEditerAsync(Arg.Any<CancellationToken>()).Returns(false);
        var ecran = Ouvrir();

        Assert.Empty(ecran.FindAll("a[title^='Édition de la répartition']"));
    }

    [Fact]
    public async Task Etude_chargee_reprend_les_poses_et_garde_les_process()
    {
        Dossier();
        var planches = Enumerable.Range(0, 15).Select(n => new PlancheRepartition { Poses = n == 0 ? 4 : null, Code = n == 0 ? "1" : "", Forme = n == 0 ? 555 : null })
            .ToList();
        service.ChargerEtudeAsync(24722, "X", 1701, false, Arg.Any<CancellationToken>()).Returns(new EtudeChargee(1701, planches,
            new Dictionary<string, int[]> { ["663177|"] = [3, .. new int[14]], ["663178|"] = [1, .. new int[14]] }));
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Charger l'étude"));
        ecran.WaitForAssertion(() => Assert.Contains("seront remplacés", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Contains("Étude 1701 rattachée", ecran.Find(".compteur").TextContent));
        Assert.True(ecran.Find("input[title='Poses de la planche 1']").HasAttribute("disabled"));
        Assert.Equal("26", ecran.Find("input[title='Process de la planche 1']").GetAttribute("value"));
        Clic(Bouton(ecran, "Enregistrer"));
        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(24722, "X", Arg.Is<SaisieRepartition>(s => s.Etude == 1701 && s.Planches[0].Poses == 4
            && s.Planches[0].Process == 26 && s.Planches[1].Poses == null && s.Lignes[0].Poses[0] == 3), "emp", Arg.Any<CancellationToken>());
    }

    // Revue du 17/11 : recherche (⋯ / F4) de l'étude d'imposition, comme le F4 d'ETU010R
    [Fact]
    public async Task Etude_choisie_dans_la_liste()
    {
        Dossier();
        var ecran = Ouvrir();
        var fenetres = Services.GetRequiredService<NetPrint.Web.Commun.FenetresChoix>();

        Clic(ecran.FindAll(".barre-outils .bouton-liste").Single());
        ecran.WaitForAssertion(() => Assert.Equal(NetPrint.Noyau.ListesDeChoix.ListeChoix.EtudeImposition, fenetres.Courante?.Liste));
        await ecran.InvokeAsync(() => fenetres.Courante!.Reponse.SetResult(
            new NetPrint.Noyau.ListesDeChoix.LigneChoix(["1698"], ["1698", "28/10/2026", "COUVERCLES 1 KG", "", ""])));

        ecran.WaitForAssertion(() => Assert.Equal("1698", ecran.Find("input[title^=\"N° de l\"]").GetAttribute("value")));
        Assert.False(Bouton(ecran, "Charger l'étude").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Texte_du_process_retire_confirme()
    {
        Dossier(textes: new HashSet<int> { 27 });
        var ecran = Ouvrir();

        Changer(ecran.Find("input[title='Process de la planche 2']"), "");
        Clic(Bouton(ecran, "Enregistrer"));
        ecran.WaitForAssertion(() => Assert.Contains("process 27", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(false));

        await service.DidNotReceiveWithAnyArgs().EnregistrerAsync(default, default!, default!, default!, default);
    }

    [Fact]
    public void Erreurs_par_planche()
    {
        Dossier();
        service.EnregistrerAsync(default, default!, default!, default!, default).ThrowsAsyncForAnyArgs(
            new SaisieRepartitionInvalideException([new ErreurRepartition(-1, 1, "Poses", "Les articles ont 2 poses sur cette planche.")]));
        var ecran = Ouvrir();

        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains("2 poses", ecran.Find(".grille-repartition .en-erreur .message-erreur").TextContent));
    }
}
