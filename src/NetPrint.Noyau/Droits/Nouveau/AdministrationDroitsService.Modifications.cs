using NetPrint.Socle;
using NetPrint.Socle.Droits;

namespace NetPrint.Noyau.Droits.Nouveau;

// =====================================================================
// Espace Administration, modifications (conception § 5.4, 5.5, 5.8) : régler ce qu'un utilisateur est sur une société
// (portée, services et niveaux, exceptions personnelles). L'écran envoie l'état voulu d'un bloc ; le service en déduit les
// changements, les contrôle, les écrit et les trace (DRTHIS) dans la même transaction.
// Règles :
//   - droit « administration.utilisateurs » et société dans le périmètre de l'administrateur (jamais hors de ses sociétés) ;
//   - personne ne se retire son propre droit d'administration, et le dernier administrateur d'une société le reste ;
//   - le modèle obtenu doit rester cohérent (ModeleNouveau.Erreurs) ;
//   - le premier changement écrit rend la reprise de l'ancien système non rejouable (ModeleNouveauDb2) : l'écran le dit
//     avant d'enregistrer (RepriseRejouableAsync).
// Tant que Droits:Modele vaut Ancien, ces réglages préparent la bascule : ils ne s'appliquent pas encore.
// =====================================================================
public sealed partial class AdministrationDroitsService
{
    // Vrai tant qu'aucun changement n'a été fait à l'administration : le prochain enregistrement fermera la reprise
    public async Task<bool> RepriseRejouableAsync(CancellationToken ct = default)
    {
        await ExigerAsync(ct);
        return await _tables.AdministreDepuisAsync(ct) is null;
    }

    // Ce que donnerait le réglage, sans rien écrire : présence, services, exceptions et droits résultants de la société
    public async Task<PresenceFiche> ApercuAsync(int utilisateur, int societe, ReglageSociete voulu, CancellationToken ct = default)
    {
        var perimetre = await PerimetreAsync(ct);
        ExigerSociete(perimetre, societe);
        var m = await _tables.LireAsync(ct);
        var (apres, changements) = Appliquer(m, utilisateur, societe, voulu, _catalogue.Tous);
        // Ce que l'enregistrement refuserait est refusé dès l'aperçu
        var moi = await _courant.LireAsync();
        if (changements.Count > 0) ControlerAdministration(m, apres, societe, utilisateur, moi.Societe, moi.Profil);
        return FichePresence(apres, SourceCommeActif(apres, utilisateur), apres.Presences.Single(p => p.Utilisateur == utilisateur && p.Societe == societe),
            _catalogue.Tous, perimetre.Noms);
    }

    // Enregistre le réglage ; renvoie le nombre de changements écrits (0 = rien à enregistrer).
    // lu : le réglage que l'administrateur avait sous les yeux ; s'il a changé depuis (autre administrateur), rien n'est
    // écrit : l'état voulu d'un bloc effacerait sinon, sans le dire, ce que l'autre vient de donner.
    public async Task<int> EnregistrerAsync(int utilisateur, int societe, ReglageSociete lu, ReglageSociete voulu, CancellationToken ct = default)
    {
        var perimetre = await PerimetreAsync(ct);
        ExigerSociete(perimetre, societe);
        var moi = await _courant.LireAsync();
        return await _tables.EcrireChangementsAsync(utilisateur, societe, moi.Profil, moi.Societe, m =>
        {
            ExigerInchange(m, utilisateur, societe, lu);
            var (apres, changements) = Appliquer(m, utilisateur, societe, voulu, _catalogue.Tous);
            if (changements.Count > 0) ControlerAdministration(m, apres, societe, utilisateur, moi.Societe, moi.Profil);
            return changements;
        }, ct);
    }

    public const string MessageConcurrence = "Ces droits ont été modifiés entre-temps : rouvrez la fiche.";

    // Le réglage en base est-il encore celui que l'administrateur a lu ?
    internal static void ExigerInchange(ModeleNouveau m, int utilisateur, int societe, ReglageSociete lu)
    {
        if (m.Presences.FirstOrDefault(p => p.Utilisateur == utilisateur && p.Societe == societe) is not { } presence
            || presence.Portee != lu.Portee
            || (lu.Code is not null && NormaliserCode(lu.Code) != NormaliserCode(presence.Code))
            || (lu.Representant is not null && lu.Representant.Numero != presence.Representant)
            || !m.Affectations.Where(a => a.Utilisateur == utilisateur && a.Societe == societe).Select(a => (a.Service, a.Niveau)).Order()
                .SequenceEqual(lu.Services.Select(s => (s.Service, s.Niveau)).Order())
            || !m.Exceptions.Where(e => e.Utilisateur == utilisateur && e.Societe == societe).Select(e => (e.Droit, e.EnPlus)).Order()
                .SequenceEqual(lu.Exceptions.Select(e => (e.Droit, e.EnPlus)).Order()))
            throw new RegleMetierException(MessageConcurrence);
    }

    private static void ExigerSociete(Perimetre perimetre, int societe)
    {
        if (!Dans(perimetre.Societes, societe))
            throw new AccesRefuseException($"Vous n'administrez pas la société {societe}.");
    }

