using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

// Recette du 18/11 : lignes d'opération et de matière ajoutées à la main (DEV105 : CTRDDO, CTRDDM, écran DEV10503).

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis
{
    public class LignesManuellesDevisTests
    {
        private static readonly Section Zund = new() { Id = "ZUN", Nom = "ZUND", NomCourt = "ZUND1", Atelier = "F" };

        private static ReferentielDevis Referentiel()
        {
            var r = new ReferentielDevis(8);
            r.OperationsMachines =
            [
                new OperationMachine { section = Zund, Operation = 10, Nom = "Calage", TempsStandard = 0.25m, TauxHoraireMachine = 30, TauxHoraireMO = 16 },
                new OperationMachine { section = Zund, Operation = 20, Nom = "Roulage découpe", CadenceStandard = 1500, TauxHoraireMachine = 30, TauxHoraireMO = 16 },
                new OperationMachine { section = new Section { Id = "MAS", Nom = "Massicot", NomCourt = "MASSI" }, Operation = 30, Nom = "Coupe" },
            ];
            r.Matieres =
            [
                new Matiere { Id = 120, Nom = "COLLE VINYLIQUE", PrixAchat = 4.5m, Coefficient = 1.2m },
                new Matiere { Id = 121, Nom = "ANCIENNE", PrixAchat = 3, Coefficient = 1, Supprimee = true },
            ];
            r.ReglesCalcul =
            [
                new RegleCalcul { Id = "TF", Nom = "Temps fixe", TypeLigne = "O", typeBase = TypeBase.Aucune, UtilisationTemps = true },
                new RegleCalcul { Id = "CA", Nom = "Cadence", TypeLigne = "O", typeBase = TypeBase.Exemplaires, UtilisationCadence = true },
                new RegleCalcul { Id = "KG", Nom = "Au kg", TypeLigne = "M", typeBase = TypeBase.Exemplaires, UtilisationQuantite = true },
                new RegleCalcul { Id = "FX", Nom = "Forfait", TypeLigne = " ", typeBase = TypeBase.Aucune },
                new RegleCalcul { Id = "S1", Nom = "Sous-traitance", TypeLigne = "S", typeBase = TypeBase.Aucune },
            ];
            return r;
        }

        private static ElementDevis Element()
        {
            var d = new Devis { Quantite = 5000, Categorie = new CategorieProduit { Id = "01", produit = "4" }, formatFini = new FormatFini(0, 0, 0) };
            var e = new ElementDevis(d)
            {
                Id = 1, Poses = 1, ElementsIdentiques = 1, ToursGacheFixe = 900, formatFini = new FormatFini(0, 0, 0), formatOuvert = new FormatBase(0, 0),
                formatTirage = new FormatBase(720, 390), support = new SupportDevis { grammage = 300, Format = new FormatBase(720, 1020) },
            };
            d.Elements.Add(e);
            return e;
        }

        [Fact]
        public void Regles_par_type() =>
            Assert.Equal(new[] { "CA", "FX", "TF" }, LignesManuellesDevis.Regles(Referentiel(), "O").Select(x => x.Id).ToArray());

        [Fact]
        public void Operation_avec_le_temps_et_la_cadence_du_lien()
        {
            var r = Referentiel();
            var (l, erreur) = LignesManuellesDevis.CreerOperation(Element(), r, new SaisieOperation { Section = "zun", Operation = 10, Regle = "TF" });
            Assert.Null(erreur);
            Assert.Equal("ZUN010", l!.GetReference());
            Assert.Equal(0.25m, l.TempsUnitaire);
            Assert.Equal(0, l.Sequence);
            var (l2, _) = LignesManuellesDevis.CreerOperation(Element(), r, new SaisieOperation { Section = "ZUN", Operation = 20, Regle = "CA" });
            Assert.Equal(1500m, l2!.Cadence);
            var (l3, _) = LignesManuellesDevis.CreerOperation(Element(), r, new SaisieOperation { Section = "ZUN", Operation = 20, Regle = "CA", Cadence = 900 });
            Assert.Equal(900m, l3!.Cadence);
        }

        [Fact]
        public void Operation_controlee()
        {
            string? E(SaisieOperation s) => LignesManuellesDevis.CreerOperation(Element(), Referentiel(), s).Erreur;
            Assert.Contains("(1213)", E(new SaisieOperation { Section = "XXX", Operation = 10, Regle = "TF" }));
            Assert.Contains("(1214)", E(new SaisieOperation { Section = "ZUN", Operation = 99, Regle = "TF" }));
            Assert.Contains("(784)", E(new SaisieOperation { Section = "ZUN", Operation = 30, Regle = "TF" }));
            Assert.Contains("réservée aux lignes M (843)", E(new SaisieOperation { Section = "ZUN", Operation = 10, Regle = "KG" }));
            Assert.Contains("(843)", E(new SaisieOperation { Section = "ZUN", Operation = 10, Regle = "" }));
            // Temps standard nul : boîte utilisée à 0
            Assert.Contains("(789)", E(new SaisieOperation { Section = "ZUN", Operation = 20, Regle = "TF" }));
            Assert.Contains("(796)", E(new SaisieOperation { Section = "ZUN", Operation = 10, Regle = "FX", Nombre = 1 }));
        }

        [Fact]
        public void Matiere_codee_avec_le_prix_de_la_fiche()
        {
            var (l, erreur) = LignesManuellesDevis.CreerMatiere(Element(), Referentiel(), new SaisieMatiere { Matiere = 120, Regle = "KG", Quantite = 2, PrixAchat = 99 });
            Assert.Null(erreur);
            Assert.Equal("000120", l!.GetReference());
            Assert.Equal((4.5m, 1.2m), (l.PrixAchat, l.Coefficient));
        }

        [Fact]
        public void Matiere_controlee()
        {
            string? E(SaisieMatiere s) => LignesManuellesDevis.CreerMatiere(Element(), Referentiel(), s).Erreur;
            Assert.Contains("(783)", E(new SaisieMatiere { Matiere = 999, Regle = "FX" }));
            Assert.Contains("(783)", E(new SaisieMatiere { Matiere = 121, Regle = "FX" }));     // supprimée
            Assert.Contains("(45)", E(new SaisieMatiere { Matiere = 999999, Regle = "FX", PrixAchat = 10 }));
            Assert.Contains("(1259)", E(new SaisieMatiere { Matiere = 999999, Libelle = "Ruban", Regle = "FX" }));
            Assert.Contains("(843)", E(new SaisieMatiere { Matiere = 120, Regle = "TF" }));
            Assert.Contains("(793)", E(new SaisieMatiere { Matiere = 120, Regle = "KG" }));
        }

        [Fact]
        public void Matiere_non_codee()
        {
            var e = Element();
            var (l, erreur) = LignesManuellesDevis.CreerMatiere(e, Referentiel(), new SaisieMatiere { Matiere = 999999, Libelle = "Ruban satin", Regle = "FX", PrixAchat = 12.5m });
            Assert.Null(erreur);
            Assert.Equal("999999", l!.GetReference());
            Assert.Equal("Ruban satin", l.GetDesignationReference());
            Assert.Equal((12.5m, 1m), (l.PrixAchat, l.Coefficient));
            var q = CalculDev100.Calntr(e);
            Assert.Equal(12.50m, CalculDev100.Calculer(l, e, q, q, 0).Valeur);
        }

        [Fact]
        public void Valeurs_proposees_du_lien()
        {
            var r = Referentiel();
            var p = LignesManuellesDevis.ValeursProposees(Element(), r.GetRegle("TF")!, r.OperationsMachines[0], 0);
            Assert.Equal(new[] { 0m, 0.25m, 0m, 0m, 0m }, p);
        }
    }
}
