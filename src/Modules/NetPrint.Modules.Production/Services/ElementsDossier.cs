using NetPrint.Modules.Production.Contrats;
using NetPrint.Modules.Production.Donnees;
using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Noyau.Tiers;
using NetPrint.Socle;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Production.Services;

// =====================================================================
// Éléments d'un dossier de fabrication (DOS520, lot P3a) : papier, sorte, grammage, coloris, formats, machine, poses,
// couleurs, gâches de chaque élément ; ajout, modification, suppression ; recalcul des tours, mètres et quantité de papier en
// unité de stock (CALNTR, RecalculElements : tours arrondis à la feuille supérieure, comme DOS520).
//   - Contrôles (tronc commun de SPCTR4) : élément renseigné (sorte ou machine), sorte (AA00081 « SP »), sous-sorte de la sorte
//     (AE0004), papier codé (B7000F), coloris du papier (AA00081 « KL »), machine (C800F).
//   - Enregistrement (SPVAL) : feuille ou bobine d'après la hauteur du papier, unité de stock du papier (sinon feuilles UN ou
//     mètres ML), papier à commander / réserver si la provenance est S ou N (et pas déjà commandé / réservé).
//   - Dossier soldé : en lecture seule (DOS0048). Droits : modification de DOS500C (AOPT03), DOS520 n'en a pas en propre.
//   - Imposition (lot P3b, SPMACH / SPIMPF / SPIMPC / SPRCPA, mêmes sous-programmes que DEV100) : par le moteur du devis
//     (IImpositionElements de Ventes.Contrats), pour un élément nouveau ou dont une zone lue par l'imposition a changé depuis
//     le dernier enregistrement : format de tirage et contraintes de la machine, format ouvert (type de pli), poses, papier le
//     plus adéquat de la sorte si le code papier est vide, refente. Faite à l'enregistrement (refus par élément) et à la demande
//     (bouton « Calculer l'imposition »).
//   - Outils (lot P3c, AB003C) : outil de l'élément contrôlé selon le type de produit (AA0002.TPOPT1, 10e car.) : « 1 » outil
//     de FOU001P (9059) utilisable sur la machine si l'outil a des machines (FOU005P, 9060), « 2 » forme de découpe de FDD010
//     (999999 : sans forme) ; outils supplémentaires 1 et 2 contrôlés dans FOU001P / FOU005P (SPINFS). ÉCART (David, 14/11) :
//     avec une forme de découpe (contrôle « 2 », forme autre que 999999), un élément n'a qu'une forme : outils supplémentaires
//     refusés (9061 ; DOS520 les acceptait), sauf ceux déjà enregistrés et inchangés. Libellés des
//     couleurs recto (2 × 40) et verso (2 × 20) d'AB0031 (les codes couleur 'CO' ne sont utilisés par aucune société).
//     Bandes caroll, frais fixes multipliés et verso identique au recto : jamais renseignés, non repris. Seuls les outils
//     nouveaux ou modifiés (ou dont la machine a changé) sont contrôlés : un outil ancien devenu incohérent ne bloque pas
//     l'enregistrement d'un autre élément.
//   - Alignement du 01/12 sur la saisie du devis (David) : contrôles de SPCTR4 repris sur les éléments nouveaux ou modifiés
//     (ControlerSpctr4 : machine 56, papier 990, sans papier « * » 36 / 58, grammage 36, provenance 566, fiche du papier codé
//     1663 / 1740, couleurs basculées 13 / 1666 ; SPMACH dans l'imposition partagée ; norme 2406 en avertissement) ; nouvel
//     élément vide ignoré (LNRENS) ; ÉCART comme le devis : le dernier élément d'un dossier ne se supprime pas.
//   - ÉCART : les n° d'élément gardés ne changent plus (DOS520 supprimait tout et renumérotait, ce qui cassait les liens des
//     autres programmes vers un n° d'élément) ; un nouvel élément prend le n° suivant le plus grand restant. Poids détaillé
//     (DOS52009), machines possibles et plan d'imposition (P3d) et stock (P6) viendront ensuite.
// =====================================================================
public interface IElementsDossier
{
    Task<ElementsDossierLus?> LireAsync(int numero, string cle, CancellationToken ct = default);

    // SaisieElementsInvalideException : erreurs par élément ; RegleMetierException : droits, dossier soldé, modification concurrente.
    // Rend les avertissements non bloquants (papier hors de la norme du dossier, 2406)
    Task<IReadOnlyList<string>> EnregistrerAsync(int numero, string cle, IReadOnlyList<ElementSaisi> elements, string empreinte, CancellationToken ct = default);

    // Papier des éléments à réserver / commander après l'enregistrement (DOS520 R12, fenêtre DOS52006) : rien si STO005.PSOPT3 = O
    Task<PapierATraiter> PapierATraiterAsync(int numero, string cle, CancellationToken ct = default);

    // Imposition de l'élément saisi (sans enregistrer), refaite même si rien n'a changé : zones calculées reportées, message si
    // l'imposition est refusée ; l'enregistrement ne la refait pas tant que ses zones ne changent plus
    Task<ImpositionCalculee> ImposerAsync(int numero, string cle, ElementSaisi element, CancellationToken ct = default);
}

