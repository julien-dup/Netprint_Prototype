using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

// Lot S3c-2 : contrôles du choix et du questionnaire des rubriques (SPTRUB, SPCIR de DEV100), gâche d'une rubrique.

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis
{
    public class RubriquesDevisTests
    {
        // Recette du 18/11 : « (F4) » retiré du libellé des questions (touche de liste de l'écran 5250)
        [Theory]
        [InlineData("TYPE DE VERNIS (F4) N° 1----------->", "TYPE DE VERNIS N° 1----------->")]
        [InlineData("COULEUR (f4=liste) ---->", "COULEUR ---->")]
        [InlineData("NBRE DE CLICHES ------->", "NBRE DE CLICHES ------->")]
        public void Libelle_sans_touche_F4(string libelle, string attendu) =>
            Assert.Equal(attendu, RubriquesDevis.SansToucheF4(libelle));

        private static QuestionDefinition Question(decimal mini = 0, decimal maxi = 100, bool obligatoire = false, string crd = "") =>
            new() { Libelle = "Nombre", BorneMini = mini, BorneMaxi = maxi, reponseObligatoire = obligatoire, codeRecherche = crd };

        private static Matiere? Aucune(int code) => null;

        [Fact]
        public void Reponse_dans_les_bornes_acceptee() =>
            Assert.Null(RubriquesDevis.ControlerReponse(Question(1, 10), 5, Aucune));

        [Fact]
        public void Reponse_hors_bornes_refusee()
        {
            Assert.Contains("(26)", RubriquesDevis.ControlerReponse(Question(2, 10), 1, Aucune));
            Assert.Contains("(27)", RubriquesDevis.ControlerReponse(Question(2, 10), 11, Aucune));
        }

        [Fact]
        public void Reponse_obligatoire_a_zero_refusee() =>
            Assert.Contains("(25)", RubriquesDevis.ControlerReponse(Question(obligatoire: true), 0, Aucune));

        [Fact]
        public void Valeur_possible_controlee()
        {
            var q = Question();
            q.ValeursPossibles.Add(new ValeurPossible { Libelle = "Un", Valeur = 1 });
            q.ValeursPossibles.Add(new ValeurPossible { Libelle = "Deux", Valeur = 2 });
            Assert.Null(RubriquesDevis.ControlerReponse(q, 2, Aucune));
            Assert.Contains("(73)", RubriquesDevis.ControlerReponse(q, 3, Aucune));
        }

        [Fact]
        public void Code_matiere_controle()
        {
            var m = new Matiere { Id = 12, CodeRecherche = "COL" };
            Matiere? Lire(int c) => c == 12 ? m : null;
            Assert.Null(RubriquesDevis.ControlerReponse(Question(0, 999999, crd: "COL"), 12, Lire));
            Assert.Contains("(783)", RubriquesDevis.ControlerReponse(Question(0, 999999, crd: "COL"), 13, Lire));
            Assert.Contains("(780)", RubriquesDevis.ControlerReponse(Question(0, 999999, crd: "VER"), 12, Lire));
        }

        [Fact]
        public void Format_de_tirage_borne()
        {
            var rub = new Rubrique { LargeurMiniTirage = 200, HauteurMiniTirage = 300, LargeurMaxiTirage = 500, HauteurMaxiTirage = 700 };
            Assert.Null(RubriquesDevis.FormatTirage(rub, 450, 640));
            Assert.Contains("2501", RubriquesDevis.FormatTirage(rub, 450, 800));
            Assert.Contains("2502", RubriquesDevis.FormatTirage(rub, 100, 150));
            Assert.Null(RubriquesDevis.FormatTirage(new Rubrique(), 10, 10));   // pas de borne mini : pas de contrôle
        }

        [Fact]
        public void Controles_inter_rubriques()
        {
            var tableau = new HashSet<int> { 10, 20, 30, 40 };
            var c1 = new ControleInterRubriques { TypeControle = "1" };
            c1.Liste1[0] = 10; c1.Liste1[1] = 20;
            Assert.Contains("(557)", RubriquesDevis.EvaluerControle(c1, [30], tableau));
            Assert.Null(RubriquesDevis.EvaluerControle(c1, [20], tableau));

            var c2 = new ControleInterRubriques { TypeControle = "2" };
            c2.Liste1[0] = 10; c2.Liste2[0] = 30;
            Assert.Contains("(911)", RubriquesDevis.EvaluerControle(c2, [10], tableau));
            Assert.Null(RubriquesDevis.EvaluerControle(c2, [10, 30], tableau));

            var c3 = new ControleInterRubriques { TypeControle = "3" };
            c3.Liste1[0] = 10; c3.Liste2[0] = 40;
            Assert.Contains("(911)", RubriquesDevis.EvaluerControle(c3, [10, 40], tableau));
            Assert.Null(RubriquesDevis.EvaluerControle(c3, [10], tableau));
        }

        [Fact]
        public void Gache_fixe_ajoutee_puis_retiree()
        {
            var devis = new Devis();
            var e = new ElementDevis(devis, 1, "Test") { Poses = 4, ElementsIdentiques = 1, ToursGacheFixe = 100 };
            var lien = new LienRubriqueMachine { GacheFixeEtape = 50, ReponseMultiplieLaGacheFixe = "2", ExpressionGacheFixe = "2" };
            var reponses = new decimal[] { 0, 3, 0, 0, 0 };
            var apres = RubriquesDevis.Gache(e, lien, reponses, 1);   // 3 × 50 / 4 poses = 37,5
            Assert.Equal(137, apres);
            e.ToursGacheFixe = apres;
            Assert.Equal(99, RubriquesDevis.Gache(e, lien, reponses, -1));
        }
    }
}
