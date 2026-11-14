using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Documents;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using static NetPrint.Socle.Documents.DocumentsPdf;

namespace NetPrint.Modules.Production.Impressions;

// =====================================================================
// Articles à fabriquer d'un dossier (reprise modernisée de DOS514P / DOS514PR) : en-tête du dossier (n° en code-barres, client,
// désignation, modification) ; par article : code-barres, désignation, références, conditionnement, matière, box, EAN, description
// technique, observations BAG, données de fabrication ; par ligne : quantité lancée, commande servie, MAD, case « quantité
// fabriquée » à remplir à la main, textes et livraisons de la commande, dépôt de destination. Une page par article si la société
// le demande (DOS005.PDDEVT, 5e caractère). Fers à dorer / gaufrer de l'outillage (AFC020) par ligne, modèle (SOP22 = N), LIMITE P1
// (POPT07 = O).
// =====================================================================
internal sealed class DocumentArticlesAFabriquer(ModeleArticlesAFabriquer modele) : IDocument
{
    public void Compose(IDocumentContainer conteneur)
    {
        if (modele.UneParPage && modele.Articles.Count > 1)
            foreach (var a in modele.Articles) Page(conteneur, [a]);
        else
            Page(conteneur, modele.Articles);
    }

    private void Page(IDocumentContainer conteneur, IReadOnlyList<ArticleEdite> articles) => conteneur.Page(page =>
    {
        page.PageStandard(false);
        page.Header().Element(Entete);
        page.Content().PaddingTop(6).Column(col =>
        {
            col.Spacing(8);
            if (articles.Count == 0) col.Item().PaddingTop(40).AlignCenter().Text("Aucun article à fabriquer sur ce dossier.").Italic();
            foreach (var a in articles) col.Item().Element(c => Article(c, a));
        });
        page.Footer().Element(Pied);
    });

    private void Entete(IContainer c) => c.Column(col =>
    {
        var e = modele.Entete;
        col.Item().Row(r =>
        {
            r.RelativeItem().Column(g =>
            {
                g.Item().Text("FABRICATION ARTICLES").Bold().FontSize(13).FontColor(Couleurs.Accent);
                g.Item().Text(t =>
                {
                    t.Span("Client : ").FontColor(Couleurs.Discret);
                    t.Span($"{e.CompteGeneral}/{e.CompteClient}  ");
                    t.Span(e.Client).Bold();
                });
                g.Item().Text(t =>
                {
                    t.Span("Désignation : ").FontColor(Couleurs.Discret);
                    t.Span(e.Designation1).Bold();
                });
                if (e.Designation2 != "") g.Item().PaddingLeft(58).Text(e.Designation2).Bold();
                if (e.Modification != "") g.Item().Text($"Avec modification : {e.Modification}").Bold().FontColor(Couleurs.Accent);
                if (e.Modele != "") g.Item().Text($"Modèle : {e.Modele}");
            });
            r.ConstantItem(150).AlignRight().Column(g =>
            {
                g.Item().AlignRight().Text($"Dossier n° {e.Dossier}").Bold().FontSize(13);
                if (CodeBarres.EstCodable39(e.CodeBarre))
                    g.Item().AlignRight().Width(140).Height(22).Svg(CodeBarres.Code39Svg(e.CodeBarre)).FitArea();
            });
        });
        col.Item().PaddingTop(4).LineHorizontal(0.8f).LineColor(Couleurs.Accent);
    });