    // Le modèle après le réglage, et les changements qui y mènent. Refuse (RegleMetierException) un réglage impossible.
    internal static (ModeleNouveau Apres, IReadOnlyList<ChangementDroits> Changements) Appliquer(ModeleNouveau m, int utilisateur, int societe,
        ReglageSociete voulu, IReadOnlyList<Droit> catalogue)
    {
        if (m.Presences.FirstOrDefault(p => p.Utilisateur == utilisateur && p.Societe == societe) is not { } presence)
            throw new RegleMetierException($"Cet utilisateur n'est pas présent sur la société {societe} : rouvrez sa fiche.");
        if (!Enum.IsDefined(voulu.Portee)) throw new RegleMetierException("Portée inconnue.");
        var noms = m.Services.ToDictionary(s => s.Id, s => s.Nom);
        if (voulu.Services.FirstOrDefault(s => !noms.ContainsKey(s.Service)) is { } inconnu)
            throw new RegleMetierException($"Le service {inconnu.Service} n'existe plus : rouvrez la fiche.");
        if (voulu.Services.Any(s => !Enum.IsDefined(s.Niveau))) throw new RegleMetierException("Niveau inconnu.");
        if (voulu.Services.GroupBy(s => s.Service).FirstOrDefault(g => g.Count() > 1) is { } deuxFois)
            throw new RegleMetierException($"Le service {noms[deuxFois.Key]} est donné deux fois.");
        if (voulu.Exceptions.GroupBy(e => e.Droit, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } doublon)
            throw new RegleMetierException($"Le droit {doublon.Key} a deux exceptions : une seule par droit.");

        var code = voulu.Code is null ? presence.Code : NormaliserCode(voulu.Code);
        var representant = voulu.Representant is null ? presence.Representant : voulu.Representant.Numero;
        if (code != presence.Code) ControlerCode(m, societe, code, utilisateur);
        if (representant != presence.Representant) ControlerRepresentant(representant);

        var libelles = catalogue.ToDictionary(d => d.Code, d => d.Libelle, StringComparer.Ordinal);
        string Libelle(string droit) => libelles.TryGetValue(droit, out var libelle) ? $"{libelle} ({droit})" : droit;   // le code : un libellé peut changer
        var changements = new List<ChangementDroits>();

        if (code != presence.Code) changements.Add(new ChangementDroits.CodeChange(code, presence.Code));
        if (representant != presence.Representant) changements.Add(new ChangementDroits.RepresentantChange(representant, presence.Representant));
        if (voulu.Portee != presence.Portee)
            changements.Add(new ChangementDroits.PorteeChangee(voulu.Portee, LibellePortee(presence.Portee), LibellePortee(voulu.Portee)));

        var avant = m.Affectations.Where(a => a.Utilisateur == utilisateur && a.Societe == societe).ToDictionary(a => a.Service, a => a.Niveau);
        var voulus = voulu.Services.ToDictionary(s => s.Service, s => s.Niveau);
        foreach (var (service, niveau) in avant.OrderBy(a => noms.GetValueOrDefault(a.Key, ""), StringComparer.CurrentCultureIgnoreCase))
            if (!voulus.TryGetValue(service, out var nouveau)) changements.Add(new ChangementDroits.ServiceRetire(service, noms.GetValueOrDefault(service, service.ToString()), niveau));
            else if (nouveau != niveau) changements.Add(new ChangementDroits.NiveauChange(service, nouveau, noms[service], niveau));
        foreach (var s in voulu.Services.Where(s => !avant.ContainsKey(s.Service)))
            changements.Add(new ChangementDroits.ServiceAjoute(s.Service, s.Niveau, noms[s.Service]));

        var exceptionsAvant = m.Exceptions.Where(e => e.Utilisateur == utilisateur && e.Societe == societe).ToDictionary(e => e.Droit, e => e.EnPlus, StringComparer.Ordinal);
        var exceptionsVoulues = voulu.Exceptions.ToDictionary(e => e.Droit, e => e.EnPlus, StringComparer.Ordinal);
        foreach (var (droit, enPlus) in exceptionsAvant.OrderBy(e => e.Key, StringComparer.Ordinal))
            if (!exceptionsVoulues.TryGetValue(droit, out var nouveau)) changements.Add(new ChangementDroits.ExceptionRetiree(droit, enPlus) { Sujet = $"Exception {Libelle(droit)}" });
            else if (nouveau != enPlus) changements.Add(new ChangementDroits.SensChange(droit, nouveau) { Sujet = $"Exception {Libelle(droit)}" });
        foreach (var e in voulu.Exceptions.Where(e => !exceptionsAvant.ContainsKey(e.Droit)))
        {
            // Une exception nouvelle porte sur un droit du catalogue ; une ancienne, sur un droit disparu, peut rester ou partir
            if (!libelles.ContainsKey(e.Droit)) throw new RegleMetierException($"Le droit {e.Droit} n'existe pas.");
            changements.Add(new ChangementDroits.ExceptionAjoutee(e.Droit, e.EnPlus) { Sujet = $"Exception {Libelle(e.Droit)}" });
        }

        var apres = m.Copier();
        apres.Presences[apres.Presences.IndexOf(presence)] = presence with { Portee = voulu.Portee, Code = code, Representant = representant };
        apres.Affectations.RemoveAll(a => a.Utilisateur == utilisateur && a.Societe == societe);
        apres.Affectations.AddRange(voulu.Services.Select(s => new Affectation(utilisateur, societe, s.Service, s.Niveau)));
        apres.Exceptions.RemoveAll(e => e.Utilisateur == utilisateur && e.Societe == societe);
        apres.Exceptions.AddRange(voulu.Exceptions.Select(e => new ExceptionDroit(utilisateur, societe, e.Droit, e.EnPlus)));
        if (apres.Erreurs() is { Count: > 0 } erreurs) throw new RegleMetierException("Réglage impossible : " + string.Join(" ", erreurs.Take(5)));
        return (apres, changements);
    }

