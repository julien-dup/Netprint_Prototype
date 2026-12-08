using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Donnees;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Tests.Proformas;

// Saisie des proformas (Fen_SaisieProforma) : règles, puis création, modification (conflit entre deux postes), copie pour un
// prospect, refus d'une proforma passée en commande et suppression, sur NP11F de test (proformas d'essai supprimées à la fin ;
// le compteur AA00082 'FP' avance)
[Collection("Proformas d'essai")]
public class SaisieProformaTests
{
    // Article de Clarins que les tests des articles ne modifient pas (111485 est clôturé un instant par ModificationArticleTests)
    private const string ArticleEssai = "402172";

    private static readonly UniteProforma[] Unites = [new("UN", "L'unité", 1), new("LM", "Le mille", 1000), new("LT", "Le tout", 999_999_999)];

    private static SaisieProforma Saisie(params LigneSaisieProforma[] lignes) => new()
    {
        Tiers = CleTiers.Client(411100, 376), Date = new DateOnly(2026, 11, 8), ModeReglement = "56", CodeLigneVente = "2",
        Adresse = new AdresseProforma { RaisonSociale = "LABORATOIRES CLARINS", Rue1 = "12 avenue", Ville = "PARIS" },
        Lignes = [.. lignes], Unites = Unites,
    };

    private static LigneSaisieProforma Ligne(int quantite = 2500, decimal prix = 12.5m, string unite = "LM") =>
        new() { Article = ArticleEssai, Designation = "Étiquette", Quantite = quantite, PrixUnitaire = prix, Unite = unite };

    private static string Erreur(SaisieProforma s) => Assert.Throws<RegleMetierException>(() => ReglesProforma.Controler(s)).Message;

    [Fact]
    public void Montant_de_ligne_R8()
    {
        Assert.Equal(31.25m, ReglesProforma.Montant(Ligne(), Unites));                    // 2 500 / 1 000 × 12,50
        Assert.Equal(12.5m, ReglesProforma.Montant(Ligne(unite: "LT"), Unites));          // « Le tout » : prix forfaitaire
        var gratuite = Ligne(); gratuite.Gratuite = true;
        Assert.Equal(0m, ReglesProforma.Montant(gratuite, Unites));
        Assert.Equal(43.75m, ReglesProforma.MontantHt(Saisie(Ligne(), Ligne(unite: "LT"))));
    }

    [Fact]
    public void Textes_sans_lignes_blanches_de_fin()
    {
        Assert.Equal(["a", "", "b"], ReglesProforma.Lignes("a\r\n\nb  \n\n  \n"));
        Assert.Empty(ReglesProforma.Lignes("\n \n"));
    }

    [Fact]
    public void Controles_de_l_entete_et_des_lignes()
    {
        ReglesProforma.Controler(Saisie(Ligne()));
        var s = Saisie(Ligne()); s.CodeLigneVente = "";
        Assert.Equal("Le code ligne vente doit être renseigné.", Erreur(s));
        s = Saisie(Ligne()); s.ModeReglement = " ";
        Assert.Equal("Le mode de règlement doit être renseigné.", Erreur(s));
        s = Saisie(Ligne()); s.Adresse.Ville = "";
        Assert.Equal("La ville doit être renseignée.", Erreur(s));
        Assert.Equal("Au moins une ligne doit être saisie.", Erreur(Saisie()));
        Assert.Equal("Ligne 1 : renseignez l'article ou supprimez la ligne.", Erreur(Saisie(new LigneSaisieProforma())));
        Assert.Equal("Ligne 2 : la quantité est obligatoire.", Erreur(Saisie(Ligne(), Ligne(quantite: 0))));
        Assert.Equal("Ligne 1 : le prix est obligatoire.", Erreur(Saisie(Ligne(prix: 0))));
        var gratuite = Ligne(); gratuite.Gratuite = true;
        Assert.Equal("Ligne 1 : le prix unitaire ne peut être différent de 0 si l'article est gratuit.", Erreur(Saisie(gratuite)));
        gratuite.PrixUnitaire = 0;
        ReglesProforma.Controler(Saisie(gratuite));
        Assert.Equal("Ligne 1 : l'unité XX n'existe pas.", Erreur(Saisie(Ligne(unite: "XX"))));
        var texte = Ligne(); texte.Texte = string.Join("\n", Enumerable.Repeat("x", 20));
        Assert.Equal("Ligne 1 : le texte complémentaire ne peut dépasser 19 lignes.", Erreur(Saisie(texte)));
        s = Saisie(Ligne()); s.Pied = new string('x', 41);
        Assert.Equal("Le texte de pied ne peut dépasser 40 caractères par ligne.", Erreur(s));
    }

    private sealed class Utilisateur : IUtilisateurCourant
    {
        public Task<UtilisateurConnecte> LireAsync() =>
            Task.FromResult(new UtilisateurConnecte("NP11", BaseDeTest.Societe, "TEST", BaseDeTest.CompteGeneral));
    }

    private static ProformasService Service()
    {
        var u = new Utilisateur();
        return new(new ProformasDb2(BaseDeTest.Configuration), new LignesCommandeDb2(BaseDeTest.Configuration),
            new TiersService(new TiersDb2(BaseDeTest.Configuration), u, global::NetPrint.Modules.Ventes.Tests.Commandes.DroitsSimules.Base(u)), u);
    }

