using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Imposition d'un élément pour les autres modules (lot P3b) : le moteur du devis (ImpositionDevis) appliqué à des zones
// d'élément fournies, avec le référentiel de la société de la session (machines, plis, types de produit) et les papiers de
// la sorte (B7000F). Comme SPCTR4 de DOS520 (l. 3560-3600) : fond perdu « O » sans taille → taille par défaut du type de
// produit (VDTFON) ; dépassant D / G sans taille → VDTDG ; sinon taille du dépassant à 0 (appliqué aussi à l'état précédent,
// pour qu'un élément inchangé ne soit pas réimposé). Le type de produit de la catégorie et les papiers d'une sorte sont lus
// une fois pour toutes les impositions d'un enregistrement (service de portée « scoped », papiers gardés 5 minutes).
// =====================================================================
internal sealed class ImpositionElementsService(ReferentielsDevis referentiels, ChargementDevisDb2 chargement, IUtilisateurCourant utilisateur)
    : IImpositionElements
{
    private readonly Dictionary<(int, string), (string TypeProduit, decimal Tfon, decimal Tdg)> produits = [];
    private readonly Dictionary<(int, string, string), (DateTime Le, IReadOnlyList<PapierCatalogue> Liste)> papiersLus = [];
    private static readonly TimeSpan DureePapiers = TimeSpan.FromMinutes(5);

    public async Task<ResultatImpositionElement> ImposerAsync(ProduitImpose produit, ZonesElementImpose element, ZonesElementImpose? avant,
        CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var referentiel = await referentiels.ObtenirAsync(u.Societe, ct);
        var (typeProduit, tfon, tdg) = await ProduitAsync(u.Societe, produit, ct);
        var tp = referentiel.GetTypeProduit(typeProduit, produit.Categorie.Trim());

        ZonesElementImpose Defauts(ZonesElementImpose x) => x with
        {
            TailleFondPerdu = x.FondPerdu.Trim() == "O" && x.TailleFondPerdu == 0 ? tfon : x.TailleFondPerdu,
            TailleDepassant = x.Depassant.Trim() is "D" or "G" ? (x.TailleDepassant == 0 ? tdg : x.TailleDepassant) : 0,
        };
        var e = Defauts(element);
        // Contrôles faits avant l'imposition
        if (ImpositionDevis.ControlerZonesElement(e.Pages, e.FondPerdu, e.Depassant) is var cz and not 0)
            return new ResultatImpositionElement(e, ImpositionDevis.Message(cz), null, false);

        var zones = Vers(e, produit);
        var precedent = avant is null ? new ZonesImposition() : Vers(Defauts(avant), produit);
        // Rien de changé depuis le dernier enregistrement : l'imposition n'est pas refaite (comme DEV100)
        if (zones == precedent) return new ResultatImpositionElement(e, null, null, false);

        var papiers = new Dictionary<(string, string), IReadOnlyList<PapierCatalogue>>();
        if (zones.Sorte.Trim() is not ("" or "*"))
        {
            var cle = (u.Societe, zones.Sorte.Trim(), zones.SousSorte.Trim());
            if (!papiersLus.TryGetValue(cle, out var pl) || DateTime.UtcNow - pl.Le > DureePapiers)
                papiersLus[cle] = pl = (DateTime.UtcNow, await Task.Run(() => chargement.LirePapiers(u.Societe, cle.Item2, cle.Item3), ct));
            papiers[(cle.Item2, cle.Item3)] = pl.Liste;
        }
        var machine = zones.Machine.Trim() is "" or "***" ? null : referentiel.GetMachineImpression(zones.Machine.Trim());
        if (machine?.Id == "---") machine = null;
        // SPMACH de SPCTR4 (DOS520 l. 3305-3310, 5863-6068) avant l'imposition : machine de tirage, formats de la machine
        // (format de tirage, sinon du papier), verso possible ; même contrôle que la saisie du devis. Méthode d'imposition « 3 »
        // (oCalcImpo) : SPMACH ne contrôle ni la machine de tirage (RSMCHT) ni les formats (l. 5870, 5918, 5966) ; l'existence de
        // la machine (C800F) reste contrôlée par l'appelant
        var sansSpmach = (tp?.MethodeImposition ?? "").Trim() == "3";
        if (!sansSpmach && machine is null && zones.Machine.Trim() is not ("" or "***"))
            return new ResultatImpositionElement(e, $"Machine {zones.Machine.Trim()} inexistante ou n'est pas une machine de tirage (1678)", null, false);
        if (!sansSpmach && ImpressionDevis.ControlerFormats(machine, zones.LargeurTirage, zones.HauteurTirage, zones.LargeurPapier, zones.HauteurPapier,
                produit.CodeHauteur, typeProduit, zones.CouleursVerso) is { } erreurMachine)
            return new ResultatImpositionElement(e, erreurMachine, null, false);
        var contexte = new ContexteImposition(machine, Precalculs.EstPlat(typeProduit), typeProduit, (tp?.MethodeImposition ?? "").Trim(),
            tp?.FondPerduDansBord == true, (s, ss) => papiers.GetValueOrDefault((s, ss)) ?? [], produit.CodeHauteur.Trim() == "P",
            referentiel.GetPli);

        var resultat = ImpositionDevis.Imposer(zones, precedent, contexte);
        var p = resultat.Papier;
        return new ResultatImpositionElement(De(zones, e), resultat.Message,
            p is null ? null : new PapierImpose(p.Code, p.Sorte, p.SousSorte, p.Bck, p.FeuilleOuBobine, p.Grammage, p.Coloris, p.Laize, p.Hauteur,
                p.Fournisseur), true);
    }

    public async Task<PresentationElements> PresentationAsync(ProduitImpose produit, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var referentiel = await referentiels.ObtenirAsync(u.Societe, ct);
        var (typeProduit, _, _) = await ProduitAsync(u.Societe, produit, ct);
        var tp = referentiel.GetTypeProduit(typeProduit, produit.Categorie.Trim());
        var libelle = string.IsNullOrWhiteSpace(tp?.libelleFormatFini) ? "Fini" : tp!.libelleFormatFini.Trim();
        return new PresentationElements(libelle, tp?.AfficheElementsIdentiques != false, tp?.AfficheNombrePages != false,
            tp?.AfficheTypePli != false, tp?.Affiche3emeCote == true, (tp?.MethodeImposition ?? "").Trim() == "1",
            produit.CodeHauteur.Trim().ToUpperInvariant() == "P", referentiel.TypesPli,
            [.. referentiel.MachinesImpression.Where(m => (m.Id ?? "").Trim() is not ("" or "---"))
                .Select(m => (m.Id.Trim(), (m.Nom ?? "").Trim()))],
            (tp?.ProvenanceDefaut ?? "").Trim().ToUpperInvariant(), tp?.NombreElementsIdentiquesDefaut ?? 0, tp?.NombrePagesDefaut ?? 0,
            (tp?.TypePliParDefaut ?? "").Trim());
    }

    // Type de produit de la catégorie (AA0009) et tailles par défaut du fond perdu et du dépassant, lus une fois
    private async Task<(string TypeProduit, decimal Tfon, decimal Tdg)> ProduitAsync(int societe, ProduitImpose produit, CancellationToken ct)
    {
        var cleProduit = (societe, produit.Categorie.Trim());
        if (!produits.TryGetValue(cleProduit, out var lu))
            produits[cleProduit] = lu = await Task.Run(() => chargement.LireProduitImposition(societe, produit.Categorie), ct) ?? ("", 0m, 0m);
        return lu;
    }

    // Les zones de l'en-tête (E1 de DEV100) sont celles du produit
    private static ZonesImposition Vers(ZonesElementImpose e, ProduitImpose p) => new()
    {
        LargeurFini = e.LargeurFini, HauteurFini = e.HauteurFini, Cote3Fini = e.Cote3Fini,
        LargeurFiniDevis = p.LargeurFini, HauteurFiniDevis = p.HauteurFini, Cote3FiniDevis = p.Cote3Fini,
        LargeurOuvert = e.LargeurOuvert, HauteurOuvert = e.HauteurOuvert, LargeurTirage = e.LargeurTirage, HauteurTirage = e.HauteurTirage,
        LargeurPapier = e.LargeurPapier, HauteurPapier = e.HauteurPapier, CodePapier = e.CodePapier, Poses = e.Poses,
        PosesLargeur = e.PosesLargeur, PosesHauteur = e.PosesHauteur, TypeBascule = e.TypeBascule.Trim(), Sens = e.Sens.Trim(),
        CouleursRecto = e.CouleursRecto, CouleursVerso = e.CouleursVerso, CouleursBascule = e.CouleursBascule,
        PlaquesDifferentes = e.PlaquesDifferentes, CouleursDifferentes = e.CouleursDifferentes, NbFeuilles = e.NbFeuilles,
        FeuilleOuBobine = e.FeuilleOuBobine.Trim(), Sorte = e.Sorte.Trim(), SousSorte = e.SousSorte.Trim(), Bck = e.Bck.Trim(),
        Grammage = e.Grammage, Coloris = e.Coloris.Trim(), Provenance = e.Provenance.Trim(), FondPerdu = e.FondPerdu.Trim(),
        TailleFondPerdu = e.TailleFondPerdu, TypePli = e.TypePli.Trim(), Pages = e.Pages, Depassant = e.Depassant.Trim(),
        TailleDepassant = e.TailleDepassant, BordFeuille = e.BordFeuille, PrisePince = e.PrisePince, FinPression = e.FinPression,
        Machine = e.Machine.Trim(),
    };

    private static ZonesElementImpose De(ZonesImposition z, ZonesElementImpose e) => e with
    {
        LargeurOuvert = z.LargeurOuvert, HauteurOuvert = z.HauteurOuvert, LargeurTirage = z.LargeurTirage, HauteurTirage = z.HauteurTirage,
        LargeurPapier = z.LargeurPapier, HauteurPapier = z.HauteurPapier, CodePapier = z.CodePapier, Poses = z.Poses,
        PosesLargeur = z.PosesLargeur, PosesHauteur = z.PosesHauteur, TypeBascule = z.TypeBascule, Sens = z.Sens, NbFeuilles = z.NbFeuilles,
        BordFeuille = z.BordFeuille, PrisePince = z.PrisePince, FinPression = z.FinPression, TailleFondPerdu = z.TailleFondPerdu,
        TailleDepassant = z.TailleDepassant,
    };
}