    // ------------------------------------------------------------------
    // Services : communs au serveur, donc modifiés seulement par qui administre TOUTES ses sociétés (§ 5.8)
    // ------------------------------------------------------------------
    public const string MessageServeur = "Les services sont communs à toutes les sociétés : les modifier demande le droit d'administration sur toutes les sociétés du serveur.";

    // Vrai si l'administrateur peut créer et modifier des services
    public async Task<bool> AdministreLeServeurAsync(CancellationToken ct = default) => (await PerimetreAsync(ct)).Societes is null;

    private async Task ExigerServeurAsync(CancellationToken ct)
    {
        if ((await PerimetreAsync(ct)).Societes is not null) throw new AccesRefuseException(MessageServeur);
    }

    // Enregistre le réglage d'un service ; renvoie le nombre de changements écrits. lu : ce que l'administrateur avait
    // sous les yeux (refus s'il a changé depuis).
    public async Task<int> EnregistrerServiceAsync(int service, ReglageService lu, ReglageService voulu, CancellationToken ct = default)
    {
        await ExigerServeurAsync(ct);
        var moi = await _courant.LireAsync();
        return await _tables.EcrireChangementsServiceAsync(service, moi.Profil, moi.Societe, m =>
        {
            ExigerServiceInchange(m, service, lu, _catalogue.Tous);
            var (apres, changements) = AppliquerService(m, service, voulu, _catalogue.Tous);
            if (changements.Count > 0) ControlerAdministrationPartout(m, apres, moi.Societe, moi.Profil);
            return changements;
        }, ct);
    }

    // Crée un service vide et renvoie son identifiant
    public async Task<int> CreerServiceAsync(string nom, CancellationToken ct = default)
    {
        await ExigerServeurAsync(ct);
        var moi = await _courant.LireAsync();
        nom = (nom ?? "").Trim();
        return await _tables.CreerServiceAsync(nom, moi.Profil, moi.Societe, m => ControlerNom(m, nom, null), ct);
    }

    // Crée un service qui donne les mêmes droits qu'un autre (même option « membres limités »), sans aucun membre ;
    // renvoie son identifiant. Les droits disparus du catalogue ne sont pas copiés (ils ne donnent plus rien).
    // lu : le service tel que l'administrateur l'avait sous les yeux (refus s'il a changé : la copie serait autre chose).
    public async Task<int> DupliquerServiceAsync(int service, ReglageService lu, string nom, CancellationToken ct = default)
    {
        await ExigerServeurAsync(ct);
        var moi = await _courant.LireAsync();
        return await _tables.CreerServiceAsync(moi.Profil, moi.Societe, m =>
        {
            ExigerServiceInchange(m, service, lu, _catalogue.Tous);
            return Dupliquer(m, service, nom, _catalogue.Tous);
        }, ct);
    }

    internal static ServiceACreer Dupliquer(ModeleNouveau m, int service, string nom, IReadOnlyList<Droit> catalogue)
    {
        if (m.Services.FirstOrDefault(s => s.Id == service) is not { } modele) throw new RegleMetierException("Ce service n'existe plus : relancez la recherche.");
        nom = (nom ?? "").Trim();
        ControlerNom(m, nom, null);
        var droits = ReglageDuService(m, modele, catalogue).Droits;
        return new ServiceACreer(nom, modele.MembresLimites, droits,
            $"{nom}, copie de {modele.Nom.Trim()}" + (modele.MembresLimites ? " ; membres limités à leurs dossiers" : "") + " ; droits : "
            + (droits.Count == 0 ? "aucun" : string.Join(", ", droits.Select(d => $"{d.Droit} ({d.Niveau.Libelle()})"))));
    }

    // Supprime un service. reaffecterA : le service qui reçoit ses membres, au même niveau sur les mêmes sociétés (David,
    // 09/12/2026) ; null = ils perdent les droits qu'il leur donnait. lu et affectationsLues : ce que l'administrateur
    // avait sous les yeux en confirmant (refus si le service ou ses membres ont changé depuis).
    // Renvoie le nombre d'affectations retirées ou réaffectées.
    public async Task<int> SupprimerServiceAsync(int service, ReglageService lu, IReadOnlyList<Affectation> affectationsLues, int? reaffecterA = null,
        CancellationToken ct = default)
    {
        await ExigerServeurAsync(ct);
        var moi = await _courant.LireAsync();
        return await _tables.SupprimerServiceAsync(service, reaffecterA, moi.Profil, moi.Societe, m =>
        {
            ExigerServiceInchange(m, service, lu, _catalogue.Tous);
            ExigerMembresInchanges(m, service, affectationsLues);
            var deplacees = Deplacer(m, service, reaffecterA);
            ControlerAdministrationPartout(m, SansService(m, service, reaffecterA), moi.Societe, moi.Profil);
            return deplacees;
        }, ct);
    }

    // Ce que devient chaque affectation au service supprimé. Réaffecté, le membre garde son niveau ; s'il était déjà dans
    // le service cible sur cette société, il y garde le plus haut des deux (il ne perd rien de ce que la cible lui donnait).
    internal static IReadOnlyList<AffectationDeplacee> Deplacer(ModeleNouveau m, int service, int? cible)
    {
        if (cible == service) throw new RegleMetierException("Les membres ne se réaffectent pas au service qu'on supprime.");
        if (cible is { } c && m.Services.All(s => s.Id != c)) throw new RegleMetierException("Le service qui devait recevoir les membres n'existe plus : relancez la recherche.");
        var dansLaCible = cible is null ? []
            : m.Affectations.Where(a => a.Service == cible).ToDictionary(a => (a.Utilisateur, a.Societe), a => a.Niveau);
        return [.. m.Affectations.Where(a => a.Service == service).OrderBy(a => a.Utilisateur).ThenBy(a => a.Societe)
            .Select(a =>
            {
                if (cible is null) return new AffectationDeplacee(a, null, null);
                NiveauService? existant = dansLaCible.TryGetValue((a.Utilisateur, a.Societe), out var n) ? n : null;
                return new AffectationDeplacee(a, existant, existant is { } e && e > a.Niveau ? e : a.Niveau);
            })];
    }