    private static async Task ExecuterAsync(string sql, params object[] valeurs)
    {
        await using var cnx = BaseDb2.Connexion(BaseDeTest.Configuration);
        await cnx.OpenAsync();
        await using var cmd = cnx.CreateCommand();
        cmd.CommandText = sql.Replace("{b}", BaseDb2.Bibliotheque(BaseDeTest.Configuration));
        foreach (var v in valeurs) cmd.Parameters.AddWithValue("@p", v);
        await cmd.ExecuteNonQueryAsync();
    }

    [FactDb2Ecriture]
    public async Task Creation_modification_conflit_copie_et_suppression()
    {
        var service = Service();
        var creees = new List<int>();
        try
        {
            var s = (await service.PreparerCreationAsync(CleTiers.Client(BaseDeTest.CompteGeneral, BaseDeTest.CompteClient)))!;
            Assert.Equal("56", s.ModeReglement);                      // valeurs par défaut du client (R5)
            Assert.NotEmpty(s.Unites);
            var l = await service.CompleterLigneAsync(s, new LigneSaisieProforma { Article = ArticleEssai, Quantite = 1000 });
            Assert.NotEqual("", l.Designation);
            if (l.PrixUnitaire is null or 0) l.PrixUnitaire = 10m;
            if (l.Unite == "") l.Unite = s.Unites[0].Code;
            l.Texte = "Texte d'essai NetPrint\n\n";
            s.Lignes.Add(l);
            s.ReferenceCommande = "ESSAI NETPRINT";
            s.Pied = "Pied d'essai\nligne 2";
            var numero = await service.EnregistrerAsync(s);
            creees.Add(numero);

            var f = (await service.LireAsync(numero))!;
            Assert.Equal("ESSAI NETPRINT", f.ReferenceCommande);
            Assert.Equal(["Texte d'essai NetPrint"], f.Lignes.Single().Texte);
            Assert.Equal(["Pied d'essai", "ligne 2"], f.Pied);
            Assert.Equal(ReglesProforma.Montant(l, s.Unites), f.Totaux.MontantHt);

            // Deux postes ouvrent la proforma ; le second enregistre après le premier : refusé
            var poste1 = (await service.PreparerModificationAsync(numero))!;
            var poste2 = (await service.PreparerModificationAsync(numero))!;
            Assert.True(poste1.Modification);
            Assert.Equal(["Texte d'essai NetPrint"], ReglesProforma.Lignes(poste1.Lignes[0].Texte));
            poste1.Lignes.Add(new LigneSaisieProforma { Article = ArticleEssai, Designation = "Gratuite", Quantite = 10, Gratuite = true, PrixUnitaire = 0, Unite = poste1.Lignes[0].Unite });
            poste1.Lignes[0].Texte = "";
            await service.EnregistrerAsync(poste1);
            poste2.ReferenceCommande = "AUTRE POSTE";
            Assert.StartsWith("La proforma a été modifiée", (await Assert.ThrowsAsync<RegleMetierException>(() => service.EnregistrerAsync(poste2))).Message);
            f = (await service.LireAsync(numero))!;
            Assert.Equal(2, f.Lignes.Count);
            Assert.Empty(f.Lignes[0].Texte);
            Assert.True(f.Lignes[1].Gratuite);

            // Copie pour un prospect : conditions et adresse du prospect, lignes de la proforma copiée
            var c = (await service.PreparerCopieAsync(numero, CleTiers.DuProspect(2)))!;
            Assert.False(c.Modification);
            Assert.Equal(2, c.Lignes.Count);
            if (c.ModeReglement == "") c.ModeReglement = "56";
            if (c.Adresse.Rue1 == "") c.Adresse.Rue1 = "rue d'essai";
            if (c.Adresse.Ville == "") c.Adresse.Ville = "PARIS";
            var copie = await service.EnregistrerAsync(c);
            creees.Add(copie);
            Assert.True((await service.LireAsync(copie))!.Tiers.EstProspect);

            // Passée en commande : ni modifiable ni supprimable
            await ExecuterAsync("UPDATE {b}.PRO200 SET PRCDE = 'O' WHERE RSOC = ? AND RPROFO = ?", BaseDeTest.Societe, copie);
            Assert.EndsWith("n'est plus modifiable.", (await Assert.ThrowsAsync<RegleMetierException>(() => service.PreparerModificationAsync(copie))).Message);
            Assert.EndsWith("ne peut pas être supprimée.", (await Assert.ThrowsAsync<RegleMetierException>(() => service.SupprimerAsync(copie))).Message);
            await ExecuterAsync("UPDATE {b}.PRO200 SET PRCDE = ' ' WHERE RSOC = ? AND RPROFO = ?", BaseDeTest.Societe, copie);

            await service.SupprimerAsync(copie);
            Assert.Null(await service.LireAsync(copie));
            Assert.EndsWith("n'existe plus.", (await Assert.ThrowsAsync<RegleMetierException>(() => service.SupprimerAsync(copie))).Message);
        }
        finally
        {
            foreach (var n in creees)
            {
                await ExecuterAsync("UPDATE {b}.PRO200 SET PRCDE = ' ' WHERE RSOC = ? AND RPROFO = ?", BaseDeTest.Societe, n);
                try { await service.SupprimerAsync(n); } catch (RegleMetierException) { }
            }
        }
    }
}
