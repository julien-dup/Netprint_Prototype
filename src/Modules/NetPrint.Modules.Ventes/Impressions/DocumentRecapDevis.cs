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
// Lot R1 : en-tête, outils, textes libres, papiers, matières.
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
                d.ConstantColumn(12);   // élément
                d.ConstantColumn(44);   // sorte
                d.ConstantColumn(18);   // grammage
                d.ConstantColumn(18);   // couleur
                d.ConstantColumn(9);    // provenance
                d.ConstantColumn(44);   // format papier
                d.ConstantColumn(44);   // format tirage
                d.ConstantColumn(16);   // poses
                d.ConstantColumn(24);   // nb x pages / épaisseur
                d.ConstantColumn(28);   // couleurs
                d.ConstantColumn(28);   // gâche
                d.ConstantColumn(30);   // feuilles tirage
                d.ConstantColumn(30);   // feuilles / mètres
                d.ConstantColumn(32);   // poids
                d.ConstantColumn(40);   // prix unitaire
                d.RelativeColumn();     // coût
                d.ConstantColumn(34);   // mille +
            });
            t.Header(h =>
            {
                void T(string texte, bool droite = false)
                {
                    var cell = h.Cell().Element(Titre);
                    (droite ? cell.AlignRight() : cell).Text(texte).FontColor(Colors.White).Bold();
                }
                T(""); T("Sorte"); T("Gr", true); T("Col"); T("P"); T("Papier"); T("Tirage"); T("Pose", true);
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