    // Les mêmes membres, sur les mêmes sociétés, aux mêmes niveaux que ceux annoncés par la confirmation (le même nombre
    // ne suffit pas : un membre retiré et un autre ajouté entre-temps, et l'on retirerait ses droits à quelqu'un d'imprévu)
    internal static void ExigerMembresInchanges(ModeleNouveau m, int service, IReadOnlyList<Affectation> lues)
    {
        var enBase = m.Affectations.Where(a => a.Service == service).Select(a => (a.Utilisateur, a.Societe, a.Niveau)).Order();
        if (!enBase.SequenceEqual(lues.Where(a => a.Service == service).Select(a => (a.Utilisateur, a.Societe, a.Niveau)).Order()))
            throw new RegleMetierException(MessageConcurrence);
    }

    // Le modèle sans ce service : ni ses droits, ni ses affectations, réaffectées au service cible s'il y en a un
    internal static ModeleNouveau SansService(ModeleNouveau m, int service, int? cible = null)
    {
        var deplacees = Deplacer(m, service, cible);
        var apres = m.Copier();
        apres.Services.RemoveAll(s => s.Id == service);
        apres.DroitsDeService.RemoveAll(d => d.Service == service);
        apres.Affectations.RemoveAll(a => a.Service == service);
        foreach (var d in deplacees.Where(d => d.Final is not null))
        {
            apres.Affectations.RemoveAll(a => a.Service == cible && a.Utilisateur == d.Ancienne.Utilisateur && a.Societe == d.Ancienne.Societe);
            apres.Affectations.Add(new Affectation(d.Ancienne.Utilisateur, d.Ancienne.Societe, cible!.Value, d.Final!.Value));
        }
        if (apres.Erreurs() is { Count: > 0 } erreurs) throw new RegleMetierException("Suppression impossible : " + string.Join(" ", erreurs.Take(5)));
        return apres;
    }

    private static void ControlerNom(ModeleNouveau m, string nom, int? service)
    {
        if (nom == "") throw new RegleMetierException("Le nom du service est obligatoire.");
        if (nom.Length > 60) throw new RegleMetierException("Le nom du service ne dépasse pas 60 caractères.");
        if (m.Services.Any(s => s.Id != service && string.Equals(s.Nom.Trim(), nom, StringComparison.CurrentCultureIgnoreCase)))
            throw new RegleMetierException($"Un service s'appelle déjà « {nom} ».");
    }

    // Réglage d'un service tel qu'il est en base, limité aux droits du catalogue (les codes disparus ne se règlent pas)
    internal static ReglageService ReglageDuService(ModeleNouveau m, ServiceModele s, IReadOnlyList<Droit> catalogue)
    {
        var connus = catalogue.Select(d => d.Code).ToHashSet(StringComparer.Ordinal);
        return new ReglageService(s.Nom, s.MembresLimites,
            [.. m.DroitsDeService.Where(d => d.Service == s.Id && connus.Contains(d.Droit)).OrderBy(d => d.Droit, StringComparer.Ordinal)
                .Select(d => new DroitRegle(d.Droit, d.Niveau))]);
    }

    internal static void ExigerServiceInchange(ModeleNouveau m, int service, ReglageService lu, IReadOnlyList<Droit> catalogue)
    {
        if (m.Services.FirstOrDefault(s => s.Id == service) is not { } s) throw new RegleMetierException("Ce service n'existe plus : relancez la recherche.");
        var enBase = ReglageDuService(m, s, catalogue);
        if (enBase.Nom != lu.Nom || enBase.MembresLimites != lu.MembresLimites
            || !enBase.Droits.Select(d => (d.Droit, d.Niveau)).Order().SequenceEqual(lu.Droits.Select(d => (d.Droit, d.Niveau)).Order()))
            throw new RegleMetierException(MessageConcurrence);
    }

