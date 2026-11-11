using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Ecrans.Proformas;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;

namespace NetPrint.Modules.Ventes.Tests.Ecrans;

// Écrans des proformas : liste (rien chargé à l'ouverture), fiche (boutons selon l'état, suppression confirmée) et passage en
// commande (client de destination, avertissements acceptés puis création relancée, bouton grisé pendant la création).
// Les services simulés répondent de façon asynchrone : après un clic, le test attend l'état final (WaitForAssertion).
public sealed class EcransProformasTests : ContexteEcran
{
    private readonly ProformasSimulees proformas = new();
    private readonly PassageEnCommandeSimule passage = new();

    public EcransProformasTests()
    {
        Services.AddSingleton<IProformas>(proformas);
        Services.AddSingleton<IPassageEnCommandeProforma>(passage);
        Services.AddScoped<EtatListeProformas>();
    }

    // Bouton par la fin de son libellé (sans l'icône) : « Supprimer » ne trouve pas « Supprimer la ligne »
    private static IElement Bouton<T>(IRenderedComponent<T> ecran, string texte) where T : IComponent =>
        ecran.FindAll("button").Single(b => b.TextContent.Trim().EndsWith(texte, StringComparison.Ordinal));

    private static bool ABouton<T>(IRenderedComponent<T> ecran, string texte) where T : IComponent =>
        ecran.FindAll("button").Any(b => b.TextContent.Trim().EndsWith(texte, StringComparison.Ordinal));

    // Écran affiché, lecture terminée
    private static IRenderedComponent<T> Charge<T>(IRenderedComponent<T> ecran) where T : IComponent
    {
        ecran.WaitForAssertion(() => Assert.Empty(ecran.FindAll(".chargement")));
        return ecran;
    }

    private IRenderedComponent<PageProforma> Fiche(int numero) => Charge(Render<PageProforma>(p => p.Add(x => x.Numero, numero)));

    private IRenderedComponent<PagePassageEnCommande> Passage(int numero) =>
        Charge(Render<PagePassageEnCommande>(p => p.Add(x => x.Numero, numero)));

    private IRenderedComponent<ListeProformas> Rechercher(IRenderedComponent<ListeProformas> ecran)
    {
        Soumettre(ecran.Find("form"));
        return Charge(ecran);
    }

    // ---------- Liste ----------

    [Fact]
    public void Liste_ne_charge_rien_a_l_ouverture()
    {
        var ecran = Render<ListeProformas>();

        Assert.Empty(proformas.Appels);
        Assert.Contains("Saisissez vos critères", ecran.Find(".compteur").TextContent);
        Assert.Empty(ecran.FindAll("table"));
    }

    [Fact]
    public void Liste_affiche_le_resultat_de_la_recherche()
    {
        proformas.Rechercher = _ => new(
        [
            new ProformaResume(115, new DateOnly(2026, 11, 2), "411100 376", "CLARINS", "PARIS", "REF-A", 1234.5m, "DLP", false),
            new ProformaResume(114, new DateOnly(2026, 11, 1), "P 00012", "PROSPECT", "LYON", "", 10m, "JUL", true),
        ], false);
        var ecran = Rechercher(Render<ListeProformas>());

        Assert.Equal(["Rechercher"], proformas.Appels);
        Assert.Contains("2 proformas", Texte(ecran.Find(".compteur")));
        var lignes = ecran.FindAll("tbody tr");
        Assert.Equal(2, lignes.Count);
        Assert.Contains("1 234,50", Texte(lignes[0]));
        Assert.DoesNotContain("Passée en commande", lignes[0].TextContent);
        Assert.Contains("Passée en commande", lignes[1].TextContent);
        Assert.Equal("ventes/proformas/115", lignes[0].QuerySelector("a")!.GetAttribute("href"));
    }

