using System.Reflection;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Moteur;

// =====================================================================
// Copie et suppression d'éléments, texte libre (lot S3c-3).
// DEV100, écran 4 : F8 = copie complète de l'élément courant (premier élément non renseigné ou nouvel élément, 30 au
// plus, désignation « copie … », 4925) ; option 3 = suppression de l'élément courant après confirmation (4587) ;
// SPSOR renumérote les éléments de 1 à n à l'écriture (W4LIG, 18613). Texte libre (SPTEXTE, SPVAL42) : 300 lignes
// pour le devis (D50004), 50 pour un élément (D60004), 74 caractères, « double brillance » (gras) par ligne ; les
// lignes sont écrites de la première à la dernière non vide.
// =====================================================================
internal static class ElementsDevis
{
    public const int Maximum = 30;                 // RANG4 ≤ 29 avant l'ajout (F8)
    public const int LongueurDesignation = 25;     // DDDESI
    public const int LignesTexteDevis = 300;       // D50004 (OCC)
    public const int LignesTexteElement = 50;      // D60004 (TXT)
    public const int LongueurTexte = 74;           // F14TXT, F24TXT

    public static string DesignationCopie(string? designation) => Tronquer($"copie {(designation ?? "").Trim()}", LongueurDesignation);

    public static string Tronquer(string v, int longueur) => v.Length > longueur ? v[..longueur] : v;

    // Copie complète de l'élément, état en cours (modifications non enregistrées comprises), sous le n° donné.
    // ElementDevis.Clone (Devis2017) complété : n° de ligne et gâche de l'étape des lignes, indicateurs de calcul,
    // zones papier ajoutées depuis (S2c, S3c-1), support recopié (il est modifié en place par le choix du papier).
    public static ElementDevis Copier(ElementDevis source, int id)
    {
        var c = ElementDevis.Clone(source);
        c.Id = id;
        c.Designation = DesignationCopie(source.Designation);
        c.support = source.support?.Copie();
        c.TailleFondPerdu = source.TailleFondPerdu;
        c.FraisFixesMultiplies = source.FraisFixesMultiplies;
        c.PapierStocke = source.PapierStocke;
        c.DateAchat = source.DateAchat;
        c.Conditionnement = source.Conditionnement;
        c.TypeBascule = source.TypeBascule;       // lot S3c-7
        c.BordFeuille = source.BordFeuille;
        c.PrisePince = source.PrisePince;
        c.FinPression = source.FinPression;
        c.TexteLibre = CopierTexte(source.TexteLibre);
        CompleterLignes(source.LignesImpression, c.LignesImpression);
        if (source.EtapesProcess.Count != c.EtapesProcess.Count) throw new InvalidOperationException("Copie de l'élément : étapes différentes");
        for (var i = 0; i < source.EtapesProcess.Count; i++)
        {
            var rs = source.EtapesProcess[i].RubriquesChoisies;
            var rc = c.EtapesProcess[i].RubriquesChoisies;
            for (var j = 0; j < rs.Count; j++)
            {
                rc[j].ReponsesAdonner = rs[j].ReponsesAdonner;
                rc[j].DetailAConstituer = rs[j].DetailAConstituer;
                rc[j].ASupprimer = rs[j].ASupprimer;
                rc[j].AValoriser = rs[j].AValoriser;
                CompleterLignes(rs[j].LignesFabrication, rc[j].LignesFabrication);
            }
        }
        // Les setters (machine, quantité) ont levé les indicateurs : ceux de la source
        c.ImpressionAConstituer = source.ImpressionAConstituer;
        c.ImpressionAValoriser = source.ImpressionAValoriser;
        c.CadenceARecalculer = source.CadenceARecalculer;
        return c;
    }

    // Recette du 01/12 (Julien, Dennis) : copie liée. Jusqu'à l'enregistrement, chaque modification de l'élément d'origine
    // est reportée sur la copie : zones, papier, machine, outils, texte, rubriques, réponses et lignes. On compare l'origine
    // à son instantané du dernier report, champ par champ : seuls les champs changés sur l'origine sont recopiés (depuis une
    // nouvelle copie de l'origine), ce que la copie a de propre (sa désignation, ses autres saisies) est gardé. Rubriques,
    // réponses et lignes (impression comprise) forment un tout : reportées ensemble si l'une d'elles change.
    // La copie reste le même objet (les écrans et la session le gardent comme clé) : étapes et lignes reportées y sont
    // rattachées.
    private static readonly FieldInfo[] Champs = typeof(ElementDevis)
        .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        .Where(f => !typeof(Delegate).IsAssignableFrom(f.FieldType))   // abonnés de PropertyChanged gardés
        .ToArray();

    // Champ ou propriété automatique : « <Nom>k__BackingField » → Nom
    private static string Nom(FieldInfo f) => f.Name.StartsWith('<') ? f.Name[1..f.Name.IndexOf('>')] : f.Name;

    private static readonly HashSet<string> ChampsFabrication = new(StringComparer.Ordinal)
        { "EtapesProcess", "LignesImpression", "rubriqueImpression", "ImpressionAConstituer", "ImpressionAValoriser", "CadenceARecalculer" };
    private static readonly HashSet<string> ChampsPropres = new(StringComparer.Ordinal) { "Id", "devis", "Designation" };
    private const string Fabrication = "(fabrication)";