    // Le modèle après le réglage du service, et les changements qui y mènent ; les droits disparus du catalogue ne bougent pas
    internal static (ModeleNouveau Apres, IReadOnlyList<ChangementDroits> Changements) AppliquerService(ModeleNouveau m, int service, ReglageService voulu,
        IReadOnlyList<Droit> catalogue)
    {
        if (m.Services.FirstOrDefault(s => s.Id == service) is not { } s) throw new RegleMetierException("Ce service n'existe plus : relancez la recherche.");
        var nom = (voulu.Nom ?? "").Trim();
        if (nom != s.Nom) ControlerNom(m, nom, service);   // un nom inchangé n'est pas rejugé (doublons repris de l'ancien système)
        var libelles = catalogue.ToDictionary(d => d.Code, d => d.Libelle, StringComparer.Ordinal);
        if (voulu.Droits.FirstOrDefault(d => !libelles.ContainsKey(d.Droit)) is { } inconnu) throw new RegleMetierException($"Le droit {inconnu.Droit} n'existe pas.");
        if (voulu.Droits.Any(d => !Enum.IsDefined(d.Niveau))) throw new RegleMetierException("Niveau inconnu.");
        if (voulu.Droits.GroupBy(d => d.Droit, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } doublon)
            throw new RegleMetierException($"Le droit {doublon.Key} est donné deux fois.");

        var changements = new List<ChangementDroits>();
        if (nom != s.Nom) changements.Add(new ChangementDroits.ServiceRenomme(nom, s.Nom));
        if (voulu.MembresLimites != s.MembresLimites) changements.Add(new ChangementDroits.LimiteChangee(voulu.MembresLimites));
        var avant = ReglageDuService(m, s, catalogue).Droits.ToDictionary(d => d.Droit, d => d.Niveau, StringComparer.Ordinal);
        var voulus = voulu.Droits.ToDictionary(d => d.Droit, d => d.Niveau, StringComparer.Ordinal);
        foreach (var d in catalogue.OrderBy(d => d.Groupe, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Libelle, StringComparer.CurrentCultureIgnoreCase))
        {
            var (avait, ancien) = (avant.TryGetValue(d.Code, out var a), a);
            var (aura, nouveau) = (voulus.TryGetValue(d.Code, out var n), n);
            ChangementDroits? c = (avait, aura) switch
            {
                (false, true) => new ChangementDroits.DroitDonne(d.Code, nouveau),
                (true, false) => new ChangementDroits.DroitRetire(d.Code, ancien),
                (true, true) when ancien != nouveau => new ChangementDroits.SeuilChange(d.Code, nouveau, ancien),
                _ => null,
            };
            if (c is not null) changements.Add(c with { Sujet = $"Droit {d.Libelle} ({d.Code})" });   // le code : un libellé peut changer
        }

        var apres = m.Copier();
        apres.Services[apres.Services.IndexOf(s)] = s with { Nom = nom, MembresLimites = voulu.MembresLimites };
        apres.DroitsDeService.RemoveAll(d => d.Service == service && libelles.ContainsKey(d.Droit));
        apres.DroitsDeService.AddRange(voulu.Droits.Select(d => new DroitDeService(service, d.Droit, d.Niveau)));
        if (apres.Erreurs() is { Count: > 0 } erreurs) throw new RegleMetierException("Réglage impossible : " + string.Join(" ", erreurs.Take(5)));
        return (apres, changements);
    }

    // Personne ne se retire son propre droit d'administration ; aucune société ne perd son dernier administrateur (§ 5.8).
    // Jugé dans le nouveau modèle, sur toutes les sociétés (un service, une désactivation touchent tout le serveur), par
    // présence (utilisateur, société) : le droit suit la personne quand son code change.
    // Moi = la présence de la session (société et code). Ma session tient à ce couple : je ne change pas mon propre code
    // sur la société où je suis connecté, et je ne m'en retire pas (je me couperais l'accès sans le voir).
    internal static void ControlerAdministrationPartout(ModeleNouveau avant, ModeleNouveau apres, int maSociete, string monCode)
    {
        const string droit = DroitsNoyau.Utilisateurs;
        var sAvant = new SourceDroitsNouvelle(avant);
        var sApres = new SourceDroitsNouvelle(apres);
        var code = NormaliserCode(monCode);
        var moi = avant.Presences.FirstOrDefault(p => p.Societe == maSociete && NormaliserCode(p.Code) == code)?.Utilisateur;
        var codesApres = apres.Presences.ToDictionary(p => (p.Utilisateur, p.Societe), p => p.Code);
        if (moi is { } m0)
        {
            if (!codesApres.TryGetValue((m0, maSociete), out var monCodeApres))
                throw new RegleMetierException("Vous ne pouvez pas vous retirer de la société où vous êtes connecté.");
            if (NormaliserCode(monCodeApres) != code)
                throw new RegleMetierException("Vous ne pouvez pas changer votre propre code sur la société où vous êtes connecté.");
        }
        bool Garde(PresenceSociete p) => codesApres.TryGetValue((p.Utilisateur, p.Societe), out var c) && sApres.Peut(p.Societe, c, droit);
        var perdants = avant.Presences.Where(p => sAvant.Peut(p.Societe, p.Code, droit) && !Garde(p)).ToList();
        if (perdants.Any(p => p.Utilisateur == moi)) throw new RegleMetierException("Vous ne pouvez pas vous retirer votre propre droit d'administration.");
        foreach (var societe in perdants.Select(p => p.Societe).Distinct().Order())
            if (!apres.Presences.Any(p => p.Societe == societe && sApres.Peut(societe, p.Code, droit)))
                throw new RegleMetierException($"Ce réglage retirerait son droit au dernier administrateur de la société {societe}.");
    }

    // Même contrôle, appelé pour le réglage d'un utilisateur sur une société
    internal static void ControlerAdministration(ModeleNouveau avant, ModeleNouveau apres, int societe, int utilisateur, int maSociete, string monCode) =>
        ControlerAdministrationPartout(avant, apres, maSociete, monCode);

    private static string NormaliserCode(string code) => (code ?? "").Trim().ToUpperInvariant();

    // Code d'un utilisateur sur une société : 1 à 10 caractères sans espace, unique sur la société (il signe les dossiers)
    private static void ControlerCode(ModeleNouveau m, int societe, string code, int utilisateur)
    {
        if (code == "") throw new RegleMetierException("Le code est obligatoire : c'est lui qui est écrit dans les dossiers.");
        if (code.Length > 10 || code.Any(char.IsWhiteSpace)) throw new RegleMetierException("Le code fait au plus 10 caractères, sans espace.");
        // Comme un profil : lettres sans accent, chiffres et _ # $ @ . - (la base exige des majuscules, les mêmes pour .NET et DB2)
        if (code.Any(c => !(c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '#' or '$' or '@' or '.' or '-')))
            throw new RegleMetierException("Le code ne contient que des lettres sans accent, des chiffres et _ # $ @ . -");
        // Le code du super-administrateur est réservé à l'utilisateur qui le porte déjà (repris du profil NP11) : pris par un
        // autre, il lui donnerait l'administration de tout le serveur
        if (SourceDroitsNouvelle.EstSuperAdministrateur(code)
            && !m.Presences.Any(p => p.Utilisateur == utilisateur && SourceDroitsNouvelle.EstSuperAdministrateur(p.Code))
            && m.Utilisateurs.FirstOrDefault(u => u.Id == utilisateur)?.Origine != Reprise.RepriseDroits.OrigineUtilisateur(SourceDroitsNouvelle.SuperAdministrateur))
            throw new RegleMetierException($"Le code {SourceDroitsNouvelle.SuperAdministrateur} est réservé au super-administrateur.");
        if (m.Presences.Any(p => p.Societe == societe && p.Utilisateur != utilisateur && NormaliserCode(p.Code) == code))
            throw new RegleMetierException($"Le code {code} est déjà pris sur la société {societe}.");
    }

