namespace NetPrint.Noyau.Droits.Nouveau;

// Ligne du journal des droits, lisible : qui, quand, sur qui, sur quelle société ou quel service, quoi, avant, après
public sealed record LigneJournal(DateTime Date, string Par, string Nature, string Utilisateur, int? Societe, string Service, string Sujet, string Avant, string Apres);

// Tronque : la période compte plus de changements que le garde-fou ; seuls les plus récents ont été examinés (périmètre et
// texte compris) : réduire la période
public sealed record JournalDroits(IReadOnlyList<LigneJournal> Lignes, bool Tronque, string Perimetre);

// =====================================================================
// Espace Administration, journal (conception § 5.8 et 5.12) : l'historique des changements de droits (table DRTHIS), en
// lecture seule. Même droit que le reste de l'espace. Ce que voit un administrateur d'une partie des sociétés :
//   - les changements faits sur ses sociétés ;
//   - les changements des services (communs au serveur, qu'il voit déjà) et la reprise ;
//   - l'identité (création, désactivation…) des seuls utilisateurs qu'il voit (présents sur une de ses sociétés).
// Qui administre tout le serveur voit tout. La visibilité se juge au présent : l'identité d'un utilisateur arrivé hier sur
// une de ses sociétés lui est montrée depuis l'origine ; celle d'un utilisateur qui n'y est plus ne l'est plus.
// =====================================================================
public sealed partial class AdministrationDroitsService
{
    public const int GardeFouJournal = 10_000;

    // Période : du jour « du » au jour « au » compris ; texte : cherché dans toutes les colonnes affichées (vide = tout)
    public async Task<JournalDroits> JournalAsync(DateOnly du, DateOnly au, string? texte, CancellationToken ct = default)
    {
        var perimetre = await PerimetreAsync(ct);
        if (au < du) (du, au) = (au, du);
        var lignes = await _tables.LireHistoriqueAsync(du.ToDateTime(TimeOnly.MinValue), au.AddDays(1).ToDateTime(TimeOnly.MinValue), GardeFouJournal + 1, ct);
        var m = await _tables.LireAsync(ct);
        // La ligne de trop ne sert qu'à savoir qu'il y en avait davantage : elle n'est ni filtrée ni montrée
        var journal = Journal([.. lignes.Take(GardeFouJournal)], m, perimetre.Societes, texte);
        return new JournalDroits(journal, lignes.Count > GardeFouJournal,
            Lisible(perimetre) + (perimetre.Societes is null ? "" : " Les changements faits sur les autres sociétés ne vous sont pas montrés."));
    }

    internal static IReadOnlyList<LigneJournal> Journal(IReadOnlyList<LigneHistorique> lignes, ModeleNouveau m, IReadOnlySet<int>? societes, string? texte)
    {
        var utilisateurs = m.Utilisateurs.ToDictionary(u => u.Id, u => u.Nom.Trim());
        var services = m.Services.ToDictionary(s => s.Id, s => s.Nom.Trim());
        var visibles = societes is null ? null : m.Presences.Where(p => societes.Contains(p.Societe)).Select(p => p.Utilisateur).ToHashSet();
        var cherche = (texte ?? "").Trim();

        bool Visible(LigneHistorique l) =>
            societes is null
            || (l.Societe is { } s ? societes.Contains(s)                       // un changement sur une société : la sienne
                : l.Utilisateur is { } u ? visibles!.Contains(u)                 // identité d'un utilisateur : s'il le voit
                : true);                                                         // service ou reprise : communs au serveur

        return [.. lignes.Where(Visible).Select(l => new LigneJournal(l.Date, l.Auteur,
                l.Action == "R" ? "Reprise" : "Modification",
                l.Utilisateur is { } u ? utilisateurs.GetValueOrDefault(u, $"utilisateur n° {u} (retiré)") : "",
                l.Societe,
                l.Service is { } sv ? services.GetValueOrDefault(sv, $"service n° {sv} (retiré)") : "",
                l.Sujet, l.Avant, l.Apres))
            .Where(j => cherche == "" || new[] { j.Par, j.Nature, j.Utilisateur, j.Service, j.Sujet, j.Avant, j.Apres, j.Societe?.ToString() ?? "" }
                .Any(v => v.Contains(cherche, StringComparison.CurrentCultureIgnoreCase)))];
    }
}
