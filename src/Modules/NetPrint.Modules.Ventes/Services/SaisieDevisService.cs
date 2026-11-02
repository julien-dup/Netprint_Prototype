using NetPrint.Modules.Ventes.Contrats;
using NetPrint.Modules.Ventes.Donnees;
using NetPrint.Modules.Ventes.Moteur;
using NetPrint.Modules.Ventes.Moteur.Modele;
using NetPrint.Socle.Session;

namespace NetPrint.Modules.Ventes.Services;

// =====================================================================
// Saisie d'un devis existant (lots S3a, S4a) : ouverture (société de la session, restriction représentant, verrou
// PRTLCK), puis une session par page qui garde le devis en mémoire, ses valeurs d'origine, les boîtes saisies à la
// main et le dernier calcul ; enregistrement par UPDATE ciblé (EnregistrementDevisDb2) et libération du verrou.
// =====================================================================
internal sealed class SaisieDevisService(
    ChargementDevisDb2 chargement, ReferentielsDevis referentiels,
    ComplementsDevisDb2 complements, ConsultationDevisDb2 consultation, EnregistrementDevisDb2 enregistrement,
    CreationDevisDb2 creation, IUtilisateurCourant utilisateur)
{
    // null si le devis n'existe pas ou n'est pas accessible à l'utilisateur
    public async Task<SessionSaisieDevis?> OuvrirAsync(CleDevis cle, CancellationToken ct = default)
    {
        var u = await utilisateur.ExigerAsync();
        var e = await complements.LireEnteteAsync(u.Societe, cle, ct);
        if (e is null) return null;
        var impose = await consultation.RepresentantImposeAsync(u.Societe, u.Profil, ct);
        if (impose is not null && e.Representant != impose) return null;

        // Devis en commande (DETAG = '*') : simulation seulement, comme DEV100 ; pas de verrou
        var (enCommande, livraisons) = await enregistrement.LireEtatAsync(u.Societe, cle, ct);

        // Verrou d'abord, puis empreinte AVANT le chargement : une modification faite entre les deux sera détectée
        // à l'enregistrement (contrôle optimiste), jamais écrasée.
        string? detenteur = enCommande ? "" : await enregistrement.PoserVerrouAsync(u.Societe, cle, u.Profil, ct);
        try
        {
            var empreinte = await enregistrement.LireEmpreinteAsync(u.Societe, cle, ct);
            var referentiel = await referentiels.ObtenirAsync(u.Societe, ct);
            var charge = await Task.Run(() => chargement.Charger(u.Societe, cle, referentiel), ct);
            if (charge is null)
            {
                if (detenteur is null) await enregistrement.LibererVerrouAsync(u.Societe, cle, u.Profil, ct);
                return null;
            }
            var estClient = e.Rcli != 0;
            var entete = new EnteteComplement(cle, estClient,
                estClient ? $"{e.Rgen} {e.Rcli}" : e.Rprosp.ToString(),
                estClient ? e.Cnom : e.Drs,
                e.Dedes1, e.Dedes2);
            return new SessionSaisieDevis(cle, entete, charge, referentiel)
            {
                Societe = u.Societe, Profil = u.Profil, Empreinte = empreinte,
                VerrouDetenu = detenteur is null, DetenteurVerrou = detenteur is "" ? null : detenteur,
                EnCommande = enCommande, SansLivraison = cle.TypeCout == "C" && livraisons == 0,
            };
        }
        catch
        {
            if (detenteur is null) await enregistrement.LibererVerrouAsync(u.Societe, cle, u.Profil, CancellationToken.None);
            throw;
        }
    }

    // ---------- Nouvelle version et copie (lot S4b) ----------
    // La clé du devis créé, dont la saisie s'ouvre ensuite ; message d'erreur sinon (rien n'est créé).

    public async Task<(CleDevis? Cle, string? Erreur)> CreerVersionAsync(CleDevis source, CancellationToken ct = default)
    {
        var (u, e) = await AccesAsync(source, ct);
        if (e is null) return (null, $"Le devis {source.Libelle} n'existe pas ou ne vous est pas accessible.");
        if ((await enregistrement.LireEtatAsync(u.Societe, source, ct)).EnCommande)
            return (null, $"Le devis {source.Libelle} est passé en commande : pas de nouvelle version (comme DEV100). Utilisez Copier.");
        try { return (await creation.CreerVersionAsync(u.Societe, source, u.Profil, ct), null); }
        catch (InvalidOperationException ex) { return (null, ex.Message); }
    }

    // Copie vers le même client ou prospect ; sans livraison (onglet Livraison, lot S3b)
    public async Task<(CleDevis? Cle, string? Erreur)> CopierAsync(CleDevis source, CancellationToken ct = default)
    {
        var (u, e) = await AccesAsync(source, ct);
        if (e is null) return (null, $"Le devis {source.Libelle} n'existe pas ou ne vous est pas accessible.");
        try { return (await creation.CopierAsync(u.Societe, source, u.Profil, e.Rcli == 0 ? e.Rprosp : 0, ct), null); }
        catch (InvalidOperationException ex) { return (null, ex.Message); }
    }

    // Même contrôle d'accès que l'ouverture : société de la session, représentant imposé
    private async Task<(UtilisateurConnecte U, EnteteComplementBrut? E)> AccesAsync(CleDevis cle, CancellationToken ct)
    {
        var u = await utilisateur.ExigerAsync();
        var e = await complements.LireEnteteAsync(u.Societe, cle, ct);
        if (e is null) return (u, null);
        var impose = await consultation.RepresentantImposeAsync(u.Societe, u.Profil, ct);
        return (u, impose is not null && e.Representant != impose ? null : e);
    }

    // Abandon de la saisie (retour, fermeture de la page ou du circuit) : libère le verrou s'il est détenu
    public async Task LibererAsync(SessionSaisieDevis s)
    {
        if (!s.VerrouDetenu) return;
        s.VerrouDetenu = false;
        await enregistrement.LibererVerrouAsync(s.Societe, s.Cle, s.Profil, CancellationToken.None);
    }

    // null si le devis est enregistré, sinon le message à afficher (rien n'a été écrit)
    public async Task<string?> EnregistrerAsync(SessionSaisieDevis s, CancellationToken ct = default)
    {
        if (s.RaisonNonEnregistrable is { } raison) return raison;
        var issue = await enregistrement.EnregistrerAsync(s.Societe, s.Cle, s.Profil, s.Empreinte, s.Ecriture(), ct);
        switch (issue)
        {
            case IssueEnregistrement.Enregistre:
                s.VerrouDetenu = false;      // libéré par l'enregistrement
                s.EstEnregistre = true;
                return null;
            case IssueEnregistrement.VerrouPerdu:
                s.VerrouDetenu = false;
                return "Le verrou de saisie a été perdu (supprimé ou repris par un autre poste) : rien n'a été enregistré.";
            case IssueEnregistrement.ModifieAilleurs:
                return "Le devis a été modifié par ailleurs (DEV100 ou un autre poste) depuis l'ouverture de la saisie : rien n'a été enregistré. Rouvrez le devis.";
            default:
                return "Une ligne du devis est introuvable dans la base : rien n'a été enregistré.";
        }
    }
}

