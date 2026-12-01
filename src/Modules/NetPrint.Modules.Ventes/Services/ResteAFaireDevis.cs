using System.Text.RegularExpressions;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Guide création de la saisie d'un devis (guide des nouveaux utilisateurs, 30/11) : les contrôles qui existent déjà
// (en-tête, éléments, livraison, récap, montants), rassemblés par étape dans l'ordre du devis et montrés AVANT
// l'enregistrement. Rien de nouveau n'est contrôlé ici : une étape est « à faire » quand un contrôle bloquant de la
// session la refuse, « à vérifier » pour un avertissement (norme du papier) ou un récap jamais ouvert.
// Retours de Dennis du 30/11 : le guide fait aussi passer le débutant par des POINTS à vérifier, cochés « vu » un par un :
// « O » (obligatoire) : renseigné et vu ; « N » : vu seulement (valeur facultative). Une valeur calculée (poses, format de
// tirage, gâche) suffit, mais doit être confirmée. Une étape est faite quand ses contrôles passent et que tous ses points
// sont vus ; la fenêtre du guide montre la première étape qui ne l'est pas. Chaque ligne désigne l'onglet et les zones de
// saisie à mettre en surbrillance (sélecteurs CSS ou libellés des zones de l'écran), retrouvées d'après le n° de message
// de DEV100 entre parenthèses pour les contrôles.
// =====================================================================
internal enum EtatEtape { Fait, AVerifier, AFaire }

// Zones de l'écran à mettre en surbrillance : sélecteurs CSS, ou libellés de zones (.champ-saisie > span)
internal sealed record ZonesGuide(IReadOnlyList<string> Selecteurs, IReadOnlyList<string> Libelles)
{
    public static readonly ZonesGuide Aucune = new([], []);
    public bool Vide => Selecteurs.Count == 0 && Libelles.Count == 0;
    // Zone de saisie de l'écran (pas les tableaux, comme les hypothèses automatiques, qui reprennent les mêmes colonnes)
    public static ZonesGuide Colonnes(params string[] colonnes) => new([.. colonnes.Select(c => $".champ-saisie [data-colonne='{c}']")], []);
    public static ZonesGuide Css(params string[] selecteurs) => new(selecteurs, []);
    public static ZonesGuide Zone(params string[] libelles) => new([], libelles);
}

// Ligne du guide : un contrôle refusé (Cle null : à corriger), ou un point à vérifier (Cle : clé de la case « vu »).
// Element : élément à ouvrir pour cette ligne, sinon celui de l'étape.
internal sealed record LigneGuide(string Texte, ZonesGuide Zones, ElementDevis? Element = null)
{
    public string? Cle { get; init; }
    public bool Obligatoire { get; init; }      // point « O » : doit être renseigné
    public bool Renseigne { get; init; } = true;
    public bool Vu { get; init; }

    public EtatEtape Etat => Cle is null || (Obligatoire && !Renseigne) ? EtatEtape.AFaire
        : Vu ? EtatEtape.Fait : EtatEtape.AVerifier;
}

internal sealed record EtapeDevis(string Onglet, string Titre, IReadOnlyList<LigneGuide> Lignes, ElementDevis? Element = null)
{
    public EtatEtape Etat => Lignes.Any(l => l.Etat == EtatEtape.AFaire) ? EtatEtape.AFaire
        : Lignes.Any(l => l.Etat == EtatEtape.AVerifier) ? EtatEtape.AVerifier : EtatEtape.Fait;
}

internal static partial class ResteAFaireDevis
{
    public const string OngletEntete = "entete", OngletElements = "elements", OngletFabrication = "fabrication",
        OngletLivraison = "livraison", OngletRecap = "recap";
    public const int Faconnage = 32;

