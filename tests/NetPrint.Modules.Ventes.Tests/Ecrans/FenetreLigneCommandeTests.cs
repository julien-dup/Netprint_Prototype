using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Commandes;
using NetPrint.Noyau.ListesDeChoix;
using NetPrint.Socle;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using static NetPrint.Modules.Ventes.Tests.Ecrans.DonneesCommandes;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Fenêtre de saisie d'une ligne de commande (NEG520 / CTL520) : ouverture (nouvelle ligne, ligne disparue, appel de livraison),
// article complété, prix tapé, adresse de livraison, avertissements acceptés, erreurs sous les zones, report du prix sur les appels.
public sealed class FenetreLigneCommandeTests : ContexteEcran
{
    private readonly ISaisieLignesCommande lignes = Substitute.For<ISaisieLignesCommande>();
    private readonly IAppelsLivraison appels = Substitute.For<IAppelsLivraison>();
    private readonly IListesDeChoix listes = Substitute.For<IListesDeChoix>();
    private readonly List<int?> fermetures = [];

    public FenetreLigneCommandeTests()
    {
        Services.AddSingleton(lignes);
        Services.AddSingleton(appels);
        Services.AddSingleton(listes);
        lignes.NouvelleAsync(Cle, Arg.Any<CancellationToken>()).Returns(_ => Nouvelle());
        // Complément : la ligne revient avec la désignation de l'article et le prix du tarif (sauf prix tapé)
        lignes.CompleterAsync(Cle, Arg.Any<LigneSaisie>(), Arg.Any<CancellationToken>()).Returns(ci =>
        {
            var l = ci.Arg<LigneSaisie>();
            l.Designation = $"Article {l.Article}";
            if (!l.PrixSaisi) l.PrixBrut = 120m;
            l.Montant = (l.PrixBrut ?? 0) * (l.Quantite ?? 0) / 1000;
            return l;
        });
    }

    private static LigneSaisie Nouvelle() => new() { CodeVente = "V01", Quantite = 1000, Unite = "M" };

    private IRenderedComponent<FenetreLigne> Ouvrir(int numero = 0, int origine = 0)
    {
        var fenetre = Render<FenetreLigne>(p => p
            .Add(x => x.Commande, Cle).Add(x => x.NumeroLigne, numero).Add(x => x.LigneOrigine, origine).Add(x => x.ClientArticles, "411100 376")
            .Add(x => x.CodesVente, [new CodeLibelle("V01", "Vente")]).Add(x => x.Unites, [new CodeLibelle("M", "Mille")])
            .Add(x => x.OnFermer, (int? n) => fermetures.Add(n)));
        fenetre.WaitForAssertion(() => Assert.Empty(fenetre.FindAll(".chargement")));
        return fenetre;
    }

    private static AngleSharp.Dom.IElement Bouton(IRenderedComponent<FenetreLigne> f, string texte) =>
        f.FindAll("button").Single(b => b.TextContent.Trim() == texte);

    private static AngleSharp.Dom.IElement Zone(IRenderedComponent<FenetreLigne> f, string libelle) =>
        f.FindAll("label.champ, div.champ").Single(c => c.QuerySelector("span")?.TextContent == libelle).QuerySelector("input, select")!;

    // ---------- Ouverture ----------

    [Fact]
    public void Nouvelle_ligne_demande_de_choisir_l_adresse()
    {
        var f = Ouvrir();

        Assert.Equal("＋ Nouvelle ligne", f.Find(".titre-fenetre").TextContent);
        Assert.Contains("Choisissez où livrer", f.Markup);
        Assert.Empty(f.FindAll(".bascule button.actif"));
    }

    [Fact]
    public async Task Ligne_disparue_le_dit_et_ferme()
    {
        lignes.LireAsync(Cle, 4, Arg.Any<CancellationToken>()).Returns((LigneSaisie?)null);
        var f = Render<FenetreLigne>(p => p.Add(x => x.Commande, Cle).Add(x => x.NumeroLigne, 4).Add(x => x.OnFermer, (int? n) => fermetures.Add(n)));

        f.WaitForAssertion(() => Assert.Equal("Cette ligne n'existe plus.", Dialogues.Courante?.Message));
        await f.InvokeAsync(() => Dialogues.Repondre(true));

        f.WaitForAssertion(() => Assert.Equal([null], fermetures));
    }