// Valeurs d'origine d'un élément (celles qu'on peut modifier au lot S3a)
internal sealed record EtatElement(
    int Quantite, int ElementsIdentiques, int Poses, int Pages,
    int CouleursRecto, int CouleursVerso, int CouleursBascule, string VersoIdentique, int PlaquesDifferentes, int CouleursDifferentes,
    decimal LargeurFini, decimal HauteurFini, decimal Cote3Fini, decimal LargeurTirage, decimal HauteurTirage,
    decimal GacheVariable, int ToursGacheFixe)
{
    public static EtatElement De(ElementDevis e) => new(
        e.Quantite, e.ElementsIdentiques, e.Poses, e.Pages,
        e.CouleursRecto, e.CouleursVerso, e.CouleursBascule, e.VersoIdentique ?? "", e.PlaquesDifferentes, e.CouleursDifferentes,
        e.formatFini?.Largeur ?? 0, e.formatFini?.Hauteur ?? 0, e.formatFini?.Cote3 ?? 0,
        e.formatTirage?.Largeur ?? 0, e.formatTirage?.Hauteur ?? 0,
        e.GacheVariable, e.ToursGacheFixe);

    // Données lues par les précalculs (PRECALC) : leur modification les fait recalculer (indicateur *IN31 de DEV100)
    public bool PrecalculsAModifier(EtatElement autre) =>
        Poses != autre.Poses || Pages != autre.Pages || CouleursRecto != autre.CouleursRecto || CouleursVerso != autre.CouleursVerso
        || CouleursBascule != autre.CouleursBascule || VersoIdentique != autre.VersoIdentique
        || PlaquesDifferentes != autre.PlaquesDifferentes || CouleursDifferentes != autre.CouleursDifferentes
        || LargeurFini != autre.LargeurFini || HauteurFini != autre.HauteurFini || Cote3Fini != autre.Cote3Fini
        || LargeurTirage != autre.LargeurTirage || HauteurTirage != autre.HauteurTirage;
}

