using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using M = NetPrint.Modules.Ventes.Services.Import.MoteurImportCommande;

namespace NetPrint.Modules.Ventes.Services.Import;

// =====================================================================
// Articles avec nomenclature dans l'import (sans base) : chaque ligne d'un article composé reçoit, juste après elle, les
// lignes de ses composants, comme la saisie (SaisieLignesService.Composants, NEG520 l. 4727-4830) :
//   - ligne normale ou « à la demande » : une ligne par composant (quantité × ANQTE, gratuite ou « prix à définir »),
//     image de la ligne du composé ;
//   - appel sur une ligne « à la demande » créée par l'import : un appel par composant, sur la ligne du composant créée
//     par l'import ;
//   - appel sur une ligne « à la demande » existante (mode E) : un appel par ligne « à la demande » non soldée de ses
//     composants.
// Les rangs sont renumérotés dans l'ordre d'écriture ; RangCompose relie le composant à son composé (DNLCOM à l'écriture).
// =====================================================================
internal static class ComposantsImport
{
    internal sealed record Nomenclature(string Article, string Indice, int Quantite, bool AFacturer);

    // Ligne « à la demande » existante d'un composé (mode E) et lignes de ses composants
    internal sealed record ExistanteComposee(LigneSaisie Origine, IReadOnlyList<LigneSaisie> Composants);

    internal static List<AnomalieImport> Developper(List<M.LigneGeneree> lignes, ContexteLigne c,
        IReadOnlyDictionary<(string, string), IReadOnlyList<Nomenclature>> nomenclatures,
        IReadOnlyDictionary<(string, string), ArticleLigne> articles, IReadOnlyDictionary<string, long> tnums,
        IReadOnlyDictionary<int, ExistanteComposee> existantes)
    {
        var anomalies = new List<AnomalieImport>();
        var parRang = lignes.ToDictionary(g => g.Rang);
        var origineDe = new Dictionary<M.LigneGeneree, M.LigneGeneree>();     // appel → sa ligne « à la demande »
        var composeDe = new Dictionary<M.LigneGeneree, M.LigneGeneree>();     // composant → son composé
        var composantsDe = new Dictionary<M.LigneGeneree, List<M.LigneGeneree>>();
        var resultat = new List<M.LigneGeneree>();

        foreach (var g in lignes.OrderBy(x => x.Rang))
        {
            if (g.RangOrigine is { } ro) origineDe[g] = parRang[ro];
            resultat.Add(g);
            if (!g.Fiche.Nomenclature) continue;
            var nomenclature = nomenclatures.GetValueOrDefault((g.Ligne.Article, g.Ligne.Indice)) ?? [];
            int? ParComposant(LigneSaisie k) =>
                nomenclature.Where(n => n.Article == k.Article && n.Indice == k.Indice).Select(n => (int?)n.Quantite).FirstOrDefault();

            var crees = new List<M.LigneGeneree>();
            void Ajouter(LigneSaisie k, ArticleLigne fiche, M.LigneGeneree? origine)
            {
                if (!tnums.TryGetValue(k.Unite, out var tnum))
                    anomalies.Add(new(g.LigneFichier, 0, $"L'unité de vente « {k.Unite} » du composant {k.Article} n'existe pas.", true));
                var n = new M.LigneGeneree { LigneFichier = g.LigneFichier, Ligne = k, Fiche = fiche, Tnum = tnum };
                composeDe[n] = g;
                if (origine is not null) origineDe[n] = origine;
                crees.Add(n);
            }

            if (g.RangOrigine is { } rangOrigine)
            {
                // Appel sur une ligne « à la demande » de l'import : sur les lignes de ses composants
                var origine = parRang[rangOrigine];
                foreach (var oc in composantsDe.GetValueOrDefault(origine) ?? [])
                    Ajouter(SaisieLignesService.AppelComposant(oc.Ligne, g.Ligne, origine.Ligne, ParComposant(oc.Ligne)), oc.Fiche, oc);
            }
            else if (g.Ligne.LigneOrigine > 0)
            {
                // Appel sur une ligne « à la demande » existante (mode E)
                if (existantes.GetValueOrDefault(g.Ligne.LigneOrigine) is not { } e) continue;
                foreach (var k in e.Composants.Where(k => k.Statut == StatutsLigne.ALaDemande && !k.Soldee))
                {
                    if (!articles.TryGetValue((k.Article, k.Indice), out var fiche))
                    {
                        anomalies.Add(new(g.LigneFichier, 0, MessagesLigne.ComposantInexistant(k.Article, k.Indice), true));
                        continue;
                    }
                    Ajouter(SaisieLignesService.AppelComposant(k, g.Ligne, e.Origine, ParComposant(k)), fiche, null);
                }
            }
            else
                foreach (var n in nomenclature)
                {
                    if (!articles.TryGetValue((n.Article, n.Indice), out var fiche))
                    {
                        anomalies.Add(new(g.LigneFichier, 0, MessagesLigne.ComposantInexistant(n.Article, n.Indice), true));
                        continue;
                    }
                    Ajouter(SaisieLignesService.Composant(c, g.Ligne, fiche, n.Article, n.Indice, n.Quantite, n.AFacturer), fiche, null);
                }
            composantsDe[g] = crees;
            resultat.AddRange(crees);
        }

        // Rangs dans l'ordre d'écriture, liens recalculés
        lignes.Clear();
        for (var i = 0; i < resultat.Count; i++) resultat[i].Rang = i + 1;
        foreach (var g in resultat)
        {
            g.RangOrigine = origineDe.TryGetValue(g, out var o) ? o.Rang : null;
            g.RangCompose = composeDe.TryGetValue(g, out var p) ? p.Rang : null;
        }
        lignes.AddRange(resultat);
        return anomalies;
    }

    // Besoin des composants gérés en stock créés par l'import (hors appels), par article : à comparer au disponible
    internal static IEnumerable<(string Article, string Indice, ArticleLigne Fiche, int Besoin)> BesoinsStock(IEnumerable<M.LigneGeneree> lignes) =>
        lignes.Where(g => g.RangCompose is not null && g.RangOrigine is null && g.Ligne.LigneOrigine == 0 && g.Fiche.StockControle)
            .GroupBy(g => (g.Ligne.Article, g.Ligne.Indice))
            .Select(x => (x.Key.Article, x.Key.Indice, x.First().Fiche, x.Sum(g => g.Ligne.Quantite ?? 0)));
}