    [Fact]
    public void Liste_grise_le_bouton_pendant_la_recherche()
    {
        proformas.Retenue = new TaskCompletionSource();
        var ecran = Render<ListeProformas>();

        Soumettre(ecran.Find("form"));

        ecran.WaitForAssertion(() => Assert.True(Bouton(ecran, "Rechercher").HasAttribute("disabled")));
        proformas.Retenue.SetResult();
        Charge(ecran);
        Assert.False(Bouton(ecran, "Rechercher").HasAttribute("disabled"));
        Assert.Contains("Aucune proforma ne correspond", ecran.Markup);
    }

    [Fact]
    public void Liste_affiche_la_regle_refusee_dans_un_dialogue()
    {
        proformas.Rechercher = _ => throw new RegleMetierException("Choisissez un client ou un prospect, pas les deux.");
        var ecran = Render<ListeProformas>();

        Soumettre(ecran.Find("form"));

        ecran.WaitForAssertion(() => Assert.Equal("Choisissez un client ou un prospect, pas les deux.", Dialogues.Courante?.Message));
    }

    [Fact]
    public void Liste_limitee_annonce_les_lignes_non_chargees()
    {
        proformas.Rechercher = _ => new([new ProformaResume(1, null, "", "", "", "", 0, "", false)], true);
        var ecran = Rechercher(Render<ListeProformas>());

        Assert.Contains("1 proforma (seules les 10 000 plus récentes", Texte(ecran.Find(".compteur")));
    }

    [Fact]
    public void Effacer_vide_les_criteres_et_la_liste()
    {
        proformas.Rechercher = _ => new([new ProformaResume(1, null, "", "", "", "", 0, "", false)], false);
        var ecran = Render<ListeProformas>();
        Changer(ecran.Find("input[type=number]"), "115");
        Rechercher(ecran);

        Clic(Bouton(ecran, "Effacer"));

        Assert.Equal("", ecran.Find("input[type=number]").GetAttribute("value") ?? "");
        Assert.Empty(ecran.FindAll("table"));
    }

    // ---------- Fiche ----------

    [Fact]
    public void Fiche_inconnue_le_dit()
    {
        var ecran = Fiche(999);

        Assert.Contains("La proforma 999 n'existe pas ou ne vous est pas accessible.", ecran.Markup);
        Assert.False(ABouton(ecran, "Modifier"));
    }

    [Fact]
    public void Fiche_illisible_le_dit_et_notifie_l_erreur()
    {
        proformas.Lire = _ => throw new InvalidOperationException("SQL0204");
        var ecran = Fiche(115);

        Assert.Contains("La proforma 115 n'a pas pu être lue.", ecran.Markup);
        Assert.Contains(Notifications.Liste, n => n.Genre == "erreur" && n.Message.Contains("SQL0204"));
    }

    // Type de port de la liste 31 affiché avec son libellé (l'impression le traduisait déjà)
    [Fact]
    public void Fiche_type_de_port_avec_son_libelle()
    {
        proformas.Lire = n => ProformasSimulees.Fiche(n) with { TypePort = "F" };
        var ecran = Fiche(115);

        Assert.Contains("F · Franco", ecran.Markup);
    }

    // ÉCART en attente (points-en-attente §1.8) : pas de contrôle des droits PRT000P1 sur les proformas, comme le WinDev
    [Fact]
    public void Fiche_modifiable_propose_toutes_les_actions()
    {
        proformas.Lire = n => ProformasSimulees.Fiche(n);
        var ecran = Fiche(115);

        foreach (var action in new[] { "Modifier", "Copier", "Passer en commande", "Supprimer" }) Assert.True(ABouton(ecran, action), action);
        Assert.Equal("api/ventes/proformas/115/pdf", ecran.Find("a.bouton-ancre").GetAttribute("href"));
        Assert.Contains("144,00", Texte(ecran.Find("tr.ligne-total")));
    }

