using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Production.Ecrans.Dossiers;
using NetPrint.Modules.Production.Services;
using NetPrint.Socle;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace NetPrint.Modules.Production.Tests.Ecrans;

// Lot P8a : ARC d'un dossier de fabrication simple (ARC100)
public sealed class EcranArcTests : ContexteEcran
{
    private readonly IArcDossier service = Substitute.For<IArcDossier>();

    public EcranArcTests() => Services.AddSingleton(service);

    private static readonly PrixArc Prix = new(25_500, "LM", 12.50m, 4m);
    private static readonly EnvoiArc Envoi = new("arc@client.fr", "", "rep@imprimerie.fr", "IMPRIMERIE : Accusé de Réception de Commande 851754 Étiquettes", false);

    private static ArcDossierLu Lu(bool existe = true, bool commandeSimple = true, bool solde = false, CorpsPrecedent? precedent = null) =>
        new(85175, "4", "Étiquettes", commandeSimple, solde, !solde, true, existe,
            [new("IMPRIMERIE DU NORD", true, "1"), new("Corps", false, "3"), new("Prix 318,75", false, "4"), new("Pied", false, "5")],
            existe ? "emp" : "0\n", precedent, Prix, "euros", "prix", Envoi, "rep@imprimerie.fr", [new("M. ARC", "arc@client.fr", true)], true, "", null);

