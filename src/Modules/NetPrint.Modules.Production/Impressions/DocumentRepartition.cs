using NetPrint.Modules.Production.Services;
using NetPrint.Socle.Documents;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static NetPrint.Socle.Documents.DocumentsPdf;

namespace NetPrint.Modules.Production.Impressions;

// =====================================================================
// Répartition des articles par planche (reprise modernisée de DOSREPP / DOSREPPR), A4 paysage : en-tête (dossier en
// code-barres, client, MAD, étude d'imposition) ; une ligne par article (quantité, article, réf. client, désignation, matière,
// emballage, nombre de caisses, poses par planche) ; poses vides avec une étude ; totaux : exemplaires, code planche, poses,
// feuilles, n° de forme. Toutes les planches utilisées sur la même page (le RPG en imprimait 8, puis 9 à 15 sur une 2e page).
// Conditionnement (si DOS005.PIGNOR <> O) et dorure du devis sous le tableau.
// =====================================================================
internal sealed class DocumentRepartition(ModeleRepartitionEditee modele) : IDocument
{
    public void Compose(IDocumentContainer conteneur) => conteneur.Page(page =>
    {
        page.PageStandard(false);
        page.Size(PageSizes.A4.Landscape());
        page.Header().Element(Entete);
        page.Content().PaddingTop(8).Column(col =>
        {
            col.Item().Element(Tableau);
            if (modele.Conditionnements.Count > 0) col.Item().PaddingTop(10).Element(Conditionnement);
            if (modele.Dorures.Count > 0) col.Item().PaddingTop(10).Element(Dorure);
        });
        page.Footer().Row(r =>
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
    });

    private void Entete(IContainer c) => c.Column(col =>
    {
        var e = modele.Entete;
        col.Item().Row(r =>
        {
            r.RelativeItem().Column(g =>
            {
                g.Item().Text("RÉPARTITION ARTICLES").Bold().FontSize(13).FontColor(Couleurs.Accent);
                g.Item().Text(t =>
                {
                    t.Span("Client : ").FontColor(Couleurs.Discret);
                    t.Span(e.Client).Bold();
                    if (e.MiseADisposition is { } mad) { t.Span("     MAD : ").FontColor(Couleurs.Discret); t.Span(Date(mad)).Bold(); }
                });
                g.Item().Text(e.Designation1);
                if (modele.Etude is { } etude)
                    g.Item().Text(t =>
                    {
                        t.Span("Étude n° ").FontColor(Couleurs.Discret);
                        t.Span($"{etude}  ").Bold();
                        t.Span(modele.DesignationEtude);
                    });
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

    // Conditionnement (DOSREPP 07) : « 12 UC  Carton 40x30 (77)  par 500 »
    private void Conditionnement(IContainer c) => c.PreventPageBreak().Column(col =>
    {
        col.Item().Text("CONDITIONNEMENT").Bold().FontColor(Couleurs.Accent);
        foreach (var u in modele.Conditionnements)
            col.Item().Row(r =>
            {
                r.ConstantItem(60).AlignRight().Text($"{Quantite(u.Caisses)} UC").Bold();
                r.ConstantItem(12);
                r.RelativeItem().Text(u.Matiere == 0 ? "" : $"{u.LibelleMatiere} ({u.Matiere})".TrimStart());
                r.ConstantItem(120).Text($"par {Quantite(u.Par)} ex");
            });
    });

    // Dorure du devis (DOSREPP 13 / 14)
    private void Dorure(IContainer c) => c.PreventPageBreak().Column(col =>
    {
        col.Item().Text("DORURE").Bold().FontColor(Couleurs.Accent);
        col.Item().Table(table =>
        {
            table.ColumnsDefinition(cols =>
            {
                cols.ConstantColumn(60);
                cols.RelativeColumn();
                cols.ConstantColumn(70);
                cols.ConstantColumn(70);
                cols.ConstantColumn(70);
                cols.ConstantColumn(70);
                cols.ConstantColumn(50);
            });
            table.Header(h =>
            {
                foreach (var t in new[] { "Laize", "Matière", "Rouleaux", "M²", "Avance", "Nb bobines", "N° élt" })
                    h.Cell().BorderBottom(0.5f).BorderColor(Couleurs.Trait).Text(t).FontSize(7.5f).FontColor(Couleurs.Discret);
            });
            foreach (var d in modele.Dorures)
            {
                table.Cell().Text(Quantite(d.Laize));
                table.Cell().Text(d.Matiere == 0 ? "" : $"{d.LibelleMatiere} ({d.Matiere})".TrimStart());
                table.Cell().Text(Quantite(d.Rouleaux));
                table.Cell().Text(Quantite(d.MetresCarres));
                table.Cell().Text(Quantite(d.Avance));
                table.Cell().Text(d.Bobines == 0 ? "" : $"{d.Bobines}");
                table.Cell().Text($"{d.Element}");
            }
        });
    });

    private void Tableau(IContainer c) => c.Table(table =>
    {
        var n = modele.NombrePlanches;
        var serre = n > 10;                // jusqu'à 15 planches : colonnes et totaux resserrés pour garder la désignation lisible
        table.ColumnsDefinition(cols =>
        {
            cols.ConstantColumn(serre ? 48 : 55);      // quantité
            cols.RelativeColumn(3);                    // article, désignation, matière
            cols.ConstantColumn(serre ? 62 : 80);      // réf. client
            cols.ConstantColumn(serre ? 48 : 60);      // emballage, caisses
            for (var i = 0; i < n; i++) cols.ConstantColumn(serre ? 30 : 34);
        });

        IContainer Entete(IContainer x) => x.Background(Couleurs.Fond).BorderBottom(0.6f).BorderColor(Couleurs.Trait).PaddingVertical(3).PaddingHorizontal(2);
        IContainer Cellule(IContainer x) => x.BorderBottom(0.4f).BorderColor(Couleurs.Trait).PaddingVertical(3).PaddingHorizontal(2);

        table.Header(h =>
        {
            h.Cell().Element(Entete).AlignRight().Text("Qté").Bold();
            h.Cell().Element(Entete).Text("Article / désignation / matière").Bold();
            h.Cell().Element(Entete).Text("Réf. client").Bold();
            h.Cell().Element(Entete).AlignRight().Text("Emb. / nb").Bold();
            for (var i = 0; i < n; i++)
            {
                var code = modele.Planches[i].Code;
                h.Cell().Element(Entete).AlignCenter().Text(code == "" ? $"P{i + 1}" : code).Bold();
            }
        });

        foreach (var l in modele.Lignes)
        {
            table.Cell().Element(Cellule).AlignRight().Text(Quantite(l.Quantite)).Bold();
            table.Cell().Element(Cellule).Column(g =>
            {
                g.Item().Text(t =>
                {
                    t.Span(l.Article).Bold();
                    if (l.Indice != "") t.Span($"  ind. {l.Indice}");
                });
                g.Item().Text(l.Designation).FontSize(8);
                if (l.Matiere != "") g.Item().Text(l.Matiere).FontSize(8).FontColor(Couleurs.Discret);
            });
            table.Cell().Element(Cellule).Text(l.ReferenceImprimee).FontSize(8);
            table.Cell().Element(Cellule).AlignRight().Column(g =>
            {
                if (l.Emballage > 0)
                {
                    g.Item().AlignRight().Text(Quantite(l.Emballage)).FontSize(8);
                    g.Item().AlignRight().Text($"NB {l.Caisses}").FontSize(8);
                }
            });
            for (var i = 0; i < n; i++)
                table.Cell().Element(Cellule).AlignCenter().Text(l.Poses[i] == 0 ? "" : $"{l.Poses[i]}").Bold();
        }

        // Totaux : libellé sur les 4 premières colonnes, valeur par planche
        void Total(string libelle, Func<int, string> valeur, bool gras = false)
        {
            table.Cell().ColumnSpan(4).Element(Cellule).AlignRight().Text(libelle).Bold();
            for (var i = 0; i < n; i++) table.Cell().Element(Cellule).AlignCenter().Text(valeur(i)).FontSize(serre ? 6.5f : 8).Gras(gras);
        }
        if (modele.Vides is { } vides) Total("Vide", i => vides[i] == 0 ? "" : $"{vides[i]}");
        Total($"Total : {Quantite(modele.TotalQuantite)} ex   ·   Nb poses", i => modele.Planches[i].Poses is > 0 and var p ? $"{p}" : "", true);
        Total("Exemplaires", i => modele.Totaux.Exemplaires[i] == 0 ? "" : Quantite(modele.Totaux.Exemplaires[i]));
        Total("Nb feuilles", i => modele.Totaux.Feuilles[i] == 0 ? "" : Quantite(modele.Totaux.Feuilles[i]), true);
        Total("N° forme", i => modele.Planches[i].Forme is > 0 and var f && f != RepartitionDossierService.SansForme ? $"{f}" : "");
    });
}