    public static IReadOnlyList<EtapeDevis> Etapes(SessionSaisieDevis s, bool recapConsulte, IReadOnlySet<string>? vus = null)
    {
        vus ??= new HashSet<string>();
        LigneGuide Point(string cle, string texte, ZonesGuide zones, bool obligatoire, bool renseigne = true, ElementDevis? e = null) =>
            new(texte, zones, e) { Cle = cle, Obligatoire = obligatoire, Renseigne = renseigne, Vu = vus.Contains(cle) };

        var etapes = new List<EtapeDevis>
        {
            new(OngletEntete, "Client, produit et quantité",
            [
                .. s.ErreursEntete.Select(m => new LigneGuide(m, ZonesEntete(m))),
                .. s.ErreursHypotheses.Select(m => new LigneGuide($"Hypothèses automatiques : {m}", ZonesGuide.Css(".hypotheses-auto"))),
                Point("entete.date", "Date de la demande (facultative)", ZonesGuide.Zone("Date de la demande"), obligatoire: false),
                Point("entete.etude", "N° d'étude (facultatif)", ZonesGuide.Colonnes("D5000F.DEETUD"), obligatoire: false),
            ]),
        };

        var elements = s.Devis.Elements.Where(x => x.Id < 31).OrderBy(x => x.Id).ToList();
        foreach (var e in elements)
        {
            var c = $"element{e.Id}.";
            var lignes = new List<LigneGuide>();
            if (s.PapierManquant(e)) lignes.Add(new("Papier à choisir (code, papier non codé ou « Sans papier »)", ZonesGuide.Css(".papier-element")));
            if (s.ErreurImpression(e) is { } impression) lignes.Add(new(impression, ZonesGuide.Zone("Machine")));
            if (s.AvertissementNorme(e) is { } norme) lignes.Add(Point(c + "norme", $"Papier : {norme}", ZonesGuide.Css(".papier-element"), obligatoire: false));
            lignes.Add(Point(c + "poses", "Poses (0 = calculées par l'imposition)", ZonesGuide.Colonnes("D60001.DDPOSE"), obligatoire: true));
            lignes.Add(Point(c + "machine", "Machine d'impression (facultative)", ZonesGuide.Zone("Machine"), obligatoire: false));
            if (!e.SansImpression)
            {
                lignes.Add(Point(c + "recto", "Couleurs recto (obligatoires pour un élément imprimé)", ZonesGuide.Colonnes("D60001.DDCRO"),
                    obligatoire: true, renseigne: e.CouleursRecto > 0));
                lignes.Add(Point(c + "verso", "Couleurs verso", ZonesGuide.Colonnes("D60001.DDCVO"), obligatoire: true));
            }
            lignes.Add(Point(c + "tirage", "Format de tirage (0 × 0 = calculé par l'imposition)", ZonesGuide.Colonnes("D60001.DDLRFT", "D60001.DDHAFT"), obligatoire: true));
            lignes.Add(Point(c + "gache", "Gâche variable (0 = taux du devis)", ZonesGuide.Colonnes("D60001.DDGACV"), obligatoire: true));
            if (s.Devis.typeProduit?.AfficheElementsIdentiques != false)
                lignes.Add(Point(c + "identiques", "Éléments identiques (facultatif)", ZonesGuide.Colonnes("D60001.DDIDEM"), obligatoire: false));
            lignes.Add(Point(c + "forme", "N° d'outil ou de forme (facultatif)", ZonesGuide.Colonnes("D6001C.DDNOUT"), obligatoire: false));
            etapes.Add(new(OngletElements, NomElement(e), lignes, e));
        }

        // Fabrication : rubriques et réponses de chaque élément, puis la règle « au moins une ligne valorisée » (13/11)
        var fabrication = new List<LigneGuide>();
        foreach (var e in elements)
        {
            fabrication.AddRange(ReponsesRefusees(s, e));
            fabrication.Add(Point($"element{e.Id}.rubriques", $"{NomElement(e)} : vérifier les rubriques et répondre aux questions",
                ZonesGuide.Aucune, obligatoire: true, e: e));
        }
        if (s.ErreursElements.Contains(SessionSaisieDevis.ElementCompleteManquant)) fabrication.AddRange(LignesSansValeur(s));
        etapes.Add(new(OngletFabrication, "Lignes de fabrication", fabrication, elements.FirstOrDefault()));

        // Façonnage (élément 32) : emballage par, rubriques et réponses
        if (s.Elements.FirstOrDefault(x => x.Id == Faconnage) is { } f)
            etapes.Add(new(OngletFabrication, "Façonnage",
            [
                Point("faconnage.emballage", "Emballage par (exemplaires par carton)", ZonesGuide.Colonnes("D5000F.DEEMBP"),
                    obligatoire: true, renseigne: s.Devis.EmballagePar > 0, e: f),
                .. ReponsesRefusees(s, f),
                Point("faconnage.rubriques", "Vérifier les rubriques et répondre aux questions", ZonesGuide.Aucune, obligatoire: true, e: f),
            ], f));

        etapes.Add(new(OngletLivraison, "Livraison", [.. s.ErreursLivraison.Select(m => new LigneGuide(m, ZonesLivraison(m)))]));

        List<LigneGuide> recap = [.. s.ErreursRecap.Select(m => new LigneGuide(m, ZonesRecap(m))),
                                  .. s.ErreursMontants.Select(m => new LigneGuide(m, ZonesGuide.Aucune))];
        if (s.Resultat.Pied is not { MethodePortee: true })
            recap.Add(new("Méthode de calcul non encore portée : enregistrement impossible", ZonesGuide.Aucune));
        if (recap.Count == 0 && !recapConsulte)
            recap.Add(Point("recap", "Ouvrez le récap pour vérifier le prix avant d'enregistrer", ZonesGuide.Aucune, obligatoire: false));
        etapes.Add(new(OngletRecap, "Prix et unité de vente", recap));
        return etapes;
    }