    private static void Article(IContainer c, ArticleEdite a) => c.PreventPageBreak().Border(0.6f).BorderColor(Couleurs.Trait).Column(bloc =>
    {
        bloc.Item().Background(Couleurs.Fond).Padding(5).Row(r =>
        {
            r.ConstantItem(150).Column(g =>
            {
                g.Item().Text(a.Indice == "" ? a.Article : $"{a.Article}  ind. {a.Indice}").Bold().FontSize(11);
                if (CodeBarres.EstCodable39(a.CodeBarre))
                    g.Item().PaddingTop(2).Width(140).Height(18).Svg(CodeBarres.Code39Svg(a.CodeBarre)).FitArea();
            });
            r.RelativeItem().Column(g =>
            {
                g.Item().Text(a.Designation).Bold().FontSize(10);
                g.Item().Text(t =>
                {
                    if (a.ReferenceImprimee != "") { t.Span("Réf. client : ").FontColor(Couleurs.Discret); t.Span($"{a.ReferenceImprimee}   "); }
                    if (a.Produit != 0) { t.Span("N° produit : ").FontColor(Couleurs.Discret); t.Span($"{a.Produit}   "); }
                    if (a.Norme != "") { t.Span("Norme : ").FontColor(Couleurs.Discret); t.Span(a.Norme); }
                });
            });
            if (a.Bag) r.ConstantItem(36).AlignRight().Text("BAG").Bold().FontColor(Couleurs.Accent);
        });

        // Informations de l'article
        var infos = new List<(string Libelle, string Valeur, bool Gras)>
        {
            ("Conditionnement", a.Conditionnement, false), ("Matière UC", a.MatiereUc, false), ("Structure", a.Structure, false),
            ("N° de box", a.Box, false), ("Code EAN", a.Ean, true), ("Réf. colorimétrie", a.ReferenceCouleur, false),
            ("Box (fiche de composition)", a.BoxFicheComposition, false), ("Sens d'enroulement", a.SensEnroulement, false),
        };
        var lignesInfo = infos.Where(i => i.Valeur != "").ToList();
        if (lignesInfo.Count > 0 || a.DescriptionTechnique.Count > 0 || a.ObservationsBag.Count > 0 || a.DonneesFabrication.Count > 0)
            bloc.Item().PaddingHorizontal(5).PaddingVertical(3).Column(g =>
            {
                foreach (var (libelle, valeur, gras) in lignesInfo)
                    g.Item().Text(t =>
                    {
                        t.Span($"{libelle} : ").FontColor(Couleurs.Discret);
                        t.Span(valeur).Gras(gras);
                    });
                if (a.DescriptionTechnique.Count > 0)
                {
                    g.Item().PaddingTop(2).Text("Obs. technique :").Underline().FontColor(Couleurs.Discret);
                    foreach (var d in a.DescriptionTechnique) g.Item().Text(d);
                }
                foreach (var o in a.ObservationsBag) g.Item().PaddingTop(1).Text(o).Bold();
                foreach (var d in a.DonneesFabrication) g.Item().Text(d).Bold();
            });

        // Lignes : quantité lancée, commande servie, MAD, quantité fabriquée à la main
        bloc.Item().PaddingHorizontal(5).PaddingBottom(4).Table(table =>
        {
            table.ColumnsDefinition(cols =>
            {
                cols.ConstantColumn(70);
                cols.ConstantColumn(80);
                cols.RelativeColumn();
                cols.ConstantColumn(60);
                cols.ConstantColumn(110);
            });
            table.Header(h =>
            {
                foreach (var t in new[] { "Quantité", "Commande", "Réf. commande", "MAD", "Quantité fabriquée" })
                    h.Cell().BorderBottom(0.5f).BorderColor(Couleurs.Trait).PaddingVertical(2).Text(t).FontSize(7.5f).FontColor(Couleurs.Discret);
            });
            foreach (var l in a.Lignes)
            {
                table.Cell().PaddingTop(3).Text(Quantite(l.Quantite)).Bold().FontSize(10);
                table.Cell().PaddingTop(3).Text(l.Commande);
                table.Cell().PaddingTop(3).Text(l.ReferenceCommande);
                table.Cell().PaddingTop(3).Text(Date(l.MiseADisposition));
                table.Cell().PaddingTop(3).Height(18).Border(0.6f).BorderColor(Couleurs.Discret);
                if (l.TextesCommande.Count > 0 || l.Livraisons.Count > 0 || l.Depot != "" || l.Fers.Count > 0 || l.LimiteP1 is not null)
                    table.Cell().ColumnSpan(5).PaddingLeft(70).PaddingBottom(2).Column(g =>
                    {
                        foreach (var t in l.TextesCommande) g.Item().Text(t).FontSize(8);
                        if (l.Livraisons.Count > 0) g.Item().PaddingTop(2).Element(x => Livraisons(x, l));
                        if (l.LimiteP1 is { } limite) g.Item().Text($"LIMITE P1 : {Quantite(limite)}").Bold();
                        foreach (var (dorer, fers) in new[] { (true, "Fers à dorer"), (false, "Fers à gaufrer") })
                        {
                            var liste = l.Fers.Where(f => f.Dorer == dorer).ToList();
                            for (var i = 0; i < liste.Count; i++)
                                g.Item().Row(r =>
                                {
                                    r.ConstantItem(80).Text(i == 0 ? $"{fers} :" : "").FontColor(Couleurs.Discret);
                                    r.ConstantItem(80).Text(liste[i].Code).Bold();
                                    r.RelativeItem().Text(liste[i].Designation);
                                });
                        }
                        if (l.Depot != "") g.Item().Text($"Dépôt de destination : {l.Depot}").Bold();
                    });
            }
            if (a.AvecTotal)
                table.Cell().ColumnSpan(5).BorderTop(0.5f).BorderColor(Couleurs.Trait).PaddingTop(2)
                    .Text($"TOTAL LANCÉ : {Quantite(a.TotalLance)}").Bold();
        });
    });

    private static void Livraisons(IContainer c, LigneArticleEditee l) => c.Table(table =>
    {
        table.ColumnsDefinition(cols =>
        {
            cols.ConstantColumn(70);
            cols.ConstantColumn(60);
            cols.ConstantColumn(60);
            cols.ConstantColumn(70);
            cols.RelativeColumn();
        });
        table.Header(h =>
        {
            foreach (var t in new[] { "Livraison", "Qté cde", "Max liv.", "N° appel", "Destinataire" })
                h.Cell().Text(t).FontSize(7).FontColor(Couleurs.Discret);
        });
        foreach (var v in l.Livraisons)
        {
            table.Cell().Text(v.ALaDemande ? "À la demande" : Date(v.Date)).FontSize(8);
            table.Cell().Text(Quantite(v.Quantite)).FontSize(8);
            table.Cell().Text(v.QuantiteMax == 0 ? "" : Quantite(v.QuantiteMax)).FontSize(8);
            table.Cell().Text(v.Appel).FontSize(8);
            table.Cell().Text($"{v.Destinataire} {v.Ville}".Trim()).FontSize(8);
        }
        if (l.TotalCommande is { } total)
        {
            table.Cell().Text("Total cde").FontSize(8).Bold();
            table.Cell().Text(Quantite(total)).FontSize(8).Bold();
        }
    });

    private void Pied(IContainer c) => c.Row(r =>
    {
        r.RelativeItem().Text($"Édité le {modele.Entete.Edition:dd/MM/yyyy} à {modele.Entete.Edition:HH:mm}").FontSize(7).FontColor(Couleurs.Discret);
        r.RelativeItem().AlignRight().Text(t =>
        {
            t.DefaultTextStyle(s => s.FontSize(7).FontColor(Couleurs.Discret));
            t.Span("Page ");
            t.CurrentPageNumber();
            t.Span(" / ");
            t.TotalPages();
        });
    });
}