    [Fact]
    public void Fiche_passee_en_commande_ne_se_modifie_plus()
    {
        proformas.Lire = n => ProformasSimulees.Fiche(n, passeeEnCommande: true);
        var ecran = Fiche(115);

        Assert.False(ABouton(ecran, "Modifier"));
        Assert.False(ABouton(ecran, "Passer en commande"));
        Assert.False(ABouton(ecran, "Supprimer"));
        Assert.True(ABouton(ecran, "Copier"));
    }

    [Fact]
    public void Modifier_copier_et_passer_en_commande_menent_aux_bons_ecrans()
    {
        proformas.Lire = n => ProformasSimulees.Fiche(n);
        var ecran = Fiche(115);

        Clic(Bouton(ecran, "Modifier"));
        Assert.Equal("ventes/proformas/saisie?numero=115", Adresse);
        Clic(Bouton(ecran, "Copier"));
        Assert.Equal("ventes/proformas/saisie?copie=115", Adresse);
        Clic(Bouton(ecran, "Passer en commande"));
        Assert.Equal("ventes/proformas/115/commande", Adresse);
    }

    [Fact]
    public async Task Suppression_annulee_ne_supprime_rien()
    {
        proformas.Lire = n => ProformasSimulees.Fiche(n);
        var ecran = Fiche(115);

        Clic(Bouton(ecran, "Supprimer"));
        Assert.Equal("Confirmez-vous la suppression de la proforma 115 ?", Dialogues.Courante?.Message);
        await ecran.InvokeAsync(() => Dialogues.Repondre(false));

        Assert.DoesNotContain("Supprimer 115", proformas.Appels);
        Assert.Equal("", Adresse);
        Assert.False(Bouton(ecran, "Supprimer").HasAttribute("disabled"));
    }

