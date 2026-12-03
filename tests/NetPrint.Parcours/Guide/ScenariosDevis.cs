namespace NetPrint.Parcours.Guide;

// Scénarios de création de devis du guide utilisateur (02/12) : valeurs reprises d'un devis réel récent et chiffré de la
// société (référence indiquée), saisies comme le ferait un commercial, à partir d'un devis vierge.
// Rubriques : « code:réponse1,réponse2,… » séparées par des espaces (réponses DDRES1 à DDRES5 du devis de référence)
public sealed record ElementScenario(
    string Designation, string Machine, int Recto, int Verso, int Poses, int Papier, string Rubriques,
    int Identiques = 0, int TirageLargeur = 0, int TirageHauteur = 0, int GacheFixe = 0);

public sealed record ScenarioDevis(
    string Nom, string Titre, string Introduction, string Reference,
    string Societe, string General, string Client, string Categorie, string SousCategorie,
    string Designation, int Quantite, decimal Largeur, decimal Hauteur, decimal Cote3, int Gache, int EmballagePar,
    ElementScenario[] Elements, string RubriquesFaconnage);

public static class ScenariosDevis
{
    // Société 8 (étuis pliants) : devis 35383/0/1 du 11/2026, ETUI … 20 000 ex, un élément sur la KBA (103), 1 couleur
    public static readonly ScenarioDevis Etui = new(
        "devis-creer-etui", "Créer un devis d'étuis (société 8)",
        "Un étui pliant à pattes alternées, imprimé en une couleur sur une feuille de carton : un seul élément, des "
        + "rubriques d'impression et de découpe, puis le façonnage (pliage-collage).",
        "devis 35383/0/1 de la société 8",
        "8", "411100", "20", "01", "12",
        "GUIDE ETUI 50 ML", 20000, 51.5m, 36m, 134m, 4, 300,
        [new("ETUI", "103", 1, 0, 12, 3557, "10:2 20:5 26:1,134,1 31 38 56:30 77:0,1,0,4000 78:0,0,128,1 90:12,1", Identiques: 1, TirageLargeur: 650, TirageHauteur: 940, GacheFixe: 900)],
        "35:20");

    // Société 22 (étiquettes adhésives) : devis 90072/0/1 du 11/2026, ET ADH … 15 000 ex, étiquette (132, 4 couleurs) et
    // contre-étiquette (211)
    public static readonly ScenarioDevis Etiquette = new(
        "devis-creer-etiquette", "Créer un devis d'étiquettes adhésives (société 22)",
        "Une étiquette de vin adhésive en quatre couleurs et sa contre-étiquette : deux éléments imprimés sur le même "
        + "papier adhésif, puis le façonnage (mise en rouleaux).",
        "devis 90072/0/1 de la société 22",
        "22", "411022", "71625", "01", "01",
        "GUIDE ET ADH CHATEAU", 15000, 120m, 90m, 0m, 20, 2000,
        [
            new("ETIQUETTE", "132", 4, 0, 16, 1681, "1092:0,1 1101:1 1104 1159", Identiques: 1, TirageLargeur: 244, TirageHauteur: 744, GacheFixe: 240),
            new("CONTRE-ETIQUETTE", "211", 0, 0, 4, 1681, "1094:25,2,2 1096:25,1 1158:41,0,0,1,1", Identiques: 1, TirageLargeur: 244, TirageHauteur: 186),
        ],
        "1153:3,2,6000,9000 1156:100");

    // Société 29 (coffrets) : devis 7489/0/1 du 11/2026, boîte à couvercle 1 100 ex : cartons et papiers d'habillage
    // (machine FEU : coupe à la feuille, sans impression), quatre éléments principaux sur les huit du devis réel
    public static readonly ScenarioDevis Coffret = new(
        "devis-creer-coffret", "Créer un devis de coffret (société 29)",
        "Une boîte à couvercle : un carton pour le fond, un pour le couvercle, et les papiers qui les habillent. Chaque "
        + "partie est un élément, coupé à la feuille (sans impression) ; le façonnage regroupe l'assemblage.",
        "devis 7489/0/1 de la société 29",
        "29", "411029", "1", "01", "01",
        "GUIDE BOITE A COUVERCLE", 1100, 560m, 460m, 280m, 10, 1,
        [
            new("CARTON FOND", "FEU", 0, 0, 1, 812, "167:1,0.5,300 169:1,1,3000 170:1,1,3000 269:1,0.5,300", Identiques: 2, TirageLargeur: 580, TirageHauteur: 1140, GacheFixe: 40),
            new("CARTON COUVERCLE", "FEU", 0, 0, 1, 167, "169:1,1,3000 269:1,0.5,1000", Identiques: 1, TirageLargeur: 694, TirageHauteur: 596, GacheFixe: 20),
            new("PAPIER DESSOUS FOND", "FEU", 0, 0, 1, 16, "179:3", Identiques: 1, TirageLargeur: 553, TirageHauteur: 455),
            new("PAPIER COUVERCLE", "FEU", 0, 0, 1, 16, "167:1,0.5,1000 169:1,1,3000 173:1,1,1,1000 176:645,500,1761,1 179:2", Identiques: 1, TirageLargeur: 598, TirageHauteur: 699, GacheFixe: 70),
        ],
        "210:722,11,679 227:1,20,1,30 228:1,60,1,100 230:1,150");

    public static readonly ScenarioDevis[] Tous = [Etui, Etiquette, Coffret];

    // « 77:0,1,0,4000 31 » → {77: [0, 1, 0, 4000], 31: []}
    public static Dictionary<int, decimal[]> Lire(string rubriques) =>
        rubriques.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(r => r.Split(':')).ToDictionary(
            r => int.Parse(r[0]),
            r => r.Length > 1 ? r[1].Split(',').Select(v => decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray() : []);
}