public sealed record ElementsDossierLus(
    int Numero, string Cle, TypeDossier Type, string Designation, long Quantite, string MachinePrincipale, bool Solde, bool Modifiable,
    IReadOnlyList<ElementSaisi> Elements, string Empreinte, ProduitImpose? Produit = null, string ControleOutil = "", string Norme = "",
    PresentationElements? Presentation = null, string Client = "");

public sealed record ImpositionCalculee(ElementSaisi Element, string? Erreur, bool Refaite);

// Élément saisi ; Ligne = 0 pour un nouvel élément. Zones calculées (tours, mètres, quantité) en lecture seule.
public sealed class ElementSaisi
{
    public int Ligne { get; set; }
    public string Designation { get; set; } = "";
    public string Sorte { get; set; } = "";
    public string SousSorte { get; set; } = "";
    public int? Papier { get; set; }                 // 999999 : papier non codé
    public int? Grammage { get; set; }
    public string Coloris { get; set; } = "";
    public string Provenance { get; set; } = "";
    public int? Fournisseur { get; set; }
    public decimal? LargeurFini { get; set; }
    public decimal? HauteurFini { get; set; }
    public decimal? LargeurOuvert { get; set; }
    public decimal? HauteurOuvert { get; set; }
    public int? LargeurTirage { get; set; }
    public int? HauteurTirage { get; set; }
    public int? LargeurPapier { get; set; }
    public int? HauteurPapier { get; set; }
    public string Machine { get; set; } = "";
    public int? Poses { get; set; }
    public int? Idem { get; set; }
    public int? Pages { get; set; }
    public string Pli { get; set; } = "";
    public int? CouleursRecto { get; set; }
    public int? CouleursVerso { get; set; }
    public int? GacheVariable { get; set; }          // % (sinon celle du dossier)
    public int? GacheFixe { get; set; }              // tours
    public int? NbFeuilles { get; set; }             // feuilles au format de tirage dans le papier
    public long? QuantiteElement { get; set; }       // sinon celle du dossier
    public int? Plaques { get; set; }                // AB003B

    // Zones de l'imposition (P3b)
    public string Bck { get; set; } = "";            // blanc / couleur / carbone
    public decimal? Cote3Fini { get; set; }
    public int? CouleursBascule { get; set; }
    public int? PlaquesDifferentes { get; set; }
    public int? CouleursDifferentes { get; set; }
    public string FondPerdu { get; set; } = "N";     // O / N
    public decimal? TailleFondPerdu { get; set; }
    public string Depassant { get; set; } = "";      // D / G / blanc
    public decimal? TailleDepassant { get; set; }
    public int? PosesLargeur { get; set; }
    public int? PosesHauteur { get; set; }
    public string TypeBascule { get; set; } = "";    // 1 / 2
    public string SensPoses { get; set; } = "";      // L / H
    public int? BordFeuille { get; set; }
    public int? PrisePince { get; set; }
    public int? FinPression { get; set; }
    // Outils (AB003C) et libellés des couleurs d'impression (AB0031), lot P3c
    public int? Outil { get; set; }
    public int? OutilSupplementaire1 { get; set; }
    public int? OutilSupplementaire2 { get; set; }
    public string CouleursRecto1 { get; set; } = "";
    public string CouleursRecto2 { get; set; } = "";
    public string CouleursVerso1 { get; set; } = "";
    public string CouleursVerso2 { get; set; } = "";

    // Poids détaillé (DOS52009), calculé à la lecture d'un élément enregistré
    public RecalculElements.DetailPoids? Poids { get; set; }

    // Zones de la dernière imposition faite par le bouton (l'enregistrement ne la refait pas si elles n'ont pas changé)
    public string? Impose { get; set; }

    // Calculé à l'enregistrement
    public decimal Tours { get; set; }
    public decimal Metres { get; set; }
    public decimal QuantitePapier { get; set; }
    public string Unite { get; set; } = "";
    public string FeuilleOuBobine { get; set; } = "";

    public ElementSaisi Copier() => (ElementSaisi)MemberwiseClone();

    public string Libelle => Ligne > 0 ? $"Élément {Ligne}" : "Nouvel élément";
}

public sealed record ErreurElement(int Index, string Zone, string Message);

public sealed class SaisieElementsInvalideException(IReadOnlyList<ErreurElement> erreurs)
    : Exception(string.Join(" ", erreurs.Select(e => e.Message)))
{
    public IReadOnlyList<ErreurElement> Erreurs { get; } = erreurs;
}

// Existence des références d'un élément (une lecture par code renseigné)
// Outils : 0 correct, 9059 inconnu, 9060 non utilisable sur la machine de l'élément, 9061 outil supplémentaire avec une forme
// Fiche : papier codé lu dans B7000F ; norme de la sous-sorte (AE0004.TNORM), ignorée si TIGNOR = O
internal sealed record ReferencesElement(bool SorteExiste, bool SousSorteExiste, bool PapierExiste, bool ColorisExiste, bool MachineExiste,
    int Outil = 0, int OutilSupplementaire1 = 0, int OutilSupplementaire2 = 0)
{
    public FichePapier? Fiche { get; init; }
    public string NormeSousSorte { get; init; } = "";
    public bool IgnorerNorme { get; init; } = true;
}