// Valeurs d'origine des boîtes d'une ligne
internal sealed record EtatLigne(decimal Nombre, decimal Temps, decimal Cadence, decimal Quantite, decimal Diviseur)
{
    public static EtatLigne De(LigneFabrication l) => new(l.Nombre, l.TempsUnitaire, l.Cadence, l.Quantite, l.Diviseur);

    public decimal Boite(char b) => b switch { 'N' => Nombre, 'T' => Temps, 'C' => Cadence, 'Q' => Quantite, _ => Diviseur };
}

internal sealed class SessionSaisieDevis
{
    private readonly ReferentielDevis referentiel;
    private readonly Dictionary<ElementDevis, EtatElement> origineElements = [];
    private readonly Dictionary<LigneFabrication, EtatLigne> origineLignes = [];
    private readonly Dictionary<RubriqueChoisie, decimal[]> origineReponses = [];
    private readonly Dictionary<(int Element, int Ligne), ValeursEnregistreesLigne> tauxEnregistres;
    private readonly HashSet<(LigneFabrication Ligne, char Boite)> boitesSaisies = [];
    private readonly int quantiteOrigine;

    public SessionSaisieDevis(CleDevis cle, EnteteComplement entete, DevisCharge charge, ReferentielDevis referentiel)
    {
        Cle = cle;
        Entete = entete;
        Charge = charge;
        this.referentiel = referentiel;
        quantiteOrigine = charge.Devis.Quantite;
        tauxEnregistres = charge.Enregistre.Lignes.GroupBy(x => (x.Element, x.Ligne)).ToDictionary(g => g.Key, g => g.First());
        // Premier calcul AVANT de relever les valeurs d'origine : le moteur complète les boîtes vides (précalculs,
        // temps et cadence standard) et la gâche automatique ; ce n'est pas une modification de l'utilisateur.
        Recalculer();
        Origine = Resultat;
        foreach (var e in MoteurDevis.TousLesElements(Devis))
        {
            origineElements[e] = EtatElement.De(e);
            foreach (var l in MoteurDevis.Lignes(e)) origineLignes[l] = EtatLigne.De(l);
            foreach (var r in e.EtapesProcess.SelectMany(x => x.RubriquesChoisies)) origineReponses[r] = (decimal[])r.Reponses.Clone();
        }
    }

    // ---------- Enregistrement (lot S4a) ----------
    public int Societe { get; init; }
    public string Profil { get; init; } = "";
    public string Empreinte { get; init; } = "";
    public bool VerrouDetenu { get; internal set; }
    public string? DetenteurVerrou { get; init; }
    public bool EstEnregistre { get; internal set; }
    public bool EnCommande { get; init; }
    public bool SansLivraison { get; init; }

    // null si le devis peut être enregistré, sinon la raison (affichée en bulle du bouton)
    public string? RaisonNonEnregistrable =>
        EstEnregistre ? "Le devis a été enregistré"
        : EnCommande ? "Devis passé en commande : modification refusée, comme DEV100 (simulation seulement)"
        : SansLivraison ? "Devis sans livraison (copie) : son enregistrement attend l'onglet Livraison"
        : !VerrouDetenu ? (DetenteurVerrou is null ? "Saisie terminée : rouvrez le devis pour le modifier" : $"Devis en cours de modification par {DetenteurVerrou} : simulation seulement")
        : QuantiteModifiee ? "La quantité du devis a changé : son enregistrement attend l'onglet Livraison (les quantités livrées ne correspondraient plus)"
        : Resultat.Pied is not { MethodePortee: true } ? "Méthode de calcul non encore portée : enregistrement impossible"
        : NombreModifications == 0 && !TauxActuels ? "Aucune modification à enregistrer"
        : null;