    [Fact]
    public void Appel_de_livraison_garde_article_et_prix_de_la_ligne_d_origine()
    {
        appels.NouvelAsync(Cle, 2, Arg.Any<CancellationToken>()).Returns(new LigneSaisie
        {
            Statut = StatutsLigne.Normal, LigneOrigine = 2, ResteOrigine = 5000, Article = "402172", PrixBrut = 120m, Unite = "M",
        });
        var f = Ouvrir(origine: 2);

        Assert.Equal("📦 Nouvel appel de livraison sur la ligne 2", f.Find(".titre-fenetre").TextContent);
        Assert.Contains("reste à appeler 5 000", Texte(f.Find(".bandeau-appel")));
        Assert.True(Zone(f, "Prix").HasAttribute("disabled"));
        Assert.True(f.Find("input[maxlength='15'].court").HasAttribute("disabled"));
        Assert.False(Zone(f, "Quantité").HasAttribute("disabled"));
    }

    // ---------- Saisie ----------

    [Fact]
    public void Article_saisi_complete_la_ligne()
    {
        var f = Ouvrir();

        Changer(f.Find("input[maxlength='15'].court"), "402172");

        f.WaitForAssertion(() => Assert.Equal("Article 402172", Zone(f, "Désignation").GetAttribute("value")));
        Assert.Contains("montant 120,00", Texte(f.Find(".resume-prix")));
    }

    [Fact]
    public void Prix_tape_n_est_plus_remplace_par_le_tarif()
    {
        var f = Ouvrir();
        Changer(f.Find("input[maxlength='15'].court"), "402172");

        Changer(Zone(f, "Prix"), "150");

        f.WaitForAssertion(() => Assert.Contains("prix saisi", f.Find(".resume-prix").TextContent));
        Assert.Contains("montant 150,00", Texte(f.Find(".resume-prix")));
    }

    [Fact]
    public void Adresse_saisie_retrouvee_apres_un_detour_par_l_adresse_du_client()
    {
        var f = Ouvrir();
        Clic(Bouton(f, "Saisie"));
        Changer(Zone(f, "Ville"), "LYON");

        Clic(Bouton(f, "Du client"));
        Assert.Empty(f.FindAll("input[maxlength='38']"));
        Clic(Bouton(f, "Saisie"));

        Assert.Equal("LYON", Zone(f, "Ville").GetAttribute("value"));
    }

    // ---------- Enregistrement ----------

    private void Enregistrer(IRenderedComponent<FenetreLigne> f) => Soumettre(f.Find("form"));

    [Fact]
    public void Ligne_enregistree_ferme_la_fenetre_avec_son_numero()
    {
        lignes.EnregistrerAsync(Cle, Arg.Any<LigneSaisie>(), Arg.Any<CancellationToken>()).Returns(3);
        var f = Ouvrir();

        Enregistrer(f);

        f.WaitForAssertion(() => Assert.Equal([3], fermetures));
        Assert.Contains(Notifications.Liste, n => n.Message == "Ligne 3 enregistrée.");
    }

