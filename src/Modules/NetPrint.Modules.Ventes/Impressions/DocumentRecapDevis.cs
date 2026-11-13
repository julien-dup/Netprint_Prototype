using NetPrint.Modules.Ventes.Services;
using NetPrint.Socle.Documents;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static NetPrint.Socle.Documents.DocumentsPdf;

namespace NetPrint.Modules.Ventes.Impressions;

// =====================================================================
// Récapitulatif du devis (reprise modernisée de DEV100P3, formats DEV10Bxx) : document interne de chiffrage.
// Mêmes rubriques, colonnes et totaux que l'édition de l'IBM i ; sauts de page et « à suivre » gérés par QuestPDF.
// Lot R1 : en-tête, outils, textes libres, papiers, matières. Lot R2 : ateliers, sous-traitance, livraison. Lot R3 : totaux (pied), contre-valeur, récapitulatif total.
// Lot R4 : dossiers précédents, frais annexes, dorure.
// =====================================================================
internal sealed class DocumentRecapDevis(ModeleRecapDevis m) : IDocument
{
    private const float Petit = 6.5f;

    public void Compose(IDocumentContainer conteneur) => conteneur.Page(page =>
    {
        page.PageStandard(apercu: false);
        page.MarginHorizontal(10, Unit.Millimetre);
        page.DefaultTextStyle(t => t.FontSize(8).FontFamily(Polices.Texte).FontColor(Couleurs.Texte));
        page.Header().Element(Entete);
        page.Content().PaddingTop(6).Element(Contenu);
        page.Footer().Element(Pied);
    });

    // Bandeau répété sur chaque page (remplace « Suite devis … »)
    private void Entete(IContainer c) => c.BorderBottom(1).BorderColor(Couleurs.Accent).PaddingBottom(3).Row(r =>
    {
        r.RelativeItem().Text(m.Titre).Bold().FontSize(12).FontColor(Couleurs.Accent);
        r.RelativeItem().AlignCenter().Text(m.Tiers).Bold().FontSize(11);
        r.ConstantItem(90).AlignRight().Text(m.CodeTiers).Italic().FontColor(Couleurs.Discret);
    });

    private void Contenu(IContainer c) => c.Column(col =>
    {
        col.Spacing(6);
        col.Item().ShowOnce().Element(Identite);
        if (m.Outils.Count > 0) col.Item().Element(Outils);
        foreach (var bloc in m.Textes) col.Item().Element(x => Texte(x, bloc));
        col.Item().Element(Papiers);
        if (m.Matieres.Count > 0) col.Item().Element(Matieres);
        if (m.Ateliers.Count > 0) col.Item().Element(Ateliers);
        if (m.SousTraitances.Count > 0) col.Item().Element(SousTraitances);
        if (m.Livraison is not null) col.Item().Element(Livraison);
        if (m.Pied is { } pied)
        {
            col.Item().ShowEntire().Element(x => Totaux(x, pied));
            if (pied.ContreValeur is { } cv) col.Item().ShowEntire().Element(x => ContreValeur(x, cv));
            if (pied.RecapTotal.Count > 0) col.Item().ShowEntire().Element(x => RecapTotal(x, pied.RecapTotal));
        }
        if (m.DossiersPrecedents.Count > 0) col.Item().Element(DossiersPrecedents);
        if (m.FraisAnnexes.Count > 0) col.Item().Element(FraisAnnexes);
        if (m.Dorure is { Count: > 0 } dorure) col.Item().Element(x => Dorure(x, dorure));
    });