// Zones de la fiche d'un papier codé (B7000F) : FSORTE, FSSORT, FGRAMM, FCOLOR, FLAIZE, FHAUT
internal sealed record FichePapier(string Sorte, string SousSorte, int Grammage, string Coloris, int Laize, int Hauteur);

// Éléments dont le papier (provenance S ou N) est encore à réserver (F3WRES = O) ou à commander (F3WCDE = O)
public sealed record PapierATraiter(int AReserver, int ACommander)
{
    public bool Rien => AReserver == 0 && ACommander == 0;
}

internal sealed class ElementsDossierService(ElementsDossierDb2 donnees, SaisieEnteteDossierDb2 droits, ITiers tiers, IUtilisateurCourant utilisateur,
    IImpositionElements imposition) : IElementsDossier
{
    public const int MaximumElements = 30;   // IDESCR OCCURS(30)
    public const int PapierNonCode = 999999;

    public async Task<ElementsDossierLus?> LireAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lus = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct);
        if (lus is null) return null;
        var modifiable = !lus.Solde && await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct);
        var presentation = lus.Produit is null ? null : await imposition.PresentationAsync(lus.Produit, ct);
        return lus with { Modifiable = modifiable, Empreinte = Empreinte(lus.Elements), Presentation = presentation };
    }

    public async Task<IReadOnlyList<string>> EnregistrerAsync(int numero, string cle, IReadOnlyList<ElementSaisi> elements, string empreinte,
        CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        if (!await droits.PermisAsync(u.Profil, SaisieEnteteDossierService.ProgrammeDroits, 2, ct))
            throw new RegleMetierException("Vous n'êtes pas autorisé à modifier les dossiers de fabrication.");
        if (elements.Count > MaximumElements) throw new RegleMetierException($"Un dossier a au plus {MaximumElements} éléments.");
        var saisis = elements.Select(Normaliser).ToList();
        var representant = await tiers.RepresentantImposeAsync(ct);
        var lus = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), representant, ct)
                  ?? throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus ou ne vous est pas accessible.");
        // ÉCART (comme la saisie du devis, demandé le 01/12) : DOS520 laissait supprimer tous les éléments ; un dossier encore sans
        // élément (dossier sans source, lot P2f) reste enregistrable
        if (lus.Elements.Count > 0 && saisis.All(Vierge))
            throw new RegleMetierException("Un dossier garde au moins un élément : on ne supprime pas le dernier.");
        var verifies = await donnees.VerifierAsync(u.Societe, saisis, lus.ControleOutil, ct);
        var modifies = Modifies(saisis, lus.Elements);
        for (var i = 0; i < saisis.Count; i++)
            if (modifies[i]) saisis[i] = Completer(saisis[i], verifies[i].Fiche);
        var refs = OutilsInchanges(saisis, FormeSansSupplementaires(saisis, verifies, lus.ControleOutil), lus.Elements);
        var erreurs = Controler(saisis, refs, modifies);
        if (erreurs.Count > 0) throw new SaisieElementsInvalideException(erreurs);

        // Imposition des éléments nouveaux ou modifiés (sauf ceux déjà imposés par le bouton, sans changement depuis)
        for (var i = 0; i < saisis.Count; i++)
        {
            if (Vierge(saisis[i])) continue;
            if (saisis[i].Impose is { } fait && fait == Signature(saisis[i])) continue;
            var r = await ImposerAsync(lus, saisis[i], false, ct);
            saisis[i] = r.Element;
            if (r.Erreur is { } m) erreurs.Add(new ErreurElement(i, "Imposition", m));
        }
        if (erreurs.Count > 0) throw new SaisieElementsInvalideException(erreurs);
        // Élément nouveau laissé vide : non enregistré, comme une ligne non renseignée de DOS520 (LNRENS)
        await donnees.EnregistrerAsync(u.Societe, u.Profil, numero, UrlsProduction.CleLue(cle), [.. saisis.Where(x => !Vierge(x))], empreinte,
            Empreinte, representant, ct);
        return Avertissements(saisis, refs, modifies, lus.Norme);
    }

    // Élément nouveau sans papier, sorte, machine ni désignation : ignoré (SPCTR4 l. 2967-2973, LNRENS)
    internal static bool Vierge(ElementSaisi e) =>
        e.Ligne == 0 && e.Papier is not > 0 && e.Sorte == "" && e.Machine == "" && e.Designation == "";

    // Éléments nouveaux ou dont une zone saisie a changé depuis la lecture : seuls ceux-là passent les contrôles repris de SPCTR4
    // le 01/12 (machine, papier, grammage, provenance, couleurs basculées, fiche du papier, norme) ; un élément ancien inchangé,
    // créé par l'ouverture d'un OF ou une copie, ne bloque pas l'enregistrement des autres
    internal static IReadOnlyList<bool> Modifies(IReadOnlyList<ElementSaisi> saisis, IReadOnlyList<ElementSaisi> enregistres)
    {
        var lus = enregistres.ToDictionary(x => x.Ligne, x => Empreinte([Normaliser(x)]));
        return [.. saisis.Select(e => e.Ligne == 0 || !lus.TryGetValue(e.Ligne, out var avant) || avant != Empreinte([e]))];
    }

    // Papier codé : sorte, sous-sorte, grammage, coloris et format repris de sa fiche quand l'élément ne les donne pas (SPCTR4
    // l. 2998-3020) ; sans papier (sorte « * ») : pas de code papier ni de provenance (l. 3176-3196)
    internal static ElementSaisi Completer(ElementSaisi saisi, FichePapier? fiche)
    {
        var e = saisi.Copier();
        if (e.Sorte == "*")
        {
            (e.Papier, e.Provenance) = (null, "");
            return e;
        }
        if (fiche is null) return e;
        if (e.Sorte == "") e.Sorte = fiche.Sorte;
        if (e.SousSorte == "") e.SousSorte = fiche.SousSorte;
        if (e.Grammage is not > 0 && fiche.Grammage > 0) e.Grammage = fiche.Grammage;
        if (e.Coloris == "") e.Coloris = fiche.Coloris;
        if (e.LargeurPapier is not > 0 && e.HauteurPapier is not > 0)
            (e.LargeurPapier, e.HauteurPapier) = (fiche.Laize > 0 ? fiche.Laize : null, fiche.Hauteur > 0 ? fiche.Hauteur : null);
        e.FeuilleOuBobine = e.HauteurPapier is > 0 ? "F" : "B";
        return e;
    }

    // Papier hors de la norme du dossier (CCNORM) : avertissement 2406 de DOS520 (affiché une fois, la validation suivante passe),
    // sauf sous-sorte « ignorer la norme » (TIGNOR = O), comme le 2407 de la saisie du devis
    internal static IReadOnlyList<string> Avertissements(IReadOnlyList<ElementSaisi> saisis, IReadOnlyList<ReferencesElement> refs,
        IReadOnlyList<bool> modifies, string normeDossier)
    {
        var norme = (normeDossier ?? "").Trim();
        if (norme == "") return [];
        return [.. saisis.Select((e, i) => (e, i))
            .Where(x => modifies[x.i] && !Vierge(x.e) && !refs[x.i].IgnorerNorme && refs[x.i].NormeSousSorte.Trim() != norme)
            .Select(x => $"{NomElement(x.e)} : le papier n'est pas à la norme du dossier ({norme}) (2406)")];
    }

    private static string NomElement(ElementSaisi e) => e.Ligne > 0 ? $"élément {e.Ligne}" : "nouvel élément";

    public async Task<PapierATraiter> PapierATraiterAsync(int numero, string cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        return await donnees.PapierATraiterAsync(u.Societe, numero, UrlsProduction.CleLue(cle), ct);
    }

    public async Task<ImpositionCalculee> ImposerAsync(int numero, string cle, ElementSaisi element, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var lus = await donnees.LireAsync(u.Societe, numero, UrlsProduction.CleLue(cle), await tiers.RepresentantImposeAsync(ct), ct)
                  ?? throw new RegleMetierException($"Le dossier {numero:00000}/{cle} n'existe plus ou ne vous est pas accessible.");
        var verifie = (await donnees.VerifierAsync(u.Societe, [Normaliser(element)], lus.ControleOutil, ct))[0];
        var e = Completer(Normaliser(element), verifie.Fiche);
        // Les outils ne servent pas à l'imposition : leurs erreurs attendront l'enregistrement
        var erreurs = Controler([e], [verifie]).Where(x => !x.Zone.StartsWith("Outil")).ToList();
        if (erreurs.Count > 0) return new ImpositionCalculee(e, string.Join(" ", erreurs.Select(x => x.Message)), false);
        var r = await ImposerAsync(lus, e, true, ct);
        if (r.Erreur is null) r.Element.Impose = Signature(r.Element);
        return r;
    }

    // Imposition d'un élément normalisé, comparé à l'élément enregistré (aucun pour un nouvel élément, ou si elle est forcée :
    // l'imposition est alors refaite même sans changement)
    private async Task<ImpositionCalculee> ImposerAsync(ElementsDossierLus lus, ElementSaisi e, bool forcee, CancellationToken ct)
    {
        if (lus.Produit is null) return new ImpositionCalculee(e, null, false);
        var avant = e.Ligne > 0 ? lus.Elements.FirstOrDefault(x => x.Ligne == e.Ligne) : null;
        var r = await imposition.ImposerAsync(lus.Produit, Zones(e), avant is null || forcee ? null : Zones(Normaliser(avant)), ct);
        return new ImpositionCalculee(Normaliser(Appliquer(e, r)), r.Erreur, r.Refaite);
    }

    // Outils supplémentaires permis : pas avec une forme de découpe (un élément n'a qu'une forme), sauf « sans forme » (999999)
    public static bool OutilsSupplementairesPermis(string controleOutil, int? outil) =>
        controleOutil != "2" || outil is not > 0 || outil == PapierNonCode;

    internal static IReadOnlyList<ReferencesElement> FormeSansSupplementaires(IReadOnlyList<ElementSaisi> saisis, IReadOnlyList<ReferencesElement> refs,
        string controleOutil) =>
        [.. saisis.Select((e, i) => OutilsSupplementairesPermis(controleOutil, e.Outil) ? refs[i] : refs[i] with
        {
            OutilSupplementaire1 = e.OutilSupplementaire1 is > 0 ? 9061 : refs[i].OutilSupplementaire1,
            OutilSupplementaire2 = e.OutilSupplementaire2 is > 0 ? 9061 : refs[i].OutilSupplementaire2,
        })];

    // Outil inchangé sur un élément enregistré dont la machine n'a pas changé : pas de contrôle (accepté par le passé) ; outil
    // supplémentaire inchangé avec une forme (9061, indépendant de la machine) : accepté même si la machine change
    internal static IReadOnlyList<ReferencesElement> OutilsInchanges(IReadOnlyList<ElementSaisi> saisis, IReadOnlyList<ReferencesElement> refs,
        IReadOnlyList<ElementSaisi> enregistres)
    {
        var lus = enregistres.ToDictionary(x => x.Ligne);
        return [.. saisis.Select((e, i) =>
        {
            if (e.Ligne == 0 || !lus.TryGetValue(e.Ligne, out var a)) return refs[i];
            if (Normaliser(a).Machine != e.Machine)
                return refs[i] with
                {
                    OutilSupplementaire1 = refs[i].OutilSupplementaire1 == 9061 && (a.OutilSupplementaire1 ?? 0) == (e.OutilSupplementaire1 ?? 0)
                        ? 0 : refs[i].OutilSupplementaire1,
                    OutilSupplementaire2 = refs[i].OutilSupplementaire2 == 9061 && (a.OutilSupplementaire2 ?? 0) == (e.OutilSupplementaire2 ?? 0)
                        ? 0 : refs[i].OutilSupplementaire2,
                };
            return refs[i] with
            {
                Outil = (a.Outil ?? 0) == (e.Outil ?? 0) ? 0 : refs[i].Outil,
                OutilSupplementaire1 = (a.OutilSupplementaire1 ?? 0) == (e.OutilSupplementaire1 ?? 0) ? 0 : refs[i].OutilSupplementaire1,
                OutilSupplementaire2 = (a.OutilSupplementaire2 ?? 0) == (e.OutilSupplementaire2 ?? 0) ? 0 : refs[i].OutilSupplementaire2,
            };
        })];
    }

    // Zones lues par l'imposition, telles que l'écran les montre
    internal static string Signature(ElementSaisi e) => Zones(e).ToString();

    internal static ZonesElementImpose Zones(ElementSaisi e) => new()
    {
        LargeurFini = e.LargeurFini ?? 0, HauteurFini = e.HauteurFini ?? 0, Cote3Fini = e.Cote3Fini ?? 0,
        LargeurOuvert = e.LargeurOuvert ?? 0, HauteurOuvert = e.HauteurOuvert ?? 0, LargeurTirage = e.LargeurTirage ?? 0,
        HauteurTirage = e.HauteurTirage ?? 0, LargeurPapier = e.LargeurPapier ?? 0, HauteurPapier = e.HauteurPapier ?? 0,
        CodePapier = e.Papier ?? 0, Poses = e.Poses ?? 0, PosesLargeur = e.PosesLargeur ?? 0, PosesHauteur = e.PosesHauteur ?? 0,
        TypeBascule = e.TypeBascule, Sens = e.SensPoses, CouleursRecto = e.CouleursRecto ?? 0, CouleursVerso = e.CouleursVerso ?? 0,
        CouleursBascule = e.CouleursBascule ?? 0, PlaquesDifferentes = e.PlaquesDifferentes ?? 0, CouleursDifferentes = e.CouleursDifferentes ?? 0,
        NbFeuilles = e.NbFeuilles ?? 0, FeuilleOuBobine = e.FeuilleOuBobine, Sorte = e.Sorte, SousSorte = e.SousSorte, Bck = e.Bck,
        Grammage = e.Grammage ?? 0, Coloris = e.Coloris, Provenance = e.Provenance, FondPerdu = e.FondPerdu, TailleFondPerdu = e.TailleFondPerdu ?? 0,
        TypePli = e.Pli, Pages = e.Pages ?? 1, Depassant = e.Depassant, TailleDepassant = e.TailleDepassant ?? 0, BordFeuille = e.BordFeuille ?? 0,
        PrisePince = e.PrisePince ?? 0, FinPression = e.FinPression ?? 0, Machine = e.Machine,
    };

    // Zones calculées reportées dans l'élément ; papier trouvé : son code, et ce qui n'était pas renseigné (sorte, grammage…)
    internal static ElementSaisi Appliquer(ElementSaisi saisi, ResultatImpositionElement r)
    {
        var e = saisi.Copier();
        e.Poids = null;   // celui du dernier enregistrement ne vaut plus
        var z = r.Zones;
        static int? N(decimal v) => v == 0 ? null : (int)Math.Truncate(v);
        static decimal? D(decimal v) => v == 0 ? null : v;
        (e.LargeurOuvert, e.HauteurOuvert, e.LargeurTirage, e.LargeurPapier, e.HauteurPapier) =
            (D(z.LargeurOuvert), D(z.HauteurOuvert), N(z.LargeurTirage), N(z.LargeurPapier), N(z.HauteurPapier));
        e.HauteurTirage = z.HauteurTirage == 0 ? null : (int)Math.Ceiling(z.HauteurTirage);   // F3HAFT (4,0) : arrondi au-dessus, comme DOS520
        (e.Poses, e.PosesLargeur, e.PosesHauteur, e.NbFeuilles) = (N(z.Poses), N(z.PosesLargeur), N(z.PosesHauteur), N(z.NbFeuilles));
        (e.TypeBascule, e.SensPoses, e.BordFeuille, e.PrisePince, e.FinPression) = (z.TypeBascule, z.Sens, N(z.BordFeuille), N(z.PrisePince), N(z.FinPression));
        (e.TailleFondPerdu, e.TailleDepassant) = (D(z.TailleFondPerdu), D(z.TailleDepassant));
        e.Papier = z.CodePapier == 0 ? null : z.CodePapier;
        if (r.Papier is { } p)
        {
            if (e.Sorte == "") e.Sorte = p.Sorte;
            if (e.SousSorte == "") e.SousSorte = p.SousSorte;
            if (e.Bck == "") e.Bck = p.Bck;
            if (e.Grammage is not > 0) e.Grammage = p.Grammage;
            if (e.Coloris == "") e.Coloris = p.Coloris;
            if (e.Fournisseur is not > 0 && p.Fournisseur > 0) e.Fournisseur = p.Fournisseur;
        }
        return e;
    }

    // Empreinte des éléments lus (modification concurrente)
    internal static string Empreinte(IEnumerable<ElementSaisi> elements) => string.Join("§", elements.OrderBy(e => e.Ligne).Select(e => string.Join("|",
        e.Ligne, e.Designation, e.Sorte, e.SousSorte, e.Papier, e.Grammage, e.Coloris, e.Provenance, e.Fournisseur, e.LargeurFini, e.HauteurFini,
        e.LargeurOuvert, e.HauteurOuvert, e.LargeurTirage, e.HauteurTirage, e.LargeurPapier, e.HauteurPapier, e.Machine, e.Poses, e.Idem, e.Pages,
        e.Pli, e.CouleursRecto, e.CouleursVerso, e.GacheVariable, e.GacheFixe, e.NbFeuilles, e.QuantiteElement, e.Plaques, e.Bck, e.Cote3Fini,
        e.CouleursBascule, e.PlaquesDifferentes, e.CouleursDifferentes, e.FondPerdu, e.TailleFondPerdu, e.Depassant, e.TailleDepassant,
        e.PosesLargeur, e.PosesHauteur, e.TypeBascule, e.SensPoses, e.BordFeuille, e.PrisePince, e.FinPression, e.Outil, e.OutilSupplementaire1,
        e.OutilSupplementaire2, e.CouleursRecto1, e.CouleursRecto2, e.CouleursVerso1, e.CouleursVerso2)));

    // Codes en majuscules, textes coupés à la longueur des zones AB003 ; idem et pages au moins 1 (valeurs par défaut de DOS520)
    internal static ElementSaisi Normaliser(ElementSaisi saisi)
    {
        var e = saisi.Copier();
        static string Code(string? v, int n) => Coupe((v ?? "").Trim().ToUpperInvariant(), n);
        static string Coupe(string v, int n) => v.Length > n ? v[..n] : v;
        e.Designation = Coupe((e.Designation ?? "").Trim(), 25);
        e.Sorte = Code(e.Sorte, 6);
        e.SousSorte = Code(e.SousSorte, 3);
        e.Coloris = Code(e.Coloris, 3);
        e.Provenance = Code(e.Provenance, 1);
        e.Machine = Code(e.Machine, 3);
        e.Pli = Code(e.Pli, 6);
        if (e.Outil == 0) e.Outil = null;
        if (e.OutilSupplementaire1 == 0) e.OutilSupplementaire1 = null;
        if (e.OutilSupplementaire2 == 0) e.OutilSupplementaire2 = null;
        e.CouleursRecto1 = Coupe((e.CouleursRecto1 ?? "").Trim(), 40);
        e.CouleursRecto2 = Coupe((e.CouleursRecto2 ?? "").Trim(), 40);
        e.CouleursVerso1 = Coupe((e.CouleursVerso1 ?? "").Trim(), 20);
        e.CouleursVerso2 = Coupe((e.CouleursVerso2 ?? "").Trim(), 20);
        e.Bck = Code(e.Bck, 1);
        e.FondPerdu = Code(e.FondPerdu, 1) is "" ? "N" : Code(e.FondPerdu, 1);   // DOS520 exige O ou N (1727)
        e.Depassant = Code(e.Depassant, 1);
        e.TypeBascule = Code(e.TypeBascule, 1);
        e.SensPoses = Code(e.SensPoses, 1);
        if (e.Idem is not > 0) e.Idem = 1;
        if (e.Pages is not > 0) e.Pages = 1;
        e.FeuilleOuBobine = e.HauteurPapier is > 0 ? "F" : "B";
        return e;
    }

    // Contrôles de chaque élément (index dans la liste saisie)
    // modifies : éléments nouveaux ou changés (null : tous) ; les règles de SPCTR4 reprises le 01/12 ne s'appliquent qu'à eux
    internal static List<ErreurElement> Controler(IReadOnlyList<ElementSaisi> elements, IReadOnlyList<ReferencesElement> refs,
        IReadOnlyList<bool>? modifies = null)
    {
        var erreurs = new List<ErreurElement>();
        for (var i = 0; i < elements.Count; i++)
        {
            var e = elements[i];
            var r = refs[i];
            void Erreur(string zone, string message) => erreurs.Add(new(i, zone, message));
            if (Vierge(e)) continue;
            if (modifies?[i] != false) ControlerSpctr4(e, r, Erreur);
            if (e.Sorte is not ("" or "*") && !r.SorteExiste) Erreur(nameof(e.Sorte), "Sorte inconnue (990).");
            if (e.SousSorte != "" && !r.SousSorteExiste) Erreur(nameof(e.SousSorte), "Sous-sorte inconnue pour cette sorte.");
            if (e.Papier is < 0 or > PapierNonCode) Erreur(nameof(e.Papier), "Code papier de 1 à 999 999 (999 999 : non codé).");
            else if (e.Papier is > 0 and not PapierNonCode && !r.PapierExiste) Erreur(nameof(e.Papier), "Papier inconnu.");
            if (e.Coloris != "" && !r.ColorisExiste) Erreur(nameof(e.Coloris), "Coloris inconnu.");
            if (e.Machine is not ("" or "***") && !r.MachineExiste) Erreur(nameof(e.Machine), "Machine inconnue.");
            if (e.Grammage is < 0 or > 9999) Erreur(nameof(e.Grammage), "Grammage de 0 à 9 999.");
            if (e.Poses is < 0 or > 999) Erreur(nameof(e.Poses), "Poses de 0 à 999.");
            if (e.CouleursRecto is < 0 or > 99) Erreur(nameof(e.CouleursRecto), "Couleurs de 0 à 99.");
            if (e.CouleursVerso is < 0 or > 99) Erreur(nameof(e.CouleursVerso), "Couleurs de 0 à 99.");
            if (e.GacheVariable is < 0 or > 999) Erreur(nameof(e.GacheVariable), "Gâche de 0 à 999 %.");
            if (e.GacheFixe is < 0 or > 999_999) Erreur(nameof(e.GacheFixe), "Gâche fixe de 0 à 999 999 tours.");
            if (e.NbFeuilles is < 0 or > 99) Erreur(nameof(e.NbFeuilles), "Feuilles au format de tirage de 0 à 99.");
            if (e.QuantiteElement is < 0 or > 99_999_999) Erreur(nameof(e.QuantiteElement), "Quantité de 0 à 99 999 999.");
            if (e.Fournisseur is < 0 or > 999) Erreur(nameof(e.Fournisseur), "Fournisseur de 0 à 999.");
            foreach (var (zone, valeur) in new[] { (nameof(e.LargeurFini), e.LargeurFini), (nameof(e.HauteurFini), e.HauteurFini),
                         (nameof(e.LargeurOuvert), e.LargeurOuvert), (nameof(e.HauteurOuvert), e.HauteurOuvert) })
                if (valeur is < 0 or > 9999.99m) Erreur(zone, "Format de 0 à 9 999,99 mm.");
            foreach (var (zone, valeur) in new[] { (nameof(e.LargeurTirage), e.LargeurTirage), (nameof(e.HauteurTirage), e.HauteurTirage),
                         (nameof(e.LargeurPapier), e.LargeurPapier), (nameof(e.HauteurPapier), e.HauteurPapier) })
                if (valeur is < 0 or > 9999) Erreur(zone, "Format de 0 à 9 999 mm.");
            if (e.Idem is < 1 or > 999) Erreur(nameof(e.Idem), "Éléments identiques de 1 à 999.");
            if (e.Pages is < 1 or > 999) Erreur(nameof(e.Pages), "Pages de 1 à 999.");
            if (e.Plaques is < 0 or > 99) Erreur(nameof(e.Plaques), "Plaques de 0 à 99.");
            if (e.FondPerdu is not ("O" or "N")) Erreur(nameof(e.FondPerdu), "Fond perdu : O ou N.");
            if (e.Depassant is not ("" or "D" or "G")) Erreur(nameof(e.Depassant), "Dépassant / grecquage : D, G ou à blanc.");
            if (e.TailleFondPerdu is < 0 or > 99.9m) Erreur(nameof(e.TailleFondPerdu), "Taille de 0 à 99,9 mm.");
            if (e.TailleDepassant is < 0 or > 99.9m) Erreur(nameof(e.TailleDepassant), "Taille de 0 à 99,9 mm.");
            if (e.Cote3Fini is < 0 or > 9999.99m) Erreur(nameof(e.Cote3Fini), "Format de 0 à 9 999,99 mm.");
            if (e.CouleursBascule is < 0 or > 99) Erreur(nameof(e.CouleursBascule), "Couleurs de 0 à 99.");
            if (e.PlaquesDifferentes is < 0 or > 9) Erreur(nameof(e.PlaquesDifferentes), "Plaques différentes de 0 à 9.");
            if (e.CouleursDifferentes is < 0 or > 9) Erreur(nameof(e.CouleursDifferentes), "Couleurs différentes de 0 à 9.");
            if (e.TypeBascule is not ("" or "1" or "2")) Erreur(nameof(e.TypeBascule), "Type de bascule : 1, 2 ou à blanc.");
            foreach (var (zone, valeur) in new[] { (nameof(e.PosesLargeur), e.PosesLargeur), (nameof(e.PosesHauteur), e.PosesHauteur),
                         (nameof(e.BordFeuille), e.BordFeuille), (nameof(e.PrisePince), e.PrisePince), (nameof(e.FinPression), e.FinPression) })
                if (valeur is < 0 or > 99) Erreur(zone, "Valeur de 0 à 99.");
            foreach (var (zone, valeur, code) in new[] { (nameof(e.Outil), e.Outil, r.Outil),
                         (nameof(e.OutilSupplementaire1), e.OutilSupplementaire1, r.OutilSupplementaire1),
                         (nameof(e.OutilSupplementaire2), e.OutilSupplementaire2, r.OutilSupplementaire2) })
                if (valeur is < 0 or > 999_999) Erreur(zone, "N° d'outil de 0 à 999 999.");
                else if (code == 9059) Erreur(zone, "Outil ou forme de découpe inconnu (9059).");
                else if (code == 9060) Erreur(zone, "Outil non utilisable sur la machine de l'élément (9060).");
                else if (code == 9061) Erreur(zone, "Pas d'outil supplémentaire avec une forme de découpe : un élément n'a qu'une forme.");
            if (e.HauteurPapier is > 0 && e.LargeurPapier is not > 0)
                Erreur(nameof(e.LargeurPapier), "Format papier : indiquez la laize avec la hauteur.");
        }
        return erreurs;
    }

    // Contrôles de SPCTR4 (DOS520 l. 2965-3330) sur un élément nouveau ou modifié, une fois complété par la fiche de son papier
    private static void ControlerSpctr4(ElementSaisi e, ReferencesElement r, Action<string, string> erreur)
    {
        // Machine obligatoire, « *** » : sans impression (56)
        if (e.Machine == "") erreur(nameof(e.Machine), "Indiquez la machine (*** : sans impression) (56).");
        var sansPapier = e.Sorte == "*";
        var papierCode = e.Papier is > 0 and not PapierNonCode;
        if (sansPapier)
        {
            // Sans papier : grammage (36) et laize (58) restent nécessaires au calcul
            if (e.Grammage is not > 0) erreur(nameof(e.Grammage), "Indiquez le grammage (36).");
            if (e.LargeurPapier is not > 0) erreur(nameof(e.LargeurPapier), "Indiquez la laize du papier (58).");
            return;
        }
        if (e.Sorte == "" && !papierCode)
        {
            erreur(nameof(e.Papier), "Indiquez le papier : son code, ou sa sorte (999 999 : non codé ; sorte * : sans papier) (990).");
            return;
        }
        if (e.Grammage is not > 0) erreur(nameof(e.Grammage), "Indiquez le grammage (36).");
        if (e.Provenance is not ("N" or "S" or "F" or "C"))
            erreur(nameof(e.Provenance), "Provenance : fournisseur, stock, fabrication spéciale ou fourni par le client (566).");
        // Papier codé : l'élément reprend sa fiche (1663) et son format (1740)
        if (papierCode && r.Fiche is { } f)
        {
            if (e.Sorte != f.Sorte.Trim() || e.SousSorte != f.SousSorte.Trim() || e.Coloris != f.Coloris.Trim() || (e.Grammage ?? 0) != f.Grammage)
                erreur(nameof(e.Papier), $"Sorte, sous-sorte, grammage ou coloris différents de la fiche du papier {e.Papier} (1663).");
            else if ((e.LargeurPapier is > 0 && e.LargeurPapier != f.Laize) || (e.HauteurPapier is > 0 && e.HauteurPapier != f.Hauteur))
                erreur(nameof(e.LargeurPapier), $"Format différent de celui du papier {e.Papier} ({FormatFiche(f)}) (1740).");
        }
        // Couleurs basculées : pas sur une bobine (13), au plus les couleurs du recto et du verso (1666)
        if (e.CouleursBascule is > 0 && e.HauteurPapier is not > 0)
            erreur(nameof(e.CouleursBascule), "Pas de couleurs basculées sur une bobine (13).");
        else if (e.CouleursBascule is > 0 && (e.CouleursBascule > (e.CouleursRecto ?? 0) || e.CouleursBascule > (e.CouleursVerso ?? 0)))
            erreur(nameof(e.CouleursBascule), "Couleurs basculées : au plus les couleurs du recto et du verso (1666).");
    }

    private static string FormatFiche(FichePapier f) => f.Hauteur > 0 ? $"{f.Laize} × {f.Hauteur}" : $"laize {f.Laize}";

}