    [Fact]
    public void Erreurs_affichees_sous_leurs_zones()
    {
        lignes.EnregistrerAsync(Cle, Arg.Any<LigneSaisie>(), Arg.Any<CancellationToken>()).ThrowsAsync(new SaisieInvalideException(
            [new(nameof(LigneSaisie.Article), "Article inexistant."), new(nameof(LigneSaisie.NumeroAdresse), "Choisissez l'adresse de livraison.")]));
        var f = Ouvrir();

        Enregistrer(f);

        f.WaitForAssertion(() => Assert.Equal("2 zones à corriger.", f.Find(".erreur-saisie").TextContent));
        Assert.Equal(["Article inexistant.", "Choisissez l'adresse de livraison."], f.FindAll(".message-erreur").Select(m => m.TextContent));
        Assert.Empty(fermetures);
        Assert.False(Bouton(f, "Enregistrer la ligne").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Avertissements_acceptes_relancent_l_enregistrement()
    {
        var recus = new List<string[]>();
        lignes.EnregistrerAsync(Cle, Arg.Any<LigneSaisie>(), Arg.Any<CancellationToken>()).Returns(ci =>
        {
            recus.Add([.. ci.Arg<LigneSaisie>().AvertissementsAcceptes]);
            return recus.Count == 1
                ? Task.FromException<int>(new SaisieInvalideException([new("STK", "Stock insuffisant."), new("DAT", "Date passée.")]) { Forcable = true })
                : Task.FromResult(3);
        });
        var f = Ouvrir();

        Enregistrer(f);
        f.WaitForAssertion(() => Assert.Equal("• Stock insuffisant.\n• Date passée.\n\nEnregistrer la ligne malgré tout ?", Dialogues.Courante?.Message));
        await f.InvokeAsync(() => Dialogues.Repondre(true));

        f.WaitForAssertion(() => Assert.Equal([3], fermetures));
        Assert.Equal([[], ["STK", "DAT"]], recus);
    }

    [Fact]
    public async Task Avertissements_refuses_laissent_la_ligne_ouverte()
    {
        lignes.EnregistrerAsync(Cle, Arg.Any<LigneSaisie>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new SaisieInvalideException([new("STK", "Stock insuffisant.")]) { Forcable = true });
        var f = Ouvrir();

        Enregistrer(f);
        f.WaitForAssertion(() => Assert.NotNull(Dialogues.Courante));
        await f.InvokeAsync(() => Dialogues.Repondre(false));

        f.WaitForAssertion(() => Assert.False(Bouton(f, "Enregistrer la ligne").HasAttribute("disabled")));
        Assert.Empty(fermetures);
    }

    [Fact]
    public async Task Prix_change_sur_une_ligne_a_la_demande_propose_le_report_sur_ses_appels()
    {
        lignes.LireAsync(Cle, 2, Arg.Any<CancellationToken>()).Returns(new LigneSaisie
        {
            NumeroLigne = 2, Statut = StatutsLigne.ALaDemande, Article = "402172", Quantite = 10000, PrixBrut = 120m, PrixSaisi = true, Unite = "M",
            AdresseSiege = true,
        });
        lignes.EnregistrerAsync(Cle, Arg.Any<LigneSaisie>(), Arg.Any<CancellationToken>()).Returns(2);
        appels.ReporterPrixAsync(Cle, 2, Arg.Any<CancellationToken>()).Returns([5, 6]);
        var f = Ouvrir(numero: 2);
        Changer(Zone(f, "Prix"), "130");

        Enregistrer(f);
        f.WaitForAssertion(() => Assert.Equal("Report du prix", Dialogues.Courante?.Titre));
        await f.InvokeAsync(() => Dialogues.Repondre(true));

        f.WaitForAssertion(() => Assert.Equal([2], fermetures));
        Assert.Contains(Notifications.Liste, n => n.Message == "Prix reporté sur 2 appels (5, 6).");
    }

    [Fact]
    public void Prix_inchange_ne_propose_pas_de_report()
    {
        lignes.LireAsync(Cle, 2, Arg.Any<CancellationToken>()).Returns(new LigneSaisie
        {
            NumeroLigne = 2, Statut = StatutsLigne.ALaDemande, Article = "402172", Quantite = 10000, PrixBrut = 120m, Unite = "M", AdresseSiege = true,
        });
        lignes.EnregistrerAsync(Cle, Arg.Any<LigneSaisie>(), Arg.Any<CancellationToken>()).Returns(2);
        var f = Ouvrir(numero: 2);

        Enregistrer(f);

        f.WaitForAssertion(() => Assert.Equal([2], fermetures));
        Assert.Null(Dialogues.Courante);
    }

    [Fact]
    public void Bouton_grise_pendant_l_enregistrement()
    {
        var retenue = new TaskCompletionSource<int>();
        lignes.EnregistrerAsync(Cle, Arg.Any<LigneSaisie>(), Arg.Any<CancellationToken>()).Returns(retenue.Task);
        var f = Ouvrir();

        Enregistrer(f);

        Assert.True(Bouton(f, "Enregistrer la ligne").HasAttribute("disabled"));
        retenue.SetResult(3);
        f.WaitForAssertion(() => Assert.Equal([3], fermetures));
    }
}