    private static void ControlerRepresentant(int? representant)
    {
        if (representant is < 1 or > 999) throw new RegleMetierException("Le représentant est un numéro de 1 à 999 (vide = aucun).");
    }

    // ------------------------------------------------------------------
    // Présence d'un utilisateur sur une société : l'ajouter (il y gagne un code, pas encore de droit), le retirer
    // ------------------------------------------------------------------
    public async Task AjouterSocieteAsync(int utilisateur, int societe, string code, int? representant, CancellationToken ct = default)
    {
        var perimetre = await PerimetreAsync(ct);
        ExigerSociete(perimetre, societe);
        var moi = await _courant.LireAsync();
        await _tables.EcrireChangementsAsync(utilisateur, societe, moi.Profil, moi.Societe, m =>
        {
            ExigerVisible(m, utilisateur, perimetre.Societes);
            return AjouterSociete(m, utilisateur, societe, code, representant).Changements;
        }, ct);
    }

    // L'utilisateur doit être de ceux que l'administrateur voit : présent sur une de ses sociétés, ou tout le serveur (null).
    // Même réponse que s'il n'existait pas.
    internal static void ExigerVisible(ModeleNouveau m, int utilisateur, IReadOnlySet<int>? societes)
    {
        if (societes is not null && !m.Presences.Any(p => p.Utilisateur == utilisateur && societes.Contains(p.Societe)))
            throw new RegleMetierException("Cet utilisateur n'existe plus : relancez la recherche.");
    }

    internal static (ModeleNouveau Apres, IReadOnlyList<ChangementDroits> Changements) AjouterSociete(ModeleNouveau m, int utilisateur, int societe,
        string code, int? representant)
    {
        if (m.Utilisateurs.All(u => u.Id != utilisateur)) throw new RegleMetierException("Cet utilisateur n'existe plus : relancez la recherche.");
        if (m.Presences.Any(p => p.Utilisateur == utilisateur && p.Societe == societe))
            throw new RegleMetierException($"Cet utilisateur est déjà présent sur la société {societe} : rouvrez sa fiche.");
        code = NormaliserCode(code);
        ControlerCode(m, societe, code, utilisateur);
        ControlerRepresentant(representant);
        var apres = m.Copier();
        apres.Presences.Add(new PresenceSociete(utilisateur, societe, code, representant));
        if (apres.Erreurs() is { Count: > 0 } erreurs) throw new RegleMetierException("Ajout impossible : " + string.Join(" ", erreurs.Take(5)));
        return (apres, [new ChangementDroits.SocieteAjoutee(code, representant)]);
    }

    // Retire l'utilisateur de la société : sa présence, ses services et ses exceptions sur cette société
    public async Task RetirerSocieteAsync(int utilisateur, int societe, CancellationToken ct = default)
    {
        var perimetre = await PerimetreAsync(ct);
        ExigerSociete(perimetre, societe);
        var moi = await _courant.LireAsync();
        await _tables.EcrireChangementsAsync(utilisateur, societe, moi.Profil, moi.Societe, m =>
        {
            var (apres, changements) = RetirerSociete(m, utilisateur, societe);
            ControlerAdministrationPartout(m, apres, moi.Societe, moi.Profil);
            return changements;
        }, ct);
    }

    internal static (ModeleNouveau Apres, IReadOnlyList<ChangementDroits> Changements) RetirerSociete(ModeleNouveau m, int utilisateur, int societe)
    {
        if (m.Presences.FirstOrDefault(p => p.Utilisateur == utilisateur && p.Societe == societe) is not { } presence)
            throw new RegleMetierException($"Cet utilisateur n'est pas présent sur la société {societe} : rouvrez sa fiche.");
        var apres = m.Copier();
        apres.Presences.Remove(presence);
        apres.Affectations.RemoveAll(a => a.Utilisateur == utilisateur && a.Societe == societe);
        apres.Exceptions.RemoveAll(e => e.Utilisateur == utilisateur && e.Societe == societe);
        return (apres, [new ChangementDroits.SocieteRetiree(presence.Code)]);
    }

    // ------------------------------------------------------------------
    // Copier les droits d'un utilisateur sur un autre (§ 5.4) : sur chaque société de la source que l'administrateur
    // administre, la cible reçoit ses services et niveaux, sa portée et ses exceptions, à la place des siens. Là où la
    // cible n'est pas encore, elle est ajoutée avec le code donné, sans représentant. Copie à un instant donné, pas un
    // lien ; les sociétés de la cible où la source n'est pas ne bougent pas.
    // ------------------------------------------------------------------
    public async Task<int> CopierDroitsAsync(int cible, int source, string code, CancellationToken ct = default)
    {
        var perimetre = await PerimetreAsync(ct);
        var moi = await _courant.LireAsync();
        return await _tables.EcrireChangementsUtilisateurAsync(cible, moi.Profil, moi.Societe, m =>
        {
            // La source doit être visible ; la cible aussi, sauf pour qui administre tout le serveur (utilisateur sans société)
            ExigerVisible(m, source, perimetre.Societes);
            ExigerVisible(m, cible, perimetre.Societes);
            var (apres, changements) = CopierDroits(m, cible, source, code, perimetre.Societes, _catalogue.Tous);
            if (changements.Count > 0) ControlerAdministrationPartout(m, apres, moi.Societe, moi.Profil);
            return changements;
        }, ct);
    }