    private IRenderedComponent<PageArc> Ouvrir(ArcDossierLu lu)
    {
        service.LireAsync(85175, "4", Arg.Any<CancellationToken>()).Returns(lu);
        var ecran = Render<PageArc>(p => p.Add(x => x.Numero, 85175).Add(x => x.Cle, "4"));
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    [Fact]
    public void Texte_avec_chapitres_et_gras()
    {
        var ecran = Ouvrir(Lu());

        var lignes = ecran.FindAll(".grille-arc tbody tr");
        Assert.Equal(4, lignes.Count);
        Assert.Contains("gras", lignes[0].ClassName);
        Assert.Equal("IMPRIMERIE DU NORD", ecran.Find(".grille-arc input").GetAttribute("value"));
        Assert.Contains("4", lignes[2].Children[1].TextContent);
        Assert.Empty(ecran.FindAll(".arc-genere"));
        Assert.Contains(ecran.FindAll("a"), a => a.TextContent.Contains("Aperçu PDF") && a.GetAttribute("href")!.EndsWith("/arc/pdf?apercu=true"));
    }

    // Insertion (chapitre de la ligne suivante), gras, enregistrement avec l'envoi saisi et l'empreinte de lecture
    [Fact]
    public async Task Retouche_puis_enregistrement()
    {
        var ecran = Ouvrir(Lu());

        Clic(ecran.FindAll(".grille-arc button[title='Insérer une ligne au-dessus']")[1]);
        Changer(ecran.FindAll(".grille-arc input")[1], "Ligne ajoutée");
        Clic(ecran.FindAll(".grille-arc button[title='Mettre en gras']")[0]);   // la ligne 1 est déjà en gras
        Clic(ecran.FindAll(".grille-arc button[title='Supprimer la ligne']")[4]);
        Changer(ecran.FindAll(".envoi-arc input")[2], "autre@imprimerie.fr");
        Clic(Bouton(ecran, "Enregistrer"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Genre == "succes"));
        await service.Received(1).EnregistrerAsync(85175, "4", Arg.Is<IReadOnlyList<LigneArc>>(l =>
                l.Count == 4 && l[1] == new LigneArc("Ligne ajoutée", true, "3") && l[3].Chapitre == "4"),
            Arg.Is<EnvoiArc>(e => e.Destinataire == "arc@client.fr" && e.Expediteur == "autre@imprimerie.fr"), "emp", Arg.Any<CancellationToken>());
    }

    // Texte modifié : pas d'aperçu ni d'envoi avant l'enregistrement
    [Fact]
    public void Envoi_et_apercu_apres_enregistrement_seulement()
    {
        var ecran = Ouvrir(Lu());
        Assert.False(Bouton(ecran, "Envoyer par e-mail").HasAttribute("disabled"));

        Changer(ecran.FindAll(".grille-arc input")[0], "Autre client");

        Assert.True(Bouton(ecran, "Envoyer par e-mail").HasAttribute("disabled"));
        Assert.True(Bouton(ecran, "Aperçu PDF").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Envoi_par_e_mail()
    {
        var ecran = Ouvrir(Lu());

        Changer(ecran.Find(".envoi-arc input[type=checkbox]"), true);
        Clic(Bouton(ecran, "Envoyer par e-mail"));

        ecran.WaitForAssertion(() => Assert.Contains(Notifications.Liste, n => n.Message == "ARC envoyé."));
        await service.Received(1).EnvoyerAsync(85175, "4", Arg.Is<EnvoiArc>(e => e.CopieRepresentant && e.Objet == Envoi.Objet), Arg.Any<CancellationToken>());
    }

    // Création : texte généré signalé ; reprise du corps de l'ARC du dossier précédent à la place du chapitre 3, après confirmation
    [Fact]
    public async Task Creation_et_reprise_du_dossier_precedent()
    {
        var ecran = Ouvrir(Lu(existe: false, precedent: new CorpsPrecedent("85000/1", [new("Corps précédent", true, "3"), new("suite", false, "3")])));

        Assert.Contains("pas encore enregistré", ecran.Find(".arc-genere").TextContent);
        Clic(Bouton(ecran, "Reprendre le corps de l'ARC du dossier précédent 85000/1"));
        ecran.WaitForAssertion(() => Assert.Contains("remplace le chapitre 3", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Equal(5, ecran.FindAll(".grille-arc tbody tr").Count));
        Assert.Equal("Corps précédent", ecran.FindAll(".grille-arc input")[1].GetAttribute("value"));
        await service.DidNotReceiveWithAnyArgs().EnregistrerAsync(default, default!, default!, default!, default!, default);
    }

    // F13 : régénération confirmée car elle écrase des retouches
    [Fact]
    public async Task Regenerer_demande_confirmation()
    {
        service.GenererAsync(85175, "4", null, Arg.Any<CancellationToken>()).Returns([new LigneArc("Nouveau", false, "2")]);
        var ecran = Ouvrir(Lu());

        Clic(Bouton(ecran, "Régénérer"));
        ecran.WaitForAssertion(() => Assert.Contains("retouches seront perdues", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Single(ecran.FindAll(".grille-arc tbody tr")));
    }

    // F10 : chapitre 1 remplacé, le reste gardé
    [Fact]
    public async Task Regenerer_l_adresse()
    {
        service.GenererAsync(85175, "4", "1", Arg.Any<CancellationToken>()).Returns([new LigneArc("NOUVELLE ADRESSE", false, "1"), new LigneArc("LILLE", false, "1")]);
        var ecran = Ouvrir(Lu());

        Clic(Bouton(ecran, "Régénérer l'adresse"));
        ecran.WaitForAssertion(() => Assert.NotNull(Dialogues.Courante));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Equal(5, ecran.FindAll(".grille-arc tbody tr").Count));
        Assert.Equal(["NOUVELLE ADRESSE", "LILLE", "Corps", "Prix 318,75", "Pied"], ecran.FindAll(".grille-arc input").Select(i => i.GetAttribute("value")));
    }

    // F14 : prix confirmés, chapitre 4 remplacé par celui renvoyé
    [Fact]
    public async Task Confirmation_des_prix()
    {
        service.ConfirmerPrixAsync(85175, "4", Arg.Any<PrixArc>(), "prix", Arg.Any<CancellationToken>())
            .Returns(new PrixConfirmes([new LigneArc("Prix 500,00", false, "4"), new LigneArc("le mille", false, "4")], Prix with { PrixUnitaire = 20m }, "prix2"));
        var ecran = Ouvrir(Lu());

        Clic(Bouton(ecran, "Confirmer les prix"));
        Changer(ecran.FindAll(".confirmation-prix input")[2], "20");
        Clic(Bouton(ecran, "Valider les prix"));

        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".confirmation-prix")));
        Assert.Equal(["IMPRIMERIE DU NORD", "Corps", "Prix 500,00", "le mille", "Pied"], ecran.FindAll(".grille-arc input").Select(i => i.GetAttribute("value")));
        await service.Received(1).ConfirmerPrixAsync(85175, "4", new PrixArc(25_500, "LM", 20m, 4m), "prix", Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Refus_des_prix_en_dialogue()
    {
        service.ConfirmerPrixAsync(default, default!, default!, default!, default)
            .ThrowsAsyncForAnyArgs(new RegleMetierException("L'unité de vente « ZZ » n'existe pas (table UV)."));
        var ecran = Ouvrir(Lu());

        Clic(Bouton(ecran, "Confirmer les prix"));
        Clic(Bouton(ecran, "Valider les prix"));

        ecran.WaitForAssertion(() => Assert.Contains("n'existe pas", Dialogues.Courante?.Message));
    }

    [Fact]
    public void Of_refuse_et_dossier_solde_en_lecture_seule()
    {
        var of = Ouvrir(Lu(commandeSimple: false));
        Assert.Contains("ne concerne que les fabrications simples", of.Markup);
        Assert.Empty(of.FindAll(".grille-arc"));

        var solde = Ouvrir(Lu(solde: true));
        Assert.Contains("Dossier soldé", solde.Find(".compteur").TextContent);
        Assert.Empty(solde.FindAll("button.bouton-principal"));
        Assert.Empty(solde.FindAll(".actions-ligne"));
    }
}