    // Valeurs à écrire : données saisies et résultats du dernier calcul
    public EcritureDevis Ecriture()
    {
        var r = Resultat;
        var p = r.Pied!;
        var pied = new EcriturePied(r.Pra, p.FraisGeneraux, p.FraisCommerciaux, p.Escompte, p.Ristourne, p.MajorationReglement,
            p.FraisFinanciers, p.FraisStockage, p.FraisAdministratifs, p.FraisManutention, p.PrixRevient, p.PvMiniUv, p.PvConseilleUv,
            r.PoidsPapier);

        var elements = Devis.Elements.Select(e =>
        {
            var q = r.Quantites.TryGetValue(e, out var qe) ? qe : QuantitesElement.Vide;
            var o = EtatElement.De(e);
            return new EcritureElement(e.Id, o.Quantite, o.ElementsIdentiques, o.Poses, o.Pages, o.CouleursRecto, o.CouleursVerso,
                o.CouleursBascule, o.VersoIdentique, o.PlaquesDifferentes, o.CouleursDifferentes,
                o.LargeurFini, o.HauteurFini, o.Cote3Fini, o.LargeurTirage, o.HauteurTirage, o.GacheVariable,
                q.Ntr, q.Ntrg, q.Ntrm, q.Nml, q.Pdsp);
        }).ToList();

        var lignes = new List<EcritureLigne>();
        foreach (var e in MoteurDevis.TousLesElements(Devis))
        {
            // Réponses : celles de la rubrique de la ligne (DDRES1 à DDRES5 sont répétées sur chaque ligne de la rubrique)
            var reponses = new Dictionary<LigneFabrication, decimal[]>();
            foreach (var rubc in e.EtapesProcess.SelectMany(x => x.RubriquesChoisies).Where(x => x.rubrique is not null))
                foreach (var l in rubc.LignesFabrication) reponses[l] = rubc.Reponses;
            foreach (var l in MoteurDevis.Lignes(e))
            {
                if (l.NumeroLigne <= 0) continue;
                // Taux horaires : seulement pour une opération (DDPRMA / DDPRMO inchangés sur les autres lignes)
                (decimal Machine, decimal MainOeuvre)? taux = l is LigneFabricationOperation { operationMachine: not null } ? Taux(l) : null;
                var res = r.Lignes.GetValueOrDefault(l);
                lignes.Add(new EcritureLigne(e.Id, l.NumeroLigne, l.Nombre, l.TempsUnitaire, l.Cadence, l.Quantite, l.Diviseur,
                    reponses.GetValueOrDefault(l), taux?.Machine, taux?.MainOeuvre, res?.Base, res?.Resultat, res?.ResultatMp, res?.Valeur));
            }
        }
        return new EcritureDevis(pied, elements, lignes);
    }

    public CleDevis Cle { get; }
    public EnteteComplement Entete { get; }
    public DevisCharge Charge { get; }
    public Devis Devis => Charge.Devis;
    public ValeursEnregistreesDevis Enregistre => Charge.Enregistre;

    // Valorisation des opérations : taux enregistrés dans le devis (par défaut, pour retrouver les montants de DEV100)
    // ou taux actuels du paramétrage (comme DEV100 lorsqu'il recalcule un devis modifié)
    public bool TauxActuels { get; private set; }

    public ResultatCalculDevis Resultat { get; private set; } = default!;
    public ResultatCalculDevis Origine { get; private set; } = default!;

    public IEnumerable<ElementDevis> Elements => MoteurDevis.TousLesElements(Devis);

    // ---------- Modifications ----------
    public bool QuantiteModifiee => Devis.Quantite != quantiteOrigine;
    public int QuantiteOrigine => quantiteOrigine;

    public EtatElement OrigineElement(ElementDevis e) => origineElements[e];
    public bool ElementModifie(ElementDevis e) => origineElements.TryGetValue(e, out var o) && o != EtatElement.De(e);

    public EtatLigne? OrigineLigne(LigneFabrication l) => origineLignes.GetValueOrDefault(l);
    public bool BoiteModifiee(LigneFabrication l, char b) =>
        origineLignes.TryGetValue(l, out var o) && o.Boite(b) != EtatLigne.De(l).Boite(b);
    public bool BoiteSaisie(LigneFabrication l, char b) => boitesSaisies.Contains((l, b));