    internal static (ModeleNouveau Apres, IReadOnlyList<ChangementDroits> Changements) CopierDroits(ModeleNouveau m, int cible, int source, string code,
        IReadOnlySet<int>? societes, IReadOnlyList<Droit> catalogue)
    {
        if (cible == source) throw new RegleMetierException("Choisissez un autre utilisateur que celui de la fiche.");
        if (m.Utilisateurs.All(u => u.Id != cible) || m.Utilisateurs.All(u => u.Id != source))
            throw new RegleMetierException("Cet utilisateur n'existe plus : relancez la recherche.");
        var connus = catalogue.Select(d => d.Code).ToHashSet(StringComparer.Ordinal);
        var modeles = m.Presences.Where(p => p.Utilisateur == source && Dans(societes, p.Societe)).OrderBy(p => p.Societe).ToList();
        if (modeles.Count == 0) throw new RegleMetierException("Cet utilisateur n'a aucune société à copier parmi celles que vous administrez.");

        // L'historique dit que c'est une copie, et de qui
        var origine = $"Copie de {m.Utilisateurs.First(u => u.Id == source).Nom.Trim()} · ";
        ChangementDroits Tracer(ChangementDroits c, int societe) => c with { SurSociete = societe, Sujet = origine + c.Sujet };
        var courant = m;
        var changements = new List<ChangementDroits>();
        foreach (var modele in modeles)
        {
            var societe = modele.Societe;
            if (!courant.Presences.Any(p => p.Utilisateur == cible && p.Societe == societe))
            {
                var (avec, ajout) = AjouterSociete(courant, cible, societe, code, null);
                courant = avec;
                changements.AddRange(ajout.Select(c => Tracer(c, societe)));
            }
            // Les exceptions de la source sur un droit disparu du catalogue ne se copient pas ; celles que la cible a
            // déjà sur un tel droit restent (Appliquer ne les retire que si on les omet : on les garde)
            var gardees = courant.Exceptions.Where(e => e.Utilisateur == cible && e.Societe == societe && !connus.Contains(e.Droit))
                .Select(e => new ExceptionReglee(e.Droit, e.EnPlus));
            var voulu = new ReglageSociete(modele.Portee,
                [.. m.Affectations.Where(a => a.Utilisateur == source && a.Societe == societe).Select(a => new ServiceRegle(a.Service, a.Niveau))],
                [.. m.Exceptions.Where(e => e.Utilisateur == source && e.Societe == societe && connus.Contains(e.Droit)).Select(e => new ExceptionReglee(e.Droit, e.EnPlus)),
                    .. gardees]);
            var (apres, regles) = Appliquer(courant, cible, societe, voulu, catalogue);
            courant = apres;
            changements.AddRange(regles.Select(c => Tracer(c, societe)));
        }
        return (courant, changements);
    }

    // ------------------------------------------------------------------
    // Identité d'un utilisateur, activation, création. L'identité est commune à toutes les sociétés : la modifier ou
    // désactiver l'utilisateur demande d'administrer TOUTES SES sociétés (pas toutes celles du serveur : sur une base où
    // personne n'administre tout, plus personne ne pourrait corriger un mail). Créer un utilisateur est ouvert à tout
    // administrateur ; s'il n'administre pas tout le serveur, il le place aussitôt sur l'une de ses sociétés, sinon il ne
    // le verrait plus (un utilisateur présent sur aucune de ses sociétés lui est introuvable).
    // ------------------------------------------------------------------
    public const string MessageServeurUtilisateur = "L'identité d'un utilisateur est commune à toutes les sociétés : la modifier ou le désactiver demande le droit d'administration sur toutes les sociétés où il est présent.";
    public const string MessageSocieteDeCreation = "Choisissez la société et le code du nouvel utilisateur : sans société, vous ne pourriez plus ouvrir sa fiche.";

    // L'administrateur peut-il modifier l'identité de cet utilisateur ? societesAdministrees null = tout le serveur
    internal static bool IdentiteOuverte(ModeleNouveau m, int utilisateur, IReadOnlySet<int>? societesAdministrees)
    {
        if (societesAdministrees is null) return true;
        var siennes = m.Presences.Where(p => p.Utilisateur == utilisateur).Select(p => p.Societe).ToList();
        return siennes.Count > 0 && siennes.All(societesAdministrees.Contains);
    }

    public async Task<int> EnregistrerIdentiteAsync(int utilisateur, IdentiteUtilisateur lu, IdentiteUtilisateur voulu, CancellationToken ct = default)
    {
        var perimetre = await PerimetreAsync(ct);
        var moi = await _courant.LireAsync();
        return await _tables.EcrireChangementsUtilisateurAsync(utilisateur, moi.Profil, moi.Societe, m =>
        {
            if (m.Utilisateurs.FirstOrDefault(u => u.Id == utilisateur) is not { } u) throw new RegleMetierException("Cet utilisateur n'existe plus : relancez la recherche.");
            // Jugé dans la transaction, sur le modèle verrouillé : il a pu être ajouté entre-temps à une autre société
            if (!IdentiteOuverte(m, utilisateur, perimetre.Societes)) throw new AccesRefuseException(MessageServeurUtilisateur);
            if (Identite(u) != Normaliser(lu)) throw new RegleMetierException(MessageConcurrence);
            var (apres, changements) = AppliquerIdentite(m, utilisateur, voulu);
            if (changements.Count == 0) return changements;
            ControlerDesactivation(m, utilisateur, voulu, moi.Societe, moi.Profil);
            ControlerAdministrationPartout(m, apres, moi.Societe, moi.Profil);
            return changements;
        }, ct);
    }

