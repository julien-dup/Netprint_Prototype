using System.Globalization;
using NetPrint.Modules.Facturation.Contrats;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static NetPrint.Socle.Documents.DocumentsPdf;

namespace NetPrint.Modules.Facturation.Impressions;

// =====================================================================
// Journal partiel des ventes (reprise modernisée de FAC211P2), A4 paysage : par mois, les factures puis les avoirs (jour, n°,
// client, HT, port taxable, port exonéré, escompte, base et montant de TVA, TTC), le total, les anomalies qui empêchent la
// comptabilisation et le récapitulatif des comptes utilisés ; récapitulatif général des comptes à la fin.
// =====================================================================
internal sealed class DocumentJournalPartiel(JournalPartiel journal, string criteres, DateTime edition) : IDocument
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public void Compose(IDocumentContainer conteneur) => conteneur.Page(page =>
    {
        page.PageStandard(false);
        page.Size(PageSizes.A4.Landscape());
        page.DefaultTextStyle(t => t.FontSize(8));
        page.Header().Element(Entete);
        page.Content().PaddingTop(6).Element(Contenu);
        page.Footer().AlignRight().Text(t =>
        {
            t.Span($"Édité le {edition:dd/MM/yyyy à HH:mm} · page ").FontColor(Couleurs.Discret);
            t.CurrentPageNumber().FontColor(Couleurs.Discret);
            t.Span(" / ").FontColor(Couleurs.Discret);
            t.TotalPages().FontColor(Couleurs.Discret);
        });
    });

    private void Entete(IContainer c) => c.Column(col =>
    {
        col.Item().Row(r =>
        {
            r.RelativeItem().Column(g =>
            {
                g.Item().Text($"JOURNAL PARTIEL DES VENTES{(journal.Regeneration ? " — REGÉNÉRATION" : "")}").Bold().FontSize(13).FontColor(Couleurs.Accent);
                g.Item().Text(journal.Societe).Bold();
            });
            r.ConstantItem(330).AlignRight().Column(g =>
            {
                g.Item().AlignRight().Text(criteres);
                g.Item().AlignRight().Text($"{journal.NombreFactures} facture(s) et avoir(s)"
                    + (journal.NombreAnomalies > 0 ? $" · {journal.NombreAnomalies} non comptabilisable(s)" : "")
                    + (journal.NombreEcartees > 0 ? $" · {journal.NombreEcartees} écartée(s), déjà en comptabilité (C)" : "")).FontColor(Couleurs.Discret);
            });
        });
        if (journal.Tronque)
            col.Item().PaddingTop(4).Background(Colors.Orange.Lighten4).Padding(4).AlignCenter()
                .Text($"SÉLECTION INCOMPLÈTE (plus de {LimitesRecherche()} factures) : réduisez la période").Bold();
        col.Item().PaddingTop(4).LineHorizontal(0.8f).LineColor(Couleurs.Accent);
    });

    private static string LimitesRecherche() => NetPrint.Socle.LimitesRecherche.Maximum.ToString("N0", Fr);

    private void Contenu(IContainer c) => c.Column(col =>
    {
        if (journal.Sections.Count == 0)
        {
            col.Item().PaddingTop(40).AlignCenter().Text("Aucune facture pour ces critères.").Italic();
            return;
        }
        col.Spacing(10);
        foreach (var s in journal.Sections)
            col.Item().Column(bloc =>
            {
                bloc.Item().Background(Couleurs.Fond).Padding(4).Text(t =>
                {
                    t.Span(s.Libelle).Bold();
                    t.Span($"  ({s.Lignes.Count})").FontColor(Couleurs.Discret);
                });
                bloc.Item().Element(x => Factures(x, s));
                var anomalies = s.Lignes.Where(l => l.Anomalies.Count > 0 && !l.Ecartee).ToList();
                if (anomalies.Count > 0)
                    bloc.Item().PaddingTop(3).Background(Colors.Red.Lighten5).Padding(4).Column(a =>
                    {
                        a.Item().Text("Non comptabilisables :").Bold().FontColor(Colors.Red.Darken3);
                        foreach (var l in anomalies)
                            a.Item().Text($"N° {l.Numero} : {string.Join(" ; ", l.Anomalies)}").FontColor(Colors.Red.Darken3);
                    });
                var exclues = anomalies.Count > 0 || s.Lignes.Any(l => l.Ecartee);
                bloc.Item().PaddingTop(4).Element(x => Comptes(x, s.Comptes, exclues ? "Comptes utilisés (factures comptabilisables)" : "Comptes utilisés"));
            });
        col.Item().PaddingTop(6).Element(x => Comptes(x, journal.Comptes,
            journal.NombreAnomalies + journal.NombreEcartees > 0 ? "Récapitulatif général (factures comptabilisables)" : "Récapitulatif général des comptes"));
    });

    private static void Factures(IContainer c, SectionJournal s) => c.Table(t =>
    {
        t.ColumnsDefinition(d =>
        {
            d.ConstantColumn(24); d.ConstantColumn(44); d.ConstantColumn(70); d.RelativeColumn();
            for (var i = 0; i < 7; i++) d.ConstantColumn(62);
        });
        t.Header(h =>
        {
            foreach (var (titre, droite) in new[] { ("Jour", false), ("N°", false), ("Client", false), ("Nom", false), ("HT", true),
                         ("Port tax.", true), ("Port exo.", true), ("Escompte", true), ("Base TVA", true), ("TVA", true), ("TTC", true) })
            {
                var cel = h.Cell().BorderBottom(0.6f).BorderColor(Couleurs.Trait).PaddingVertical(2);
                (droite ? cel.AlignRight() : cel).Text(titre).Bold().FontColor(Couleurs.Discret);
            }
        });
        foreach (var l in s.Lignes)
        {
            var ko = l.Anomalies.Count > 0;
            IContainer Cel() => t.Cell().PaddingVertical(1);
            Cel().Text($"{l.Date.Day:00}");
            Cel().Text(t2 =>
            {
                t2.Span($"{l.Numero}");
                if (l.Ecartee) t2.Span(" (C)").Bold().FontColor(Colors.Orange.Darken3);
                else if (ko) t2.Span(" (!)").Bold().FontColor(Colors.Red.Darken2);
            });
            Cel().Text(l.Client);
            Cel().Text(l.Nom).ClampLines(1);
            foreach (var m in new[] { l.Ht, l.PortTaxable, l.PortExonere, l.Escompte, l.Base, l.Tva, l.Ttc })
                Cel().AlignRight().Text(m == 0 ? "" : Montant(m));
        }
        var tot = s.Totaux;
        t.Cell().ColumnSpan(4).BorderTop(0.6f).BorderColor(Couleurs.Trait).PaddingVertical(2)
            .Text($"Total {(s.Avoirs ? "des avoirs" : "des factures")} ({tot.Nombre})").Bold();
        foreach (var m in new[] { tot.Ht, tot.PortTaxable, tot.PortExonere, tot.Escompte, tot.Base, tot.Tva, tot.Ttc })
            t.Cell().BorderTop(0.6f).BorderColor(Couleurs.Trait).PaddingVertical(2).AlignRight().Text(Montant(m)).Bold();
    });

    private static void Comptes(IContainer c, IReadOnlyList<TotalCompte> comptes, string titre) => c.Width(330).Table(t =>
    {
        t.ColumnsDefinition(d => { d.RelativeColumn(); d.ConstantColumn(80); d.ConstantColumn(80); });
        t.Header(h =>
        {
            h.Cell().BorderBottom(0.6f).BorderColor(Couleurs.Trait).PaddingVertical(2).Text(titre).Bold();
            h.Cell().BorderBottom(0.6f).BorderColor(Couleurs.Trait).PaddingVertical(2).AlignRight().Text("Débit").Bold().FontColor(Couleurs.Discret);
            h.Cell().BorderBottom(0.6f).BorderColor(Couleurs.Trait).PaddingVertical(2).AlignRight().Text("Crédit").Bold().FontColor(Couleurs.Discret);
        });
        foreach (var x in comptes)
        {
            t.Cell().PaddingVertical(1).Text(x.Compte);
            t.Cell().PaddingVertical(1).AlignRight().Text(x.Debit == 0 ? "" : Montant(x.Debit));
            t.Cell().PaddingVertical(1).AlignRight().Text(x.Credit == 0 ? "" : Montant(x.Credit));
        }
        var (debit, credit) = (comptes.Sum(x => x.Debit), comptes.Sum(x => x.Credit));
        t.Cell().BorderTop(0.6f).BorderColor(Couleurs.Trait).PaddingVertical(2).Text(debit == credit ? "Total (équilibré)" : "Total (DÉSÉQUILIBRÉ)").Bold();
        t.Cell().BorderTop(0.6f).BorderColor(Couleurs.Trait).PaddingVertical(2).AlignRight().Text(Montant(debit)).Bold();
        t.Cell().BorderTop(0.6f).BorderColor(Couleurs.Trait).PaddingVertical(2).AlignRight().Text(Montant(credit)).Bold();
    });
}