    private static string NomElement(ElementDevis e) =>
        e.Id == Faconnage ? "Façonnage"
        : string.IsNullOrWhiteSpace(e.Designation) ? $"Élément {e.Id}" : $"Élément {e.Id} · {e.Designation.Trim()}";

    // Réponses des rubriques refusées par le contrôle du questionnaire (DEV10007 : obligatoire, bornes, matière, valeurs)
    internal static IEnumerable<LigneGuide> ReponsesRefusees(SessionSaisieDevis s, ElementDevis e)
    {
        foreach (var rubc in e.EtapesProcess.SelectMany(x => x.RubriquesChoisies).Where(x => x.rubrique is not null))
        {
            for (var i = 0; i < 5; i++)
            {
                var valeur = rubc.Reponses is { } r && i < r.Length ? r[i] : 0;
                if (s.ControlerReponse(rubc.rubrique, i, valeur) is { } message)
                    yield return new($"{NomElement(e)} · rubrique {rubc.rubrique.Id} {(rubc.rubrique.Nom ?? "").Trim()} : {message}", ZonesGuide.Aucune, e);
            }
        }
    }

    // Règle « au moins une ligne valorisée » (13/11) non respectée : le cas de chaque élément, pour dire quoi faire ;
    // une ligne à 0 désigne la colonne Valeur des lignes à 0 de l'onglet Fabrication (td.valeur-nulle)
    internal static IReadOnlyList<LigneGuide> LignesSansValeur(SessionSaisieDevis s)
    {
        var lignes = new List<LigneGuide>();
        foreach (var e in s.Devis.Elements.Where(x => x.Id < 31).OrderBy(x => x.Id))
        {
            var nombre = MoteurDevis.Lignes(e).Count();
            lignes.Add(nombre == 0
                ? new($"{NomElement(e)} : aucune ligne de fabrication : choisissez ses rubriques et répondez à leurs questions", ZonesGuide.Aucune, e)
                : new($"{NomElement(e)} : {nombre} ligne(s), mais de valeur 0,00 : vérifiez le prix (matière sans prix ?) et les réponses",
                    ZonesGuide.Css("td.valeur-nulle"), e));
        }
        return lignes.Count > 0 ? lignes
            : [new("Au moins un élément doit avoir une ligne valorisée : rubriques et réponses de l'élément", ZonesGuide.Aucune)];
    }

