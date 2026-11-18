using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

// Lot sous-traitance : ligne S ajoutée ou supprimée à la main (DEV105 : SPINI, CTRDDS, contrôles de DEV10503, SPCAPX).

namespace NetPrint.Modules.Ventes.Tests.MoteurDevis
{
    public class SousTraitanceDevisTests
    {
        private static readonly Fournisseur Frn = new() { Id = 7, MotDirecteur = "DORURE", RaisonSociale = "Dorure Lyon" };

        private static ReferentielDevis Referentiel()
        {
            var r = new ReferentielDevis(8);
            r.FournisseursSousTraitance = [Frn, new Fournisseur { Id = 12, MotDirecteur = "VERNIS", RaisonSociale = "Vernis SA" }];
            r.OperationsSousTraitance =
            [
                new OperationSousTraitance { fournisseur = Frn, Operation = 15, Nom = "DORURE A CHAUD", PrixFixe = 120, PrixProp = 8, QuantiteProp = 1000 },
                new OperationSousTraitance { fournisseur = Frn, Operation = 16, Nom = "GAUFRAGE" },
            ];
            r.ReglesCalcul =
            [
                new RegleCalcul { Id = "S1", Nom = "Au mille", TypeLigne = "S", typeBase = TypeBase.Exemplaires, UtilisationQuantite = true },
                new RegleCalcul { Id = "FX", Nom = "Forfait", TypeLigne = " ", typeBase = TypeBase.Aucune },
                new RegleCalcul { Id = "O1", Nom = "Opération", TypeLigne = "O", typeBase = TypeBase.Aucune },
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

        private static string? Erreur(SaisieSousTraitance s) => SousTraitanceDevis.Creer(Element(), Referentiel(), s).Erreur;

        [Fact]
        public void Regles_S_ou_tous_types() =>
            Assert.Equal(new[] { "FX", "S1" }, SousTraitanceDevis.Regles(Referentiel()).Select(x => x.Id).ToArray());

        [Theory]
        // Valeur 1 et valeur 2 : prix fixe = V1 − Q1 / Q2 × V2 (tronqué), proportionnel = V2 pour Q2
        [InlineData("150", "1000", "100", "1000", "50", "100", "1000")]
        [InlineData("100", "1000", "90", "3000", "70", "90", "3000")]   // 1000 / 3000 = 0,333333 ; × 90 = 29,99997 ; 100 − 29,99997 → 70,00
        // Une seule valeur : proportionnel seul
        [InlineData("150", "1000", "0", "0", "0", "150", "1000")]
        [InlineData("0", "0", "80", "500", "0", "80", "500")]
        // Prix fixe négatif : prix courants gardés (ici 0)
        [InlineData("50", "1000", "100", "1000", "0", "0", "0")]
        public void SPCAPX(string v1, string q1, string v2, string q2, string fixe, string prop, string qte)
        {
            static decimal D(string s) => decimal.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
            var (f, p, q) = SousTraitanceDevis.PrixDeuxQuantites(D(v1), D(q1), D(v2), D(q2), 0, 0, 0);
            Assert.Equal(D(fixe), f);
            Assert.Equal(D(prop), p);
            Assert.Equal(D(qte), q);
        }

        [Fact]
        public void Operation_codee_avec_les_prix_du_lien()
        {
            var e = Element();
            var (l, erreur) = SousTraitanceDevis.Creer(e, Referentiel(), new SaisieSousTraitance
                { Fournisseur = 7, Operation = 15, Regle = "S1", Quantite = 1, PrixFixe = 120, PrixProportionnel = 8, QuantiteProportionnelle = 1000, Commentaire = "  urgent  " });
            Assert.Null(erreur);
            Assert.Equal("007015", l!.GetReference());
            Assert.Equal("S", l.GetTypeLigne());
            Assert.Equal(0, l.Sequence);
            Assert.Equal("urgent", l.Commentaire);
            Assert.Equal((120m, 8m, 1000m), (l.PrixFixe, l.PrixProp, l.QuantiteProp));
        }

        [Fact]
        public void Prix_du_lien_non_modifiables()
        {
            var (l, _) = SousTraitanceDevis.Creer(Element(), Referentiel(), new SaisieSousTraitance
                { Fournisseur = 7, Operation = 15, Regle = "FX", PrixFixe = 1, PrixProportionnel = 2, QuantiteProportionnelle = 3 });
            Assert.Equal((120m, 8m, 1000m), (l!.PrixFixe, l.PrixProp, l.QuantiteProp));
        }

        [Fact]
        public void Reference_et_regle_controlees()
        {
            Assert.Contains("(785)", Erreur(new SaisieSousTraitance { Fournisseur = 7, Operation = 99, Regle = "FX" }));
            Assert.Contains("(785)", Erreur(new SaisieSousTraitance { Fournisseur = 12, Operation = 15, Regle = "FX" }));
            Assert.Contains("(843)", Erreur(new SaisieSousTraitance { Fournisseur = 7, Operation = 15, Regle = "" }));
            Assert.Contains("(843)", Erreur(new SaisieSousTraitance { Fournisseur = 7, Operation = 15, Regle = "ZZ" }));
            Assert.Contains("réservée aux lignes O (843)", Erreur(new SaisieSousTraitance { Fournisseur = 7, Operation = 15, Regle = "O1" }));
        }

        [Fact]
        public void Boites_de_la_regle_controlees()
        {
            Assert.Contains("(793)", Erreur(new SaisieSousTraitance { Fournisseur = 7, Operation = 15, Regle = "S1" }));
            Assert.Contains("(796)", Erreur(new SaisieSousTraitance { Fournisseur = 7, Operation = 15, Regle = "FX", Nombre = 2 }));
        }

        [Fact]
        public void Lien_sans_prix_prix_a_saisir()
        {
            Assert.Contains("(1291)", Erreur(new SaisieSousTraitance { Fournisseur = 7, Operation = 16, Regle = "FX" }));
            Assert.Contains("(1266)", Erreur(new SaisieSousTraitance { Fournisseur = 7, Operation = 16, Regle = "FX", PrixProportionnel = 5 }));
            Assert.Contains("(1266)", Erreur(new SaisieSousTraitance { Fournisseur = 7, Operation = 16, Regle = "FX", Valeur1 = 5 }));
            Assert.Contains("(1259)", Erreur(new SaisieSousTraitance { Fournisseur = 7, Operation = 16, Regle = "FX", Valeur1 = 50, Quantite1 = 1000, Valeur2 = 100, Quantite2 = 1000 }));
            Assert.Null(Erreur(new SaisieSousTraitance { Fournisseur = 7, Operation = 16, Regle = "FX", PrixFixe = 300 }));
        }

        [Fact]
        public void Non_codee_libelle_et_fournisseur()
        {
            Assert.Contains("(45)", Erreur(new SaisieSousTraitance { Fournisseur = 7, Operation = 999, Regle = "FX", PrixFixe = 300 }));
            Assert.Contains("inexistant", Erreur(new SaisieSousTraitance { Fournisseur = 8, Operation = 999, Libelle = "Pelliculage", Regle = "FX", PrixFixe = 300 }));
            var e = Element();
            var (l, erreur) = SousTraitanceDevis.Creer(e, Referentiel(), new SaisieSousTraitance
                { Fournisseur = 12, Operation = 999, Libelle = "Pelliculage mat", Regle = "FX", Valeur1 = 150, Quantite1 = 1000, Valeur2 = 100, Quantite2 = 1000 });
            Assert.Null(erreur);
            Assert.Equal("012999", l!.GetReference());
            Assert.Equal("VERNIS Pelliculage mat", l.GetDesignationReference());
            Assert.Equal((50m, 100m, 1000m), (l.PrixFixe, l.PrixProp, l.QuantiteProp));
            Assert.True(SousTraitanceDevis.EstNonCodee(l.GetReference()));
        }

        [Fact]
        public void Non_codee_calculee_avec_les_prix_saisis()
        {
            var e = Element();
            var (l, _) = SousTraitanceDevis.Creer(e, Referentiel(), new SaisieSousTraitance
                { Fournisseur = 12, Operation = 999, Libelle = "Forfait", Regle = "FX", PrixFixe = 900 });
            var q = CalculDev100.Calntr(e);
            Assert.Equal(900m, CalculDev100.Calculer(l!, e, q, q, 0).Valeur);
        }

        [Fact]
        public void Ajout_dans_la_rubrique_libre_puis_suppression()
        {
            var e = Element();
            var r = Referentiel();
            var l1 = SousTraitanceDevis.Creer(e, r, new SaisieSousTraitance { Fournisseur = 7, Operation = 15, Regle = "FX" }).Ligne!;
            var l2 = SousTraitanceDevis.Creer(e, r, new SaisieSousTraitance { Fournisseur = 7, Operation = 15, Regle = "FX" }).Ligne!;
            SousTraitanceDevis.Ajouter(e, l1);
            SousTraitanceDevis.Ajouter(e, l2);
            var etape = Assert.Single(e.EtapesProcess);
            Assert.Equal(0, etape.Ordre);
            var libre = Assert.Single(etape.RubriquesChoisies);
            Assert.Null(libre.rubrique);
            Assert.Equal(new LigneFabrication[] { l1, l2 }, libre.LignesFabrication.ToArray());
            Assert.Equal(2, SousTraitanceDevis.Lignes(e).Count());

            Assert.True(SousTraitanceDevis.Supprimer(e, l1));
            Assert.True(SousTraitanceDevis.Supprimer(e, l2));
            Assert.False(SousTraitanceDevis.Supprimer(e, l2));
            Assert.Empty(e.EtapesProcess);
        }

        [Fact]
        public void Suppression_d_une_ligne_de_rubrique_garde_la_rubrique()
        {
            var e = Element();
            var etape = new EtapeProcess(e) { Ordre = 10, Etape = "0100" };
            var rubc = new RubriqueChoisie(etape) { rubrique = new Rubrique { Id = 120 } };
            var l = new LigneFabricationSousTraitance(e);
            rubc.LignesFabrication.Add(l);
            etape.RubriquesChoisies.Add(rubc);
            e.EtapesProcess.Add(etape);
            Assert.True(SousTraitanceDevis.Supprimer(e, l));
            Assert.Same(rubc, Assert.Single(Assert.Single(e.EtapesProcess).RubriquesChoisies));
            Assert.Empty(rubc.LignesFabrication);
        }
    }
}