    internal static void ControlerDesactivation(ModeleNouveau m, int utilisateur, IdentiteUtilisateur voulu, int maSociete, string monCode)
    {
        var code = NormaliserCode(monCode);
        if (!voulu.Actif && m.Presences.Any(p => p.Utilisateur == utilisateur && p.Societe == maSociete && NormaliserCode(p.Code) == code))
            throw new RegleMetierException("Vous ne pouvez pas vous désactiver vous-même.");
    }

    // societe et code : la société où le placer aussitôt et le code qu'il y porte ; obligatoires pour qui n'administre pas
    // tout le serveur, facultatifs sinon (l'utilisateur est alors créé sans aucun accès)
    public async Task<int> CreerUtilisateurAsync(IdentiteUtilisateur identite, int? societe = null, string? code = null, CancellationToken ct = default)
    {
        var perimetre = await PerimetreAsync(ct);
        if (societe is null && perimetre.Societes is not null) throw new RegleMetierException(MessageSocieteDeCreation);
        if (societe is { } choisie) ExigerSociete(perimetre, choisie);
        var moi = await _courant.LireAsync();
        identite = Normaliser(identite) with { Actif = true };
        ControlerIdentite(identite);
        var codeNormalise = NormaliserCode(code ?? "");
        return await _tables.CreerUtilisateurAsync(identite, moi.Profil, moi.Societe, m =>
        {
            if (societe is { } s) ControlerCode(m, s, codeNormalise, utilisateur: -1);
        }, ct, societe is { } numero ? (numero, codeNormalise) : null);
    }

    internal static IdentiteUtilisateur Identite(UtilisateurModele u) =>
        Normaliser(new(u.Nom, u.Initiales, u.Fabricant, u.Mel, u.MelExterne, u.Actif));

    private static IdentiteUtilisateur Normaliser(IdentiteUtilisateur i) =>
        i with { Nom = (i.Nom ?? "").Trim(), Initiales = (i.Initiales ?? "").Trim().ToUpperInvariant(), Mel = (i.Mel ?? "").Trim(), MelExterne = (i.MelExterne ?? "").Trim() };

    private static void ControlerIdentite(IdentiteUtilisateur i)
    {
        if (i.Nom == "") throw new RegleMetierException("Le nom est obligatoire.");
        if (i.Nom.Length > 80) throw new RegleMetierException("Le nom ne dépasse pas 80 caractères.");
        if (i.Initiales.Length > 3) throw new RegleMetierException("Les initiales ne dépassent pas 3 caractères.");
        if (i.Mel.Length > 80 || i.MelExterne.Length > 80) throw new RegleMetierException("Une adresse mail ne dépasse pas 80 caractères.");
    }

    // Le modèle après le changement d'identité, et les changements (un par champ modifié, pour l'historique)
    internal static (ModeleNouveau Apres, IReadOnlyList<ChangementDroits> Changements) AppliquerIdentite(ModeleNouveau m, int utilisateur, IdentiteUtilisateur voulu)
    {
        if (m.Utilisateurs.FirstOrDefault(x => x.Id == utilisateur) is not { } u) throw new RegleMetierException("Cet utilisateur n'existe plus : relancez la recherche.");
        voulu = Normaliser(voulu);
        ControlerIdentite(voulu);
        var avant = Identite(u);
        var changements = new List<ChangementDroits>();
        void Champ(string colonne, string champ, string ancien, string nouveau, string? valeur = null)
        {
            if (ancien != nouveau) changements.Add(new ChangementDroits.IdentiteChangee(colonne, valeur ?? nouveau, champ, ancien, nouveau));
        }
        static string OuiNon(bool b) => b ? "oui" : "non";
        Champ("UNOM", "Nom", avant.Nom, voulu.Nom);
        Champ("UINI", "Initiales", avant.Initiales, voulu.Initiales);
        Champ("UFAB", "Fabricant", OuiNon(avant.Fabricant), OuiNon(voulu.Fabricant), voulu.Fabricant ? "O" : "N");
        Champ("UMEL", "Mail interne", avant.Mel, voulu.Mel);
        Champ("UMELE", "Mail externe", avant.MelExterne, voulu.MelExterne);
        Champ("UACTIF", voulu.Actif ? "Utilisateur réactivé" : "Utilisateur désactivé", OuiNon(avant.Actif), OuiNon(voulu.Actif), voulu.Actif ? "O" : "N");

        var apres = m.Copier();
        apres.Utilisateurs[apres.Utilisateurs.IndexOf(u)] = u with
        {
            Nom = voulu.Nom, Initiales = voulu.Initiales, Fabricant = voulu.Fabricant, Mel = voulu.Mel, MelExterne = voulu.MelExterne, Actif = voulu.Actif,
        };
        return (apres, changements);
    }

    public static string LibellePortee(PorteeReglee portee) => portee switch
    {
        PorteeReglee.MesDossiers => "ses dossiers",
        PorteeReglee.TousLesDossiers => "tous les dossiers",
        _ => "par défaut",
    };
}
