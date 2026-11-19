using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Services;

namespace NetPrint.Modules.Ventes.Tests.Commandes;

// Copie d'une commande (DOS505 SPCOP) et duplication d'une ligne (option 3 de NEG520), sans base
public class CopieCommandeTests
{
    private static LigneSaisie LigneEnregistree() => new()
    {
        NumeroLigne = 4, CodeVente = "V", Article = "349473", Indice = "01", Designation = "ÉTUI 50 ML", Statut = StatutsLigne.Normal,
        Quantite = 12000, QuantiteUc = 24, Unite = "MI", PrixBrut = 85.5m, PrixSaisi = true, Remise = 2, PrixCession = 60,
        TauxCommission = 3, CommissionSaisie = true, DateLivraison = new(2026, 3, 2), DateConfirmee = new(2026, 3, 9),
        NumeroAdresse = 190, NumeroAppel = "APP-17", DateAppel = new(2026, 2, 20), Commentaire1 = "Palette filmée",
        Texte = "Vernis sélectif", MaxiLivrable = 13200, MaxiSaisi = true, QuantiteLivree = 12000, QuantiteFacturee = 12000,
        Soldee = true, Devis = new ReferenceDevis(51234, 1, 2), ArticleEnregistre = "349473", IndiceEnregistre = "01",
        ArticleComplete = "349473|01", Empreinte = "x", AvertissementsAcceptes = ["stock"],
    };

    [Fact]
    public void Ligne_dupliquee_en_nouvelle_ligne_sans_livraison_ni_solde()
    {
        var l = SaisieLignesService.Dupliquer(LigneEnregistree());
        Assert.Equal(0, l.NumeroLigne);
        Assert.Equal((0, 0, false), (l.QuantiteLivree, l.QuantiteFacturee, l.Soldee));
        Assert.Null(l.DateConfirmee);
        Assert.Equal(("", (DateOnly?)null), (l.NumeroAppel, l.DateAppel));
        Assert.Equal(((int?)null, false), (l.MaxiLivrable, l.MaxiSaisi));
        Assert.Null(l.QuantiteUc);                        // recalculée depuis la quantité
        Assert.Equal(("", "", ""), (l.ArticleEnregistre, l.IndiceEnregistre, l.Empreinte));
        Assert.Empty(l.AvertissementsAcceptes);
    }

    [Fact]
    public void Ligne_dupliquee_garde_article_textes_prix_adresse_et_devis()
    {
        var l = SaisieLignesService.Dupliquer(LigneEnregistree());
        Assert.Equal(("349473", "01", "ÉTUI 50 ML", "Vernis sélectif"), (l.Article, l.Indice, l.Designation, l.Texte));
        Assert.Equal((12000, "MI", 85.5m, true, 2m, 60m), (l.Quantite!.Value, l.Unite, l.PrixBrut!.Value, l.PrixSaisi, l.Remise!.Value, l.PrixCession!.Value));
        Assert.Equal((190, "Palette filmée", new DateOnly(2026, 3, 2)), (l.NumeroAdresse!.Value, l.Commentaire1, l.DateLivraison!.Value));
        Assert.Equal(new ReferenceDevis(51234, 1, 2), l.Devis);
        // Article déjà complété : les zones de la ligne ne sont pas remplacées par celles de l'article
        Assert.Equal("349473|01", l.ArticleComplete);
    }

    [Fact]
    public void Ligne_a_la_demande_dupliquee_avec_la_quantite_de_son_contrat()
    {
        var source = LigneEnregistree();
        (source.Statut, source.Quantite, source.QuantiteOrigine, source.Soldee) = (StatutsLigne.ALaDemande, 3000, 20000, false);
        var l = SaisieLignesService.Dupliquer(source);
        Assert.Equal((StatutsLigne.ALaDemande, 20000, 0), (l.Statut, l.Quantite!.Value, l.QuantiteOrigine));
    }

    [Fact]
    public void Ligne_copiee_a_la_date_demandee_avec_ses_avertissements_acceptes()
    {
        var l = CopieCommandeService.CopieLigne(LigneEnregistree(), new DateOnly(2026, 12, 1), ["stock", "date-passee"]);
        Assert.Equal(new DateOnly(2026, 12, 1), l.DateLivraison);
        Assert.Equal(["date-passee", "stock"], l.AvertissementsAcceptes.Order());
    }

    [Fact]
    public void En_tete_copie_reprend_les_zones_de_SPCOP_et_garde_celles_du_client()
    {
        var propose = new EnteteSaisie
        {
            CompteGeneral = 411100, CompteClient = 20, Representant = 12, TauxCommission = 4, ModeReglement = "VI", Echeance = 30,
            Monnaie = "EUR", CodeVente = "V", Port = "F", AdresseArc = 3, DateDossier = new(2026, 11, 19),
        };
        var source = new EnteteSaisie
        {
            CompteGeneral = 411100, CompteClient = 20, Designation1 = "CAMPAGNE NOËL", Designation2 = "LOT 2", DateLivraison = new(2025, 12, 1),
            Monnaie = "USD", Interlocuteur = "M. DURAND", ReferenceCommandeClient = "PO-4471", DateCommandeClient = new(2025, 11, 2),
            CodeVente = "W", TypeFacturation = "2", Representant = 99, ModeReglement = "CH", Port = "D", AdresseArc = 7,
            TexteComplementaire = "Livrer quai 3", TexteSurBl = true, DateDossier = new(2025, 11, 3),
        };
        CopieCommandeService.Reprendre(propose, source);
        Assert.Equal(("CAMPAGNE NOËL", "LOT 2", new DateOnly(2025, 12, 1)), (propose.Designation1, propose.Designation2, propose.DateLivraison!.Value));
        Assert.Equal(("USD", "M. DURAND", "PO-4471", "W", "2"), (propose.Monnaie, propose.Interlocuteur, propose.ReferenceCommandeClient, propose.CodeVente, propose.TypeFacturation));
        Assert.Equal(("Livrer quai 3", true), (propose.TexteComplementaire, propose.TexteSurBl));
        // Valeurs du client (création) conservées
        Assert.Equal((12, "VI", "F", 3, new DateOnly(2026, 11, 19)), (propose.Representant!.Value, propose.ModeReglement, propose.Port, propose.AdresseArc!.Value, propose.DateDossier));
    }
}
