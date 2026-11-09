using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Devis;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Légende de la décomposition (lot D1) : la lettre d'un chapitre est sa position, elle ne change jamais
public class FenetreLegendeTests : ContexteEcran
{
    private FenetreLegende.Resultat? resultat;
    private bool ferme;

    public FenetreLegendeTests() => Services.AddScoped<EtatConsultationDevis>();

    private IRenderedComponent<FenetreLegende> Ouvrir(params ChapitreLegende[] legende) =>
        Render<FenetreLegende>(p => p
            .Add(f => f.Legende, legende)
            .Add(f => f.OnFermer, r => { resultat = r; ferme = true; }));

    private static ChapitreLegende Chapitre(string titre, params string[] valeurs) => new(titre, valeurs);

    private static void Valider(IRenderedComponent<FenetreLegende> fenetre) => fenetre.Find("button.bouton-principal").Click();

    private static void Vider(IRenderedComponent<FenetreLegende> fenetre, int chapitre) =>
        fenetre.FindAll(".chapitre-legende")[chapitre].QuerySelector("button[title^='Vider']")!.Click();

    [Fact]
    public void Ok_sans_modification_garde_un_chapitre_intermediaire_sans_nom_a_sa_place()
    {
        var fenetre = Ouvrir(Chapitre("Atelier", "Impression"), Chapitre(""), Chapitre("Client", "Interne"));

        Valider(fenetre);

        Assert.True(ferme);
        Assert.Equal(3, resultat!.Legende.Count);
        Assert.True(resultat.Legende[1].EstVide);
        Assert.Equal("Client", resultat.Legende[2].Titre);
        Assert.Equal(["Interne"], resultat.Legende[2].Valeurs);
    }

    [Fact]
    public void Vider_un_chapitre_intermediaire_ne_decale_pas_les_suivants()
    {
        var fenetre = Ouvrir(Chapitre("Atelier", "Impression"), Chapitre("Service", "Ventes"), Chapitre("Client", "Interne"));

        Vider(fenetre, 1);
        Valider(fenetre);

        Assert.Equal(["Atelier", "", "Client"], resultat!.Legende.Select(c => c.Titre));
        Assert.True(resultat.Legende[1].EstVide);
        Assert.Empty(resultat.Legende[1].Valeurs);
    }

    [Fact]
    public void Les_chapitres_vides_en_fin_de_legende_sont_retires()
    {
        var fenetre = Ouvrir(Chapitre("Atelier", "Impression"), Chapitre("Service"), Chapitre(""));

        Vider(fenetre, 1);
        Valider(fenetre);

        Assert.Equal(["Atelier"], resultat!.Legende.Select(c => c.Titre));
    }

    [Fact]
    public void Un_titre_efface_d_un_chapitre_qui_a_des_valeurs_est_refuse()
    {
        var fenetre = Ouvrir(Chapitre("Atelier", "Impression"), Chapitre("Service", "Ventes"));

        fenetre.FindAll("input.titre-chapitre")[1].Change("");
        Valider(fenetre);

        Assert.False(ferme);
        Assert.Contains("La désignation doit être renseignée.", Texte(fenetre.Find("p.erreur")));
        Assert.Contains("en-erreur", fenetre.FindAll(".chapitre-legende")[1].ClassName);
    }

    [Fact]
    public void Annuler_ne_renvoie_rien()
    {
        var fenetre = Ouvrir(Chapitre("Atelier", "Impression"));

        fenetre.FindAll("button").Single(b => b.TextContent.Trim() == "Annuler").Click();

        Assert.True(ferme);
        Assert.Null(resultat);
    }
}