    public decimal ReponseOrigine(RubriqueChoisie r, int i) => origineReponses.TryGetValue(r, out var o) ? o[i] : 0;

    public int NombreModifications =>
        (QuantiteModifiee ? 1 : 0)
        + origineElements.Count(x => x.Value != EtatElement.De(x.Key))
        + boitesSaisies.Count
        + origineReponses.Sum(x => x.Value.Where((v, i) => v != x.Key.Reponses[i]).Count());

    public void ModifierQuantite(int quantite)
    {
        if (quantite <= 0) return;
        Devis.Quantite = quantite;
        Recalculer();
    }

    // Modification d'une donnée de l'élément (la page a déjà affecté la valeur) : nouveau calcul
    public void ElementChange() => Recalculer();

    public void SaisirBoite(LigneFabrication l, char b, decimal valeur)
    {
        switch (b)
        {
            case 'N': l.Nombre = valeur; break;
            case 'T': l.TempsUnitaire = valeur; break;
            case 'C': l.Cadence = valeur; break;
            case 'Q': l.Quantite = valeur; break;
            default: l.Diviseur = valeur; break;
        }
        // Une boîte remise à sa valeur d'origine redevient « calculée »
        if (origineLignes.TryGetValue(l, out var o) && o.Boite(b) == valeur) boitesSaisies.Remove((l, b));
        else boitesSaisies.Add((l, b));
        Recalculer();
    }

    public void SaisirReponse(RubriqueChoisie r, int i, decimal valeur)
    {
        r.Reponses[i] = valeur;
        Recalculer();
    }

    public void ChangerTaux(bool actuels)
    {
        TauxActuels = actuels;
        Recalculer();
    }

    // Retour aux valeurs d'origine (sans relire la base)
    public void Annuler()
    {
        Devis.Quantite = quantiteOrigine;
        foreach (var (e, o) in origineElements)
        {
            e.Quantite = o.Quantite; e.ElementsIdentiques = o.ElementsIdentiques; e.Poses = o.Poses; e.Pages = o.Pages;
            e.CouleursRecto = o.CouleursRecto; e.CouleursVerso = o.CouleursVerso; e.CouleursBascule = o.CouleursBascule;
            e.VersoIdentique = o.VersoIdentique; e.RectoVersoIdentique = o.VersoIdentique == "O";
            e.PlaquesDifferentes = o.PlaquesDifferentes; e.CouleursDifferentes = o.CouleursDifferentes;
            if (e.formatFini is not null) { e.formatFini.Largeur = o.LargeurFini; e.formatFini.Hauteur = o.HauteurFini; e.formatFini.Cote3 = o.Cote3Fini; }
            if (e.formatTirage is not null) { e.formatTirage.Largeur = o.LargeurTirage; e.formatTirage.Hauteur = o.HauteurTirage; }
            e.GacheVariable = o.GacheVariable; e.ToursGacheFixe = o.ToursGacheFixe;
        }
        foreach (var (l, o) in origineLignes)
        {
            l.Nombre = o.Nombre; l.TempsUnitaire = o.Temps; l.Cadence = o.Cadence; l.Quantite = o.Quantite; l.Diviseur = o.Diviseur;
        }
        foreach (var (r, o) in origineReponses) Array.Copy(o, r.Reponses, o.Length);
        boitesSaisies.Clear();
        Recalculer();
    }

    // ---------- Calcul ----------
    public void Recalculer()
    {
        Resultat = CalculDevis.Executer(Devis, referentiel, Charge.PerteBobine, Enregistre.Port, Enregistre.Taux, Taux,
            e => origineElements.TryGetValue(e, out var o) && o.PrecalculsAModifier(EtatElement.De(e)),
            BoiteSaisie);
    }

    private (decimal Machine, decimal MainOeuvre) Taux(LigneFabrication l)
    {
        if (l is not LigneFabricationOperation { operationMachine: { } op }) return (0, 0);
        if (!TauxActuels && tauxEnregistres.TryGetValue((l.Element?.Id ?? 0, l.NumeroLigne), out var en) && l.NumeroLigne > 0)
            return (en.TauxMachine, en.TauxMainOeuvre);
        return (op.TauxHoraireMachine, op.TauxHoraireMO);
    }
}