    [Fact]
    public async Task Suppression_confirmee_supprime_et_revient_a_la_liste()
    {
        proformas.Lire = n => ProformasSimulees.Fiche(n);
        var ecran = Fiche(115);

        Clic(Bouton(ecran, "Supprimer"));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Equal("ventes/proformas", Adresse));
        Assert.Contains("Supprimer 115", proformas.Appels);
        Assert.Contains(Notifications.Liste, n => n.Genre == "succes" && n.Message == "Proforma 115 supprimée.");
    }

    [Fact]
    public async Task Suppression_refusee_affiche_la_raison_puis_rend_les_boutons()
    {
        proformas.Lire = n => ProformasSimulees.Fiche(n);
        proformas.Supprimer = _ => throw new RegleMetierException("La proforma 115 est passée en commande.");
        var ecran = Fiche(115);

        Clic(Bouton(ecran, "Supprimer"));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        // Boutons grisés tant que le message est affiché, rendus une fois le message fermé
        ecran.WaitForAssertion(() => Assert.Equal("La proforma 115 est passée en commande.", Dialogues.Courante?.Message));
        Assert.True(Bouton(ecran, "Copier").HasAttribute("disabled"));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));
        ecran.WaitForAssertion(() => Assert.False(Bouton(ecran, "Copier").HasAttribute("disabled")));
        Assert.Equal("", Adresse);
    }

    // ---------- Passage en commande ----------

    [Fact]
    public void Passage_refuse_affiche_la_raison_sans_bouton_de_creation()
    {
        passage.Preparer = n => throw new RegleMetierException($"La proforma {n} est déjà passée en commande.");
        var ecran = Passage(115);

        Assert.Contains("La proforma 115 est déjà passée en commande.", ecran.Markup);
        Assert.False(ABouton(ecran, "Créer la commande"));
    }

    [Fact]
    public void Prospect_non_client_demande_un_client_de_destination()
    {
        passage.Preparer = n => new(n, CleTiers.DuProspect(12), null, false, [], 2);
        var ecran = Passage(115);

        Assert.Contains("Client de destination", ecran.Markup);
        Assert.Contains("2 lignes", ecran.Markup);
    }

    [Fact]
    public void Prospect_devenu_client_prend_son_client()
    {
        passage.Preparer = n => new(n, CleTiers.DuProspect(12), CleTiers.Client(411100, 376), false, [], 1);
        var ecran = Passage(115);

        Assert.DoesNotContain("Client de destination", ecran.Markup);
        Assert.Contains("Le prospect est passé en client", ecran.Markup);
    }

    [Fact]
    public void Enseignes_proposees_seulement_si_la_societe_en_gere()
    {
        Assert.DoesNotContain("Enseigne", Passage(115).Markup);

        passage.Preparer = n => new(n, CleTiers.Client(411100, 376), CleTiers.Client(411100, 376), true, [new CodeLibelle("E1", "Enseigne 1")], 1);
        Assert.Contains("E1 · Enseigne 1", Passage(116).Markup);
    }

    [Fact]
    public void Creation_grise_les_boutons_puis_ouvre_la_commande()
    {
        passage.Retenue = new TaskCompletionSource();
        var ecran = Passage(115);

        Clic(Bouton(ecran, "Créer la commande"));
        ecran.WaitForAssertion(() => Assert.True(Bouton(ecran, "Créer la commande").HasAttribute("disabled")));
        Assert.True(Bouton(ecran, "Proforma 115").HasAttribute("disabled"));
        passage.Retenue.SetResult();

        ecran.WaitForAssertion(() => Assert.Equal("ventes/commandes/68916/9", Adresse));
        Assert.Single(passage.Demandes);
        Assert.Contains(Notifications.Liste, n => n.Message == "Proforma 115 passée en commande : commande 68916/9.");
    }

    [Fact]
    public async Task Avertissements_acceptes_relancent_la_creation_en_les_passant_outre()
    {
        passage.Passer = d => passage.Demandes.Count == 1
            ? throw new SaisieInvalideException([new(nameof(DebutCommande.CompteClient), "Client en qualité 5."), new("1:STK", "Ligne 1 : stock insuffisant.")])
                { Forcable = true }
            : new CleCommande(68916, "9");
        var ecran = Passage(115);

        Clic(Bouton(ecran, "Créer la commande"));
        ecran.WaitForAssertion(() => Assert.Contains("Ligne 1 : stock insuffisant.", Dialogues.Courante?.Message));
        await ecran.InvokeAsync(() => Dialogues.Repondre(true));

        ecran.WaitForAssertion(() => Assert.Equal("ventes/commandes/68916/9", Adresse));
        Assert.Equal(2, passage.Demandes.Count);
        Assert.Equal(["1:STK"], passage.Demandes[1].Avertissements);
        Assert.True(passage.Demandes[1].ForcerQualite);
    }

    [Fact]
    public async Task Avertissements_refuses_ne_creent_rien()
    {
        passage.Passer = _ => throw new SaisieInvalideException([new("1:STK", "Ligne 1 : stock insuffisant.")]) { Forcable = true };
        var ecran = Passage(115);

        Clic(Bouton(ecran, "Créer la commande"));
        ecran.WaitForAssertion(() => Assert.NotNull(Dialogues.Courante));
        await ecran.InvokeAsync(() => Dialogues.Repondre(false));

        ecran.WaitForAssertion(() => Assert.False(Bouton(ecran, "Créer la commande").HasAttribute("disabled")));
        Assert.Single(passage.Demandes);
        Assert.Equal("", Adresse);
    }

    [Fact]
    public void Erreur_bloquante_affichee_sans_relance()
    {
        passage.Passer = _ => throw new SaisieInvalideException([new("1:ART", "Ligne 1 : l'article 402172 est clôturé.")]);
        var ecran = Passage(115);

        Clic(Bouton(ecran, "Créer la commande"));

        ecran.WaitForAssertion(() => Assert.Equal("Ligne 1 : l'article 402172 est clôturé.", Dialogues.Courante?.Message));
        Assert.Single(passage.Demandes);
        Assert.False(Dialogues.Courante?.AvecAnnuler);
    }
}