    // Étape montrée par la fenêtre du guide : la première qui n'est pas faite, dans l'ordre du devis (null : devis complet)
    public static EtapeDevis? EtapeEnCours(IReadOnlyList<EtapeDevis> etapes) => etapes.FirstOrDefault(x => x.Etat != EtatEtape.Fait);

    // N° de message de DEV100 en fin de texte : « Quantité devisée obligatoire (528) » → 528
    [GeneratedRegex(@"\((\d{1,4})\)\s*$")]
    private static partial Regex NumeroMessage();

    internal static string? Numero(string message) => NumeroMessage().Match(message) is { Success: true } m ? m.Groups[1].Value : null;

    // Contrôles de l'en-tête (EnteteDevis.Controler) → zones de l'onglet En-tête (et quantité du bandeau de prix)
    internal static ZonesGuide ZonesEntete(string message) => Numero(message) switch
    {
        "528" => ZonesGuide.Css(".prix-quantite"),
        "1005" => ZonesGuide.Colonnes("D5000F.DEDES1"),
        "60" => ZonesGuide.Zone("Quantité juste"),
        "2500" => ZonesGuide.Colonnes("D5000F.DEETUD"),
        "2" => ZonesGuide.Zone("Date de la demande"),
        "2405" => ZonesGuide.Zone("Norme"),
        "535" or "1085" => ZonesGuide.Zone("Représentant"),
        "520" => ZonesGuide.Zone("Fabricant"),
        "525" => ZonesGuide.Colonnes("D5000F.DELRFF"),
        "526" => ZonesGuide.Colonnes("D5000F.DEHAFF"),
        "527" => ZonesGuide.Zone("Hauteur exprimée en"),
        "570" or "571" => ZonesGuide.Colonnes("D5000F.DELRFA", "D5000F.DEHAFA"),
        "52" => ZonesGuide.Colonnes("D5000F.DETXGA"),
        "541" => ZonesGuide.Colonnes("D5000F.DENCAH"),
        "530" => ZonesGuide.Zone("Exemplaire ou pli"),
        "531" => ZonesGuide.Colonnes("D5000F.DEPLI"),
        "1559" => ZonesGuide.Colonnes("D5000F.DELIPC"),
        "543" => ZonesGuide.Zone("CAROLL gauche (O/N)"),
        "546" => ZonesGuide.Zone("CAROLL droite (O/N)"),
        "071" => ZonesGuide.Zone("Sens d'enroulement"),
        "0007" => ZonesGuide.Zone("Adresse d'offre de prix"),
        "1450" => ZonesGuide.Zone("Enseigne"),
        null when message.Contains("représentant", StringComparison.OrdinalIgnoreCase) => ZonesGuide.Zone("Représentant"),
        _ => ZonesGuide.Aucune,
    };

    // Contrôles de la livraison (ErreursLivraison) → zones de l'onglet Livraison
    internal static ZonesGuide ZonesLivraison(string message) => Numero(message) switch
    {
        "551" => ZonesGuide.Zone("Enlèvement / à livrer"),
        "552" => ZonesGuide.Zone("Port"),
        "1032" => ZonesGuide.Zone("Transporteur"),
        "553" => ZonesGuide.Colonnes("D5000F.DELIEU"),
        "575" or "62" => ZonesGuide.Zone("Adresse"),
        "556" => ZonesGuide.Colonnes("D5000F.DEFRAC"),
        "603" => ZonesGuide.Colonnes("D5000F.DEMOIS"),
        "574" => ZonesGuide.Colonnes("D5000F.DEOPT2"),
        "1077" or "1276" or "573" or "572" => ZonesGuide.Css(".tableau-livraisons"),
        _ => ZonesGuide.Aucune,
    };

    // Contrôles du récap (RecapDevis.Controler) → zones de l'onglet Récap
    internal static ZonesGuide ZonesRecap(string message) => Numero(message) switch
    {
        "746" => ZonesGuide.Zone("Unité de vente"),
        null when message.Contains("PV remis", StringComparison.Ordinal) => ZonesGuide.Colonnes("D5000F.DEPVR", "D5000F.DEPVRM"),
        _ => ZonesGuide.Aucune,
    };
}