    // Valeur comparable d'un champ : formats, papier et texte par leur contenu, objets du paramétrage par leur identité
    private static string Valeur(object? v) => v switch
    {
        null => "∅",
        string t => t,
        IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        ValueType => v.ToString() ?? "",
        FormatFini ff => $"{ff.Largeur}x{ff.Hauteur}x{ff.Cote3}",
        FormatBase fb => $"{fb.Largeur}x{fb.Hauteur}x{fb.UniteHauteur}",
        SupportDevis sd => string.Join("|", sd.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(p => p.GetIndexParameters().Length == 0)
            .Select(p => { try { return Valeur(p.GetValue(sd) is SupportDevis ? null : p.GetValue(sd)); } catch (Exception) { return "?"; } })),
        IEnumerable<LigneTexteLibre> textes => string.Join("|", textes.Select(x => $"{x.Texte}{x.Gras}")),
        _ => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(v).ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    // Rubriques, réponses et lignes de l'élément (impression comprise)
    private static string SignatureFabrication(ElementDevis e)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append(Valeur(e.rubriqueImpression));
        foreach (var rub in e.EtapesProcess.SelectMany(x => x.RubriquesChoisies))
            sb.Append("|R").Append(rub.rubrique?.Id).Append(':').Append(string.Join(',', rub.Reponses));
        foreach (var l in MoteurDevis.Lignes(e))
            sb.Append("|L").Append(Valeur(l)).Append(l.GetTypeLigne()).Append(l.regle?.Id).Append(':').Append(l.Nombre).Append(',')
                .Append(l.TempsUnitaire).Append(',').Append(l.Cadence).Append(',').Append(l.Quantite).Append(',').Append(l.Diviseur)
                .Append(',').Append(l.Commentaire).Append(',').Append(l.Forcee);
        return sb.ToString();
    }

    // Instantané de l'élément d'origine (champ → valeur) : base de comparaison du report suivant
    public static IReadOnlyDictionary<string, string> Instantane(ElementDevis e)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var f in Champs)
        {
            var nom = Nom(f);
            if (!ChampsPropres.Contains(nom) && !ChampsFabrication.Contains(nom)) d[nom] = Valeur(f.GetValue(e));
        }
        d[Fabrication] = SignatureFabrication(e);
        return d;
    }

    // Report sur la copie des champs de l'origine changés depuis l'instantané ; Fabrication : rubriques et lignes reportées
    // (la session met alors à jour son suivi des lignes) ; Reporte : au moins un champ reporté
    public static (bool Reporte, bool Fabrication) Reporter(ElementDevis cible, ElementDevis source, IReadOnlyDictionary<string, string> avant)
    {
        var changes = Instantane(source).Where(x => !avant.TryGetValue(x.Key, out var v) || v != x.Value).Select(x => x.Key).ToHashSet();
        if (changes.Count == 0) return (false, false);
        var fabrication = changes.Contains(Fabrication);
        var copie = Copier(source, cible.Id);
        foreach (var f in Champs)
        {
            var nom = Nom(f);
            if (changes.Contains(nom) || fabrication && ChampsFabrication.Contains(nom)) f.SetValue(cible, f.GetValue(copie));
        }
        if (fabrication)
        {
            var elementEtape = typeof(EtapeProcess).GetProperty(nameof(EtapeProcess.element))!;
            foreach (var etape in cible.EtapesProcess) elementEtape.SetValue(etape, cible);
            var elementLigne = typeof(LigneFabrication).GetProperty(nameof(LigneFabrication.Element))!;
            foreach (var l in MoteurDevis.Lignes(cible)) elementLigne.SetValue(l, cible);
        }
        return (true, fabrication);
    }

    private static void CompleterLignes(List<LigneFabrication> source, List<LigneFabrication> copie)
    {
        if (source.Count != copie.Count) throw new InvalidOperationException("Copie de l'élément : ligne de fabrication de type inconnu");
        for (var i = 0; i < source.Count; i++)
        {
            copie[i].NumeroLigne = source[i].NumeroLigne;
            copie[i].GacheProgressive = source[i].GacheProgressive;
            copie[i].GacheEtape = source[i].GacheEtape;
            copie[i].GacheFixeApresEtape = source[i].GacheFixeApresEtape;
        }
    }

    public static List<LigneTexteLibre> CopierTexte(IEnumerable<LigneTexteLibre>? lignes) =>
        (lignes ?? []).Select(x => new LigneTexteLibre(x.NumeroLigne, x.Texte, x.Gras)).ToList();

    // Lignes à écrire (SPVAL42) : 74 caractères, de la première à la dernière ligne non vide, numérotées 1 à n
    public static List<LigneTexteLibre> Normaliser(IEnumerable<LigneTexteLibre>? lignes, int maximum)
    {
        var liste = (lignes ?? []).Take(maximum)
            .Select(x => new LigneTexteLibre(0, Tronquer((x.Texte ?? "").TrimEnd(), LongueurTexte), x.Gras)).ToList();
        while (liste.Count > 0 && liste[^1].Texte.Trim() == "") liste.RemoveAt(liste.Count - 1);
        for (var i = 0; i < liste.Count; i++) liste[i].NumeroLigne = i + 1;
        return liste;
    }

    public static bool TextesIdentiques(IEnumerable<LigneTexteLibre>? a, IEnumerable<LigneTexteLibre>? b, int maximum)
    {
        var x = Normaliser(a, maximum);
        var y = Normaliser(b, maximum);
        return x.Count == y.Count && x.Zip(y).All(t => t.First.Texte == t.Second.Texte && t.First.Gras == t.Second.Gras);
    }
}
