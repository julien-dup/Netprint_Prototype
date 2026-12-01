using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

// Recette du 18/11 après-midi : modification d'une ligne de fabrication par double clic (option 2 de DEV100, DEV105).

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis
{
    public class ModificationLigneDevisTests
    {
        private static readonly RegleCalcul Forfait = new() { Id = "FX", Nom = "Forfait", TypeLigne = " ", typeBase = TypeBase.Aucune };
        private static readonly RegleCalcul AuMille = new() { Id = "S1", Nom = "Au mille", TypeLigne = "S", typeBase = TypeBase.Exemplaires, UtilisationQuantite = true };

        private static ElementDevis Element()
        {
            var d = new Devis { Quantite = 5000 };
            var e = new ElementDevis(d) { Id = 1 };
            d.Elements.Add(e);
            return e;
        }

        private static LigneFabricationSousTraitance NonCodee(ElementDevis e) => new(e)
        {
            regle = AuMille, Quantite = 1, PrixFixe = 50, PrixProp = 100, QuantiteProp = 1000,
            operationSousTraitance = new OperationSousTraitance
            {
                fournisseur = new Fournisseur { Id = 12, MotDirecteur = "VERNIS" }, Operation = 999, Nom = "Pelliculage",
            },
        };

        [Fact]
        public void Ligne_impression_modifiable()
        {
            // Recette du 30/11 (Dennis, décision de Julien du 01/12) : les lignes d'impression se modifient aussi
            var e = Element();
            var l = new LigneFabricationOperation(e) { regle = Forfait };
            e.LignesImpression.Add(l);
            Assert.True(ModificationLigneDevis.Modifiable(l));
            Assert.True(ModificationLigneDevis.Modifiable(NonCodee(e)));
        }

        [Fact]
        public void Sous_traitance_non_codee_presentee_et_modifiee()
        {
            var l = NonCodee(Element());
            var a = ModificationLigneDevis.AModifier(l);
            Assert.Equal("S", a.Type);
            Assert.True(a.LibelleSaisi);
            Assert.Equal(PrixLigne.SaisiSousTraitance, a.Prix);
            var m = new ModificationLigne { Quantite = 2, Libelle = "Pelliculage brillant", Valeur1 = 150, Quantite1 = 1000, Valeur2 = 100, Quantite2 = 1000 };
            var (erreur, fixe, prop, qte) = ModificationLigneDevis.Controler(l, m);
            Assert.Null(erreur);
            Assert.True(ModificationLigneDevis.AppliquerPrix(l, m, fixe, prop, qte));
            Assert.Equal((50m, 100m, 1000m), (l.PrixFixe, l.PrixProp, l.QuantiteProp));
            Assert.Equal("Pelliculage brillant", l.operationSousTraitance.Nom);
        }

        [Fact]
        public void Controles_de_la_modification()
        {
            var l = NonCodee(Element());
            Assert.Contains("(793)", ModificationLigneDevis.Controler(l, new ModificationLigne { Libelle = "X", PrixFixe = 1 }).Erreur);
            Assert.Contains("(45)", ModificationLigneDevis.Controler(l, new ModificationLigne { Quantite = 1, PrixFixe = 1 }).Erreur);
            Assert.Contains("(1291)", ModificationLigneDevis.Controler(l, new ModificationLigne { Quantite = 1, Libelle = "X" }).Erreur);
            var m = new LigneFabricationMatiere(Element()) { regle = Forfait, PrixAchat = 3, Coefficient = 1, Libelle = "Ruban" };
            Assert.Contains("(1259)", ModificationLigneDevis.Controler(m, new ModificationLigne { Libelle = "Ruban" }).Erreur);
        }

        [Fact]
        public void Boite_donnee_par_une_reponse_non_controlee()
        {
            var l = NonCodee(Element());
            l.ReponseQuantite = 1;
            Assert.Null(ModificationLigneDevis.Controler(l, new ModificationLigne { Quantite = 0, Libelle = "X", PrixFixe = 5 }).Erreur);
        }

        [Fact]
        public void Matiere_codee_prix_de_la_fiche()
        {
            var m = new LigneFabricationMatiere(Element()) { regle = Forfait, matiere = new Matiere { Id = 120, Nom = "COLLE" }, PrixAchat = 4.5m, Coefficient = 1.2m };
            var a = ModificationLigneDevis.AModifier(m);
            Assert.Equal(PrixLigne.FicheMatiere, a.Prix);
            Assert.False(a.LibelleSaisi);
            var mod = new ModificationLigne { Commentaire = "x" };
            var (erreur, fixe, prop, qte) = ModificationLigneDevis.Controler(m, mod);
            Assert.Null(erreur);
            Assert.False(ModificationLigneDevis.AppliquerPrix(m, mod, fixe, prop, qte));
            Assert.Equal(4.5m, m.PrixAchat);
        }
    }
}