    // ---------- En-tête du devis ----------
    private void Identite(IContainer c) => c.Column(col =>
    {
        col.Item().Background(Couleurs.Fond).Padding(5).Row(r =>
        {
            r.ConstantItem(60).Text(Quantite(m.Quantite)).Bold().FontSize(10);
            r.RelativeItem().Column(d =>
            {
                d.Item().Text(m.Designation1).Bold().FontSize(10);
                if (m.Designation2 != "") d.Item().Text(m.Designation2).Bold().FontSize(10);
            });
            r.ConstantItem(220).AlignRight().Column(d =>
            {
                d.Item().AlignRight().Text(t => { t.Span("Format fini  ").FontColor(Couleurs.Discret); t.Span(m.FormatFini).Bold(); });
                if (m.FormatOuvert != "")
                    d.Item().AlignRight().Text(t => { t.Span("Format ouvert  ").FontColor(Couleurs.Discret); t.Span(m.FormatOuvert); });
            });
        });
        col.Item().PaddingVertical(2).Text(t =>
        {
            t.DefaultTextStyle(s => s.FontSize(7).FontColor(Couleurs.Discret));
            t.Span($"Profil {m.Profil}    édité le {m.EditeLe:dd/MM/yy} à {m.EditeLe:HH:mm:ss}    Fabricant {m.Fabricant}    {m.Societe}");
            if (m.Norme != "") t.Span($"    Norme {m.Norme}");
        });
        col.Item().Row(r =>
        {
            r.RelativeItem().Element(x => Paires(x, m.Caracteristiques));
            r.ConstantItem(12);
            r.RelativeItem().Column(d =>
            {
                foreach (var l in m.Coordonnees) d.Item().Text(l);
                if (m.Conditions.Count > 0) d.Item().PaddingTop(4).Element(x => Paires(x, m.Conditions));
            });
        });
        if (m.TexteTechnique.Count > 0)
            col.Item().PaddingTop(3).BorderLeft(2).BorderColor(Couleurs.Trait).PaddingLeft(6).Column(d =>
            {
                foreach (var l in m.TexteTechnique) d.Item().Text(l);
            });
    });

    private static void Paires(IContainer c, IReadOnlyList<(string Libelle, string Valeur)> paires) => c.Table(t =>
    {
        t.ColumnsDefinition(d => { d.ConstantColumn(90); d.RelativeColumn(); });
        foreach (var (libelle, valeur) in paires)
        {
            t.Cell().Text(libelle).FontColor(Couleurs.Discret);
            t.Cell().Text(valeur);
        }
    });

    private static void Section(IContainer c, string titre) =>
        c.PaddingTop(4).BorderBottom(1).BorderColor(Couleurs.Accent).Text(titre).Bold().Italic().FontSize(10).FontColor(Couleurs.Accent);

    // ---------- Outils ----------
    private void Outils(IContainer c) => c.Column(col =>
    {
        col.Item().Element(x => Section(x, "Outils"));
        foreach (var o in m.Outils)
            col.Item().Text(t =>
            {
                t.Span($"Élément {o.Element} :  ").FontColor(Couleurs.Discret);
                t.Span(string.Join("    ", o.Outils));
            });
    });

    // ---------- Texte libre ----------
    private static void Texte(IContainer c, BlocTexte b) => c.Column(col =>
    {
        col.Item().Element(x => Section(x, b.Element == 0 ? "Texte libre" : $"Texte libre {b.Element}"));
        foreach (var (texte, gras) in b.Lignes)
            col.Item().PaddingLeft(12).Text(texte == "" ? " " : texte).Gras(gras);
    });

    // ---------- Papiers ----------
    private static IContainer Titre(IContainer x) =>
        x.Background(Couleurs.Accent).PaddingVertical(2).PaddingHorizontal(2).AlignMiddle();

    private static IContainer Cellule(IContainer x) =>
        x.BorderBottom(0.5f).BorderColor(Couleurs.Trait).PaddingVertical(2).PaddingHorizontal(2);

