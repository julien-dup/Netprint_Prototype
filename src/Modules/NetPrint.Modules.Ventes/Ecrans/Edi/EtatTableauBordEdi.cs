using System.Globalization;
using NetPrint.Modules.Ventes.Ecrans.Commandes;
using NetPrint.Modules.Ventes.Services;
using NetPrint.Web.Commun;

namespace NetPrint.Modules.Ventes.Ecrans.Edi;

// État du tableau de bord EDI pendant la session : en revenant de la fiche d'une ligne EDI, on retrouve critères, liste,
// filtres et sélection
public sealed class EtatTableauBordEdi
{
    public CriteresEdi Criteres { get; set; } = new();
    public ResultatTableauBordEdi? Resultat { get; set; }
    public long? Selection { get; set; }

    // Filtre rapide sur le statut (pastilles au-dessus de la liste) : libellé du groupe, null = tous
    public string? FiltreStatut { get; set; }
    public bool ValeursDefautLues { get; set; }

    internal EtatGrille Grille { get; } = new("ventes.edi");

    // ---- Critères par défaut de l'utilisateur (ex-TableauBordEDI.ini du poste), rangés avec l'affichage de la grille ----
    private const string CleAssistante = "assistante";
    private const string CleCases = "cases";

    // Cases dans un ordre fixe, une lettre O / N chacune
    private static readonly (Func<CriteresEdi, bool> Lire, Action<CriteresEdi, bool> Ecrire)[] Cases =
    [
        (c => c.Appels, (c, v) => c.Appels = v), (c => c.CommandesFermes, (c, v) => c.CommandesFermes = v),
        (c => c.Nouveau, (c, v) => c.Nouveau = v), (c => c.Modification, (c, v) => c.Modification = v),
        (c => c.Suppression, (c, v) => c.Suppression = v), (c => c.EnAttente, (c, v) => c.EnAttente = v),
        (c => c.Validee, (c, v) => c.Validee = v), (c => c.Confirmee, (c, v) => c.Confirmee = v),
        (c => c.Anomalie, (c, v) => c.Anomalie = v), (c => c.NouvelleReference, (c, v) => c.NouvelleReference = v),
        (c => c.NonCouvert, (c, v) => c.NonCouvert = v), (c => c.Supprimee, (c, v) => c.Supprimee = v),
        (c => c.Livrees, (c, v) => c.Livrees = v),
    ];

    // Critères à blanc, avec l'assistante et les cases mémorisées par l'utilisateur (sinon celles de CriteresEdi)
    internal static CriteresEdi CriteresParDefaut(PreferencesGrille p)
    {
        var c = new CriteresEdi();
        if (p.Valeurs.TryGetValue(CleAssistante, out var a)) c.Assistante = a;
        if (p.Valeurs.TryGetValue(CleCases, out var cases) && cases.Length == Cases.Length)
            for (var i = 0; i < Cases.Length; i++) Cases[i].Ecrire(c, cases[i] == 'O');
        return c;
    }

    internal static void MemoriserParDefaut(PreferencesGrille p, CriteresEdi c)
    {
        p.Valeurs[CleAssistante] = c.Assistante.Trim().ToUpper(CultureInfo.InvariantCulture);
        p.Valeurs[CleCases] = string.Concat(Cases.Select(x => x.Lire(c) ? 'O' : 'N'));
    }
}