    private void Papiers(IContainer c) => c.Column(col =>
    {
        col.Item().Element(x => Section(x, "Papiers"));
        col.Item().DefaultTextStyle(s => s.FontSize(Petit)).Table(t =>
        {
            t.ColumnsDefinition(d =>
            {
                d.ConstantColumn(10);   // élément
                d.RelativeColumn();     // sorte
                d.ConstantColumn(18);   // grammage
                d.ConstantColumn(22);   // couleur (3 caractères)
                d.ConstantColumn(9);    // provenance
                d.ConstantColumn(46);   // format papier
                d.ConstantColumn(44);   // format tirage
                d.ConstantColumn(22);   // poses
                d.ConstantColumn(24);   // nb x pages / épaisseur
                d.ConstantColumn(28);   // couleurs
                d.ConstantColumn(28);   // gâche
                d.ConstantColumn(30);   // feuilles tirage
                d.ConstantColumn(30);   // feuilles / mètres
                d.ConstantColumn(32);   // poids
                d.ConstantColumn(50);   // prix unitaire
                d.ConstantColumn(44);   // coût
                d.ConstantColumn(34);   // mille +
            });
            t.Header(h =>
            {
                void T(string texte, bool droite = false)
                {
                    var cell = h.Cell().Element(Titre);
                    (droite ? cell.AlignRight() : cell).Text(texte).FontColor(Colors.White).Bold();
                }
                T(""); T("Sorte"); T("Gr", true); T("Col"); T("P"); T("Papier"); T("Tirage"); T("Poses", true);
                T(m.AvecEpaisseur ? "Ép." : "Nb x Pg"); T(m.PlaquesDifferentes ? "R° V° Diff" : "R° V° Ba");
                T("Gâche F / V"); T("Feuilles tirage", true); T("Feuilles mètres", true); T("Poids", true);
                T("Prix unitaire", true); T("Coût", true); T("Mille +", true);
            });
            foreach (var p in m.Papiers)
            {
                t.Cell().Element(Cellule).Text(p.Element.ToString());
                t.Cell().Element(Cellule).Text($"{p.Sorte} {p.SousSorte}".Trim());
                t.Cell().Element(Cellule).AlignRight().Text(Entier(p.Grammage));
                t.Cell().Element(Cellule).Text(p.Couleur);
                t.Cell().Element(Cellule).Text(p.Provenance);
                t.Cell().Element(Cellule).Text(p.FormatPapier);
                t.Cell().Element(Cellule).Text(p.FormatTirage);
                t.Cell().Element(Cellule).AlignRight().Text(Entier(p.Poses));
                t.Cell().Element(Cellule).Text(m.AvecEpaisseur ? p.NombreOuEpaisseur : $"{p.NombreOuEpaisseur} x {p.Pages}");
                t.Cell().Element(Cellule).Text(m.PlaquesDifferentes
                    ? $"{Entier(p.Recto)} {Entier(p.Verso)} {p.Differents}".Trim()
                    : $"{Entier(p.Recto)} {Entier(p.Verso)} {Entier(p.Bascule)}".Trim());
                t.Cell().Element(Cellule).Text($"{Entier(p.GacheFixe)} / {Entier(p.GacheVariable)}");
                t.Cell().Element(Cellule).AlignRight().Text(Entier(p.FeuillesTirage));
                t.Cell().Element(Cellule).AlignRight().Text(Entier(p.FeuillesOuMetres)).Bold();
                t.Cell().Element(Cellule).AlignRight().Text(p.Poids == 0 ? "" : p.Poids.ToString("#,##0.0", Fr));
                t.Cell().Element(Cellule).AlignRight().Text(p.PrixAchat == 0 ? "" : $"{Montant(p.PrixAchat)} {p.UniteAchat}");
                t.Cell().Element(Cellule).AlignRight().Text(Valeur(p.Cout));
                t.Cell().Element(Cellule).AlignRight().Text(Valeur(p.CoutMillePlus));
            }
        });
        foreach (var l in m.Legende)
            col.Item().DefaultTextStyle(s => s.FontSize(Petit)).Row(r =>
            {
                r.ConstantItem(60).Text(l.Sorte).Bold();
                r.RelativeItem().Text(l.Libelle);
            });
        col.Item().PaddingTop(2).Row(r =>
        {
            r.RelativeItem().Text(t =>
            {
                t.Span("Poids unitaire  ").FontColor(Couleurs.Discret);
                t.Span($"{m.PoidsUnitaire.ToString("#,##0.000", Fr)} g").Bold();
                t.Span("      Poids papier  ").FontColor(Couleurs.Discret);
                t.Span($"{m.PoidsPapier.ToString("#,##0.0", Fr)} kg").Bold();
            });
            r.ConstantItem(70).AlignRight().Text("Total papier").Bold();
            r.ConstantItem(60).AlignRight().Text(Montant(m.TotalPapier)).Bold();
            r.ConstantItem(50).AlignRight().Text(Valeur(m.TotalPapierMillePlus)).Bold();
        });
    });

    // ---------- Matières ----------
    private void Matieres(IContainer c) => c.Column(col =>
    {
        col.Item().Element(x => Section(x, "Matières"));
        col.Item().Table(t =>
        {
            t.ColumnsDefinition(d =>
            {
                d.RelativeColumn();
                d.ConstantColumn(70);
                d.ConstantColumn(60);
                d.ConstantColumn(60);
                d.ConstantColumn(50);
            });
            t.Header(h =>
            {
                h.Cell().Element(Titre).Text("Désignation").FontColor(Colors.White).Bold();
                h.Cell().Element(Titre).AlignRight().Text("Quantité").FontColor(Colors.White).Bold();
                h.Cell().Element(Titre).AlignRight().Text("Prix unit.").FontColor(Colors.White).Bold();
                h.Cell().Element(Titre).AlignRight().Text("Coût").FontColor(Colors.White).Bold();
                h.Cell().Element(Titre).AlignRight().Text("Mille +").FontColor(Colors.White).Bold();
            });
            foreach (var l in m.Matieres)
            {
                t.Cell().Element(Cellule).Text(l.Designation);
                t.Cell().Element(Cellule).AlignRight().Text(Montant(l.Quantite));
                t.Cell().Element(Cellule).AlignRight().Text(Montant(l.PrixUnitaire));
                t.Cell().Element(Cellule).AlignRight().Text(Montant(l.Cout));
                t.Cell().Element(Cellule).AlignRight().Text(Valeur(l.CoutMillePlus));
            }
        });
        col.Item().Row(r =>
        {
            r.RelativeItem().AlignRight().Text("Total matière").Bold();
            r.ConstantItem(60).AlignRight().Text(Montant(m.TotalMatieres)).Bold();
            r.ConstantItem(50).AlignRight().Text(Valeur(m.TotalMatieresMillePlus)).Bold();
        });
    });

    // ---------- Ateliers ----------
    private void Ateliers(IContainer c) => c.Column(col =>
    {
        col.Item().Element(x => Section(x, "Ateliers"));
        foreach (var a in m.Ateliers)
            col.Item().PaddingBottom(4).Column(bloc =>
            {
                bloc.Item().DefaultTextStyle(s => s.FontSize(7)).Table(t =>
                {
                    t.ColumnsDefinition(d =>
                    {
                        d.ConstantColumn(40);   // section
                        d.RelativeColumn();     // opération
                        d.ConstantColumn(50);   // complément
                        d.ConstantColumn(52);   // base
                        d.ConstantColumn(30);   // temps
                        d.ConstantColumn(34);   // cadence
                        d.ConstantColumn(34);   // diviseur
                        d.ConstantColumn(36);   // taux horaire
                        d.ConstantColumn(36);   // résultat
                        d.ConstantColumn(48);   // coût
                        d.ConstantColumn(40);   // mille +
                    });
                    t.Header(h =>
                    {
                        void T(string texte, bool droite = false)
                        {
                            var cell = h.Cell().Element(Titre);
                            (droite ? cell.AlignRight() : cell).Text(texte).FontColor(Colors.White).Bold();
                        }
                        T("Section"); T("Opération"); T(""); T("Base", true); T("Temps", true); T("Cadence", true);
                        T("Diviseur", true); T("Tx hor.", true); T("Résultat", true); T("Coût", true); T("Mille +", true);
                    });
                    var premier = true;
                    foreach (var g in a.Groupes)
                    {
                        // Titre : l'élément (par élément) ou l'atelier sur la première section (par section)
                        var titre = m.AteliersParElement ? g.Titre : premier ? $"{a.Code}  {a.Libelle}" : "";
                        premier = false;
                        if (titre != "")
                        {
                            t.Cell().ColumnSpan(4).Background(Couleurs.Fond).Padding(2).Text(x =>
                            {
                                x.Span(titre).Bold();
                                if (m.AteliersParElement) x.Span($"      {a.Code}  {a.Libelle}").Bold().FontColor(Couleurs.Accent);
                            });
                            t.Cell().ColumnSpan(5).Background(Couleurs.Fond);
                            t.Cell().Background(Couleurs.Fond).Padding(2).AlignRight()
                                .Text(m.AteliersParElement && g.Total is { } te ? Montant(te.Cout) : "").Bold();
                            t.Cell().Background(Couleurs.Fond);
                        }
                        foreach (var l in g.Lignes)
                        {
                            t.Cell().Element(Cellule).Text(l.Section);
                            t.Cell().Element(Cellule).Text(l.Operation);
                            t.Cell().Element(Cellule).Text(l.Complement);
                            t.Cell().Element(Cellule).AlignRight().Text(Valeur(l.Base));
                            t.Cell().Element(Cellule).AlignRight().Text(l.Temps);
                            t.Cell().Element(Cellule).AlignRight().Text(Entier(l.Cadence));
                            t.Cell().Element(Cellule).AlignRight().Text(Entier(l.Diviseur));
                            t.Cell().Element(Cellule).AlignRight().Text(Valeur(l.Taux));
                            t.Cell().Element(Cellule).AlignRight().Text(RecapitulatifDevis.Heures(l.Heures));
                            t.Cell().Element(Cellule).AlignRight().Text(Valeur(l.Cout));
                            t.Cell().Element(Cellule).AlignRight().Text(Valeur(l.CoutMillePlus));
                        }
                        // Total de section (présentation par section)
                        if (!m.AteliersParElement && g.Total is { } ts)
                        {
                            t.Cell().ColumnSpan(3).Padding(2).Text(ts.Libelle).Bold();
                            t.Cell().ColumnSpan(2).Padding(2).AlignRight().Text(ts.Fixes == 0 ? ""
                                : $"Fixe ({RecapitulatifDevis.Heures(ts.HeuresFixes)}) {Montant(ts.Fixes)}");
                            t.Cell().ColumnSpan(3).Padding(2).AlignRight().Text(ts.Variables == 0 ? ""
                                : $"Variable ({RecapitulatifDevis.Heures(ts.HeuresVariables)}) {Montant(ts.Variables)}");
                            t.Cell().Padding(2).AlignRight().Text(RecapitulatifDevis.Heures(ts.Heures)).Bold();
                            t.Cell().Padding(2).AlignRight().Text(Montant(ts.Cout)).Bold();
                            t.Cell().Padding(2).AlignRight().Text(Valeur(ts.CoutMillePlus)).Bold();
                        }
                    }
                });
                bloc.Item().Row(r =>
                {
                    r.RelativeItem().AlignRight().Text($"Total at.  {a.Libelle}").Bold();
                    r.ConstantItem(50).AlignRight().Text(RecapitulatifDevis.Heures(a.Heures)).Bold();
                    r.ConstantItem(60).AlignRight().Text(Montant(a.Cout)).Bold();
                    r.ConstantItem(50).AlignRight().Text(Valeur(a.CoutMillePlus)).Bold();
                });
            });
    });

    // ---------- Sous-traitance ----------
    private void SousTraitances(IContainer c) => c.Column(col =>
    {
        col.Item().Element(x => Section(x, "Sous-traitances"));
        col.Item().Table(t =>
        {
            t.ColumnsDefinition(d =>
            {
                d.RelativeColumn();
                d.ConstantColumn(60);
                d.ConstantColumn(60);
                d.ConstantColumn(110);
                d.ConstantColumn(60);
                d.ConstantColumn(50);
            });
            t.Header(h =>
            {
                h.Cell().Element(Titre).Text("Désignation").FontColor(Colors.White).Bold();
                h.Cell().Element(Titre).AlignRight().Text("Quantité").FontColor(Colors.White).Bold();
                h.Cell().Element(Titre).AlignRight().Text("Prix fixe").FontColor(Colors.White).Bold();
                h.Cell().Element(Titre).AlignRight().Text("Prix proportionnel").FontColor(Colors.White).Bold();
                h.Cell().Element(Titre).AlignRight().Text("Coût").FontColor(Colors.White).Bold();
                h.Cell().Element(Titre).AlignRight().Text("Mille +").FontColor(Colors.White).Bold();
            });
            foreach (var l in m.SousTraitances)
            {
                t.Cell().Element(Cellule).Text(l.Designation);
                t.Cell().Element(Cellule).AlignRight().Text(Montant(l.Quantite));
                t.Cell().Element(Cellule).AlignRight().Text(Valeur(l.PrixFixe));
                t.Cell().Element(Cellule).AlignRight().Text(l.PrixProportionnel == 0 ? ""
                    : $"{Montant(l.PrixProportionnel)} les {Entier(l.QuantiteProportionnelle)}");
                t.Cell().Element(Cellule).AlignRight().Text(Montant(l.Cout));
                t.Cell().Element(Cellule).AlignRight().Text(Valeur(l.CoutMillePlus));
            }
        });
        col.Item().Row(r =>
        {
            r.RelativeItem().AlignRight().Text("Total sous-traitance").Bold();
            r.ConstantItem(60).AlignRight().Text(Montant(m.SousTraitances.Sum(l => l.Cout))).Bold();
            r.ConstantItem(50).AlignRight().Text(Valeur(m.SousTraitances.Sum(l => l.CoutMillePlus))).Bold();
        });
    });

    // ---------- Livraison ----------
    private void Livraison(IContainer c) => c.Column(col =>
    {
        col.Item().Element(x => Section(x, "Livraison"));
        col.Item().Row(r =>
        {
            r.RelativeItem().Text(m.Livraison!.Texte);
            r.ConstantItem(60).AlignRight().Text(Valeur(m.Livraison.Transport)).Bold();
            r.ConstantItem(50).AlignRight().Text(Valeur(m.Livraison.TransportMillePlus)).Bold();
        });
    });

    // ---------- Totaux (pied du devis) : valeur ajoutée à gauche, montants unitaire / total / unité suivante à droite ----------
    private static void Totaux(IContainer c, PiedRecap p) => c.Column(col =>
    {
        col.Item().Element(x => Section(x, "Totaux"));
        col.Item().Border(0.6f).BorderColor(Couleurs.Trait).Table(t =>
        {
            t.ColumnsDefinition(d =>
            {
                d.ConstantColumn(60);   // montant VA
                d.ConstantColumn(36);   // % VA
                d.RelativeColumn();     // libellé
                d.ConstantColumn(70);   // coefficient
                d.ConstantColumn(60);   // unitaire
                d.ConstantColumn(66);   // total
                d.ConstantColumn(60);   // unité suivante
            });
            IContainer C(IContainer x) => x.PaddingVertical(1.5f).PaddingHorizontal(3);
            void Ligne(LignePiedRecap l, string va = "", string pct = "")
            {
                t.Cell().Element(C).AlignRight().Text(va);
                t.Cell().Element(C).AlignRight().Text(pct);
                t.Cell().Element(C).Text(x =>
                {
                    x.Span(l.Libelle).Gras(l.Gras);
                    if (l.Complement != "") x.Span($"   {l.Complement}").FontSize(7).FontColor(Couleurs.Discret);
                });
                t.Cell().Element(C);
                t.Cell().Element(C).AlignRight().Text(l.Unitaire is { } u ? Valeur(u) : "").Gras(l.Gras);
                t.Cell().Element(C).AlignRight().Text(Montant(l.Total)).Gras(l.Gras);
                t.Cell().Element(C).AlignRight().Text(Valeur(l.MillePlus)).Gras(l.Gras);
            }
            foreach (var l in p.Lignes) Ligne(l);

            // Prix de revient total, avec la valeur ajoutée
            t.Cell().Element(C).AlignRight().Text("Montant VA").FontSize(7).FontColor(Couleurs.Discret);
            t.Cell().Element(C).AlignRight().Text("%").FontSize(7).FontColor(Couleurs.Discret);
            t.Cell().ColumnSpan(5);
            Ligne(p.PrixRevient, Valeur(p.ValeurAjoutee), Valeur(p.PourcentValeurAjoutee));

            // En-tête des prix : unité de vente, quantité, unité suivante
            t.Cell().ColumnSpan(4).BorderTop(0.6f).BorderColor(Couleurs.Trait).Element(C).Text(p.Observations).Italic();
            foreach (var titre in new[] { p.Unite, p.Quantite, "Unité suivante" })
                t.Cell().BorderTop(0.6f).BorderColor(Couleurs.Trait).Element(C).AlignRight().Text(titre).FontSize(7).FontColor(Couleurs.Discret);
            foreach (var l in p.Prix)
            {
                t.Cell().Element(C).AlignRight().Text(Valeur(l.ValeurAjoutee));
                t.Cell().Element(C).AlignRight().Text(Valeur(l.PourcentValeurAjoutee));
                t.Cell().Element(C).Text(l.Libelle);
                t.Cell().Element(C).Text(l.Coefficient).FontSize(7).FontColor(Couleurs.Discret);
                t.Cell().Element(C).AlignRight().Text(Valeur(l.Unitaire)).Bold();
                t.Cell().Element(C).AlignRight().Text(Valeur(l.Total)).Bold();
                t.Cell().Element(C).AlignRight().Text(Valeur(l.UniteSuivante)).Bold();
            }
            if (p.Coefficient is { } coef)
            {
                t.Cell().ColumnSpan(2);
                t.Cell().Element(C).Text("Coefficient");
                t.Cell().Element(C).Text(coef.ToString("0.000", Fr)).Bold();
                t.Cell().ColumnSpan(3).Element(C).Text(p.Markup is { } mk ? $"Markup  {mk.ToString("0.000", Fr)}" : "");
            }
        });
    });

    // ---------- Contre-valeur dans l'autre monnaie ----------
    private static void ContreValeur(IContainer c, ContreValeurRecap cv) => c.Column(col =>
    {
        col.Item().Element(x => Section(x, $"Contre-valeur en {cv.Monnaie}"));
        foreach (var l in cv.Lignes)
            col.Item().Row(r =>
            {
                r.RelativeItem().Text(l.Libelle);
                r.ConstantItem(60).AlignRight().Text(Valeur(l.Unitaire ?? 0));
                r.ConstantItem(66).AlignRight().Text(Valeur(l.Total));
                r.ConstantItem(60).AlignRight().Text(Valeur(l.MillePlus));
            });
    });

    // ---------- Récapitulatif total par code de sous-total ----------
    private static void RecapTotal(IContainer c, IReadOnlyList<LigneRecapTotal> lignes) => c.Column(col =>
    {
        col.Item().Element(x => Section(x, "Récapitulatif total"));
        col.Item().Table(t =>
        {
            t.ColumnsDefinition(d =>
            {
                d.RelativeColumn();
                d.ConstantColumn(70);
                d.ConstantColumn(70);
                d.ConstantColumn(70);
                d.ConstantColumn(60);
            });
            t.Header(h =>
            {
                h.Cell().Element(Titre).Text("").FontColor(Colors.White);
                foreach (var titre in new[] { "Frais fixes", "Frais variables", "Total", "Mille +" })
                    h.Cell().Element(Titre).AlignRight().Text(titre).FontColor(Colors.White).Bold();
            });
            for (var i = 0; i < lignes.Count; i++)
            {
                var l = lignes[i];
                var total = i == lignes.Count - 1;
                t.Cell().Element(Cellule).Text(l.Libelle).Gras(total);
                t.Cell().Element(Cellule).AlignRight().Text(Valeur(l.Fixes)).Gras(total);
                t.Cell().Element(Cellule).AlignRight().Text(Valeur(l.Variables)).Gras(total);
                t.Cell().Element(Cellule).AlignRight().Text(Montant(l.Total)).Gras(total);
                t.Cell().Element(Cellule).AlignRight().Text(Valeur(l.MillePlus)).Gras(total);
            }
        });
    });

    // ---------- Tableau simple : titres, alignement à droite des colonnes numériques ----------
    private static void Tableau(IContainer c, string titre, (string Titre, float Largeur, bool Droite)[] colonnes,
        IEnumerable<string[]> lignes, float taille = 8) => c.Column(col =>
    {
        col.Item().Element(x => Section(x, titre));
        col.Item().DefaultTextStyle(s => s.FontSize(taille)).Table(t =>
        {
            t.ColumnsDefinition(d =>
            {
                foreach (var k in colonnes)
                    if (k.Largeur == 0) d.RelativeColumn(); else d.ConstantColumn(k.Largeur);
            });
            t.Header(h =>
            {
                foreach (var k in colonnes)
                {
                    var cell = h.Cell().Element(Titre);
                    (k.Droite ? cell.AlignRight() : cell).Text(k.Titre).FontColor(Colors.White).Bold();
                }
            });
            foreach (var l in lignes)
                for (var i = 0; i < colonnes.Length; i++)
                {
                    var cell = t.Cell().Element(Cellule);
                    (colonnes[i].Droite ? cell.AlignRight() : cell).Text(l[i]);
                }
        });
    });

    // ---------- Dossiers précédents ----------
    private void DossiersPrecedents(IContainer c) => Tableau(c, "Dossiers précédents",
        [("Date", 46, false), ("Dossier", 50, false), ("Modèle", 50, false), ("Désignation", 0, false), ("Quantité", 54, true),
         ("Prix unitaire", 70, true), ("Prix qté sup.", 60, true)],
        m.DossiersPrecedents.Select(d => new[]
        {
            d.Date, d.Dossier, d.Modele, d.Designation, Entier(d.Quantite), $"{Valeur(d.PrixVente)} {d.Unite}".Trim(),
            Valeur(d.PrixQuantiteSup),
        }));

    // ---------- Frais annexes ----------
    private void FraisAnnexes(IContainer c) => c.Column(col =>
    {
        col.Item().Element(x => Tableau(x, "Frais annexes",
            [("Article", 80, false), ("Désignation", 0, false), ("Quantité", 54, true), ("Prix unitaire", 60, true),
             ("Coef. marge", 50, true), ("Prix de vente", 64, true)],
            m.FraisAnnexes.Select(f => new[]
            {
                f.Article, f.Designation, Entier(f.Quantite), Valeur(f.PrixUnitaire), Valeur(f.CoefficientMarge), Valeur(f.PrixVente),
            })));
        col.Item().Row(r =>
        {
            r.RelativeItem().AlignRight().Text("Total des frais annexes").Bold();
            r.ConstantItem(64).AlignRight().Text(Montant(m.FraisAnnexes.Sum(f => f.PrixVente))).Bold();
        });
    });

    // ---------- Dorure ----------
    private static void Dorure(IContainer c, IReadOnlyList<LigneDorureRecap> lignes) => Tableau(c, "Dorure",
        [("Laize", 50, true), ("Matière", 0, false), ("Rouleaux", 50, true), ("M²", 60, true), ("Avance", 50, true),
         ("Métrage", 56, true), ("Élément", 40, true)],
        lignes.Select(d => new[]
        {
            Valeur(d.Laize), d.Matiere, Valeur(d.Rouleaux), d.SurfaceM2 == 0 ? "" : d.SurfaceM2.ToString("#,##0.000", Fr),
            Valeur(d.Avance), Entier(d.Metrage), d.Element.ToString(),
        }));

    private void Pied(IContainer c) => c.BorderTop(0.5f).BorderColor(Couleurs.Trait).PaddingTop(3).Row(r =>
    {
        r.RelativeItem().Text("Récapitulatif du devis : document interne").FontSize(7).FontColor(Couleurs.Discret);
        r.ConstantItem(170).AlignRight().Text(t =>
        {
            t.DefaultTextStyle(s => s.FontSize(7).FontColor(Couleurs.Discret));
            t.Span($"{m.Titre} · page ");
            t.CurrentPageNumber();
            t.Span(" / ");
            t.TotalPages();
        });
    });

    private static readonly System.Globalization.CultureInfo Fr = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
    private static string Entier(decimal v) => v == 0 ? "" : v.ToString("#,##0", Fr);
    private static string Valeur(decimal v) => v == 0 ? "" : Montant(v);
}
